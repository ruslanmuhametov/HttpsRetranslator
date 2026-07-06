using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Hosting.WindowsServices;
using Serilog;

var baseDir = AppContext.BaseDirectory;
var logsDir = Path.Combine(baseDir, "logs");

Directory.CreateDirectory(logsDir);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(
        Path.Combine(logsDir, "retranslator-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30,
        shared: true)
    .CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Services.AddWindowsService();
    builder.Host.UseSerilog();

    builder.Services.AddHttpClient("proxy")
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        });

    var app = builder.Build();

    var fakeResponsesFile = app.Configuration["FakeResponsesFile"] ?? "fake-responses.json";
    var fakeResponsesPath = Path.IsPathRooted(fakeResponsesFile)
        ? fakeResponsesFile
        : Path.Combine(baseDir, fakeResponsesFile);

    app.MapGet("/health", () => Results.Ok(new
    {
        status = "OK",
        time = DateTimeOffset.Now,
        baseDir,
        fakeResponsesPath,
        fakeResponsesExists = File.Exists(fakeResponsesPath)
    }));

    app.Map("/retranslate/{targetHost}/{**targetPath}", async (
        HttpContext context,
        IHttpClientFactory httpClientFactory,
        string targetHost,
        string? targetPath) =>
    {
        var sw = Stopwatch.StartNew();
        var request = context.Request;

        request.EnableBuffering();

        var requestBody = await ReadRequestBodyAsync(request);
        request.Body.Position = 0;

        var targetUri = new UriBuilder
        {
            Scheme = "https",
            Host = targetHost,
            Path = targetPath ?? "",
            Query = request.QueryString.HasValue
                ? request.QueryString.Value!.TrimStart('?')
                : ""
        }.Uri;

        Log.Information(
            "REQUEST {Method} {SourcePath} -> {TargetUri}",
            request.Method,
            request.Path + request.QueryString,
            targetUri);

        try
        {
            var fakeResponse = TryFindFakeResponse(
                fakeResponsesPath,
                request,
                targetUri.ToString(),
                requestBody);

            if (fakeResponse is not null)
            {
                await WriteFakeResponseAsync(context, fakeResponse);

                sw.Stop();

                Log.Information(
                    "FAKE RESPONSE {Method} {TargetUri} -> {StatusCode} in {ElapsedMs} ms",
                    request.Method,
                    targetUri,
                    fakeResponse.StatusCode,
                    sw.ElapsedMilliseconds);

                return;
            }

            using var proxyRequest = new HttpRequestMessage
            {
                Method = new HttpMethod(request.Method),
                RequestUri = targetUri
            };

            var hasBody =
                request.ContentLength is > 0 ||
                request.Headers.ContainsKey("Transfer-Encoding");

            if (hasBody)
            {
                proxyRequest.Content = new StreamContent(request.Body);

                if (!string.IsNullOrWhiteSpace(request.ContentType))
                {
                    proxyRequest.Content.Headers.ContentType =
                        MediaTypeHeaderValue.Parse(request.ContentType);
                }
            }

            foreach (var header in request.Headers)
            {
                var headerName = header.Key;

                if (IsHopByHopHeader(headerName) ||
                    headerName.Equals("Host", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!proxyRequest.Headers.TryAddWithoutValidation(
                        headerName,
                        header.Value.ToArray()))
                {
                    proxyRequest.Content?.Headers.TryAddWithoutValidation(
                        headerName,
                        header.Value.ToArray());
                }
            }

            var client = httpClientFactory.CreateClient("proxy");

            using var proxyResponse = await client.SendAsync(
                proxyRequest,
                HttpCompletionOption.ResponseHeadersRead,
                context.RequestAborted);

            context.Response.StatusCode = (int)proxyResponse.StatusCode;

            foreach (var header in proxyResponse.Headers)
            {
                if (!IsHopByHopHeader(header.Key))
                {
                    context.Response.Headers[header.Key] = header.Value.ToArray();
                }
            }

            foreach (var header in proxyResponse.Content.Headers)
            {
                if (!IsHopByHopHeader(header.Key))
                {
                    context.Response.Headers[header.Key] = header.Value.ToArray();
                }
            }

            context.Response.Headers.Remove("transfer-encoding");

            await proxyResponse.Content.CopyToAsync(context.Response.Body);

            sw.Stop();

            Log.Information(
                "RESPONSE {Method} {TargetUri} -> {StatusCode} in {ElapsedMs} ms",
                request.Method,
                targetUri,
                (int)proxyResponse.StatusCode,
                sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();

            Log.Error(
                ex,
                "ERROR {Method} {SourcePath} -> {TargetUri} in {ElapsedMs} ms",
                request.Method,
                request.Path + request.QueryString,
                targetUri,
                sw.ElapsedMilliseconds);

            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                await context.Response.WriteAsync("Proxy error. See logs.");
            }
        }
    });

    Log.Information("HttpsRetranslator started. BaseDir: {BaseDir}", baseDir);

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "HttpsRetranslator terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}

static async Task<string> ReadRequestBodyAsync(HttpRequest request)
{
    if (request.ContentLength is null or 0 &&
        !request.Headers.ContainsKey("Transfer-Encoding"))
    {
        return "";
    }

    using var reader = new StreamReader(request.Body, leaveOpen: true);
    return await reader.ReadToEndAsync();
}

static FakeResponse? TryFindFakeResponse(
    string fakeResponsesPath,
    HttpRequest request,
    string targetUrl,
    string requestBody)
{
    if (!File.Exists(fakeResponsesPath))
    {
        return null;
    }

    var json = File.ReadAllText(fakeResponsesPath);

    if (string.IsNullOrWhiteSpace(json))
    {
        return null;
    }

    var items = JsonSerializer.Deserialize<List<FakeResponseItem>>(
        json,
        new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

    if (items is null || items.Count == 0)
    {
        return null;
    }

    foreach (var item in items)
    {
        if (item.Request is null || item.Response is null)
        {
            continue;
        }

        if (!StringMatches(item.Request.Method, request.Method, ignoreCase: true))
        {
            continue;
        }

        if (!StringMatches(item.Request.TargetUrl, targetUrl, ignoreCase: false))
        {
            continue;
        }

        if (!StringMatches(item.Request.Body ?? "", requestBody, ignoreCase: false))
        {
            continue;
        }

        if (!HeadersMatch(request, item.Request.Headers))
        {
            continue;
        }

        return item.Response;
    }

    return null;
}

static bool HeadersMatch(
    HttpRequest request,
    Dictionary<string, string>? expectedHeaders)
{
    if (expectedHeaders is null || expectedHeaders.Count == 0)
    {
        return true;
    }

    if (expectedHeaders.Count == 1)
    {
        var onlyHeader = expectedHeaders.First();

        if (IsAny(onlyHeader.Key) && IsAny(onlyHeader.Value))
        {
            return true;
        }
    }

    foreach (var expectedHeader in expectedHeaders)
    {
        var expectedHeaderName = expectedHeader.Key;
        var expectedHeaderValue = expectedHeader.Value;

        if (IsAny(expectedHeaderName))
        {
            continue;
        }

        if (!request.Headers.TryGetValue(expectedHeaderName, out var actualValue))
        {
            return false;
        }

        if (!StringMatches(expectedHeaderValue, actualValue.ToString(), ignoreCase: false))
        {
            return false;
        }
    }

    return true;
}

static bool StringMatches(string? expected, string? actual, bool ignoreCase)
{
    if (IsAny(expected))
    {
        return true;
    }

    return string.Equals(
        expected ?? "",
        actual ?? "",
        ignoreCase
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal);
}

static bool IsAny(string? value)
{
    return string.Equals(value, "any", StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, "*", StringComparison.Ordinal);
}

static async Task WriteFakeResponseAsync(
    HttpContext context,
    FakeResponse fakeResponse)
{
    context.Response.StatusCode = fakeResponse.StatusCode;

    if (!string.IsNullOrWhiteSpace(fakeResponse.ContentType))
    {
        context.Response.ContentType = fakeResponse.ContentType;
    }

    if (fakeResponse.Headers is not null)
    {
        foreach (var header in fakeResponse.Headers)
        {
            if (!IsHopByHopHeader(header.Key))
            {
                context.Response.Headers[header.Key] = header.Value;
            }
        }
    }

    await context.Response.WriteAsync(fakeResponse.Body ?? "");
}

static bool IsHopByHopHeader(string header)
{
    return header.Equals("Connection", StringComparison.OrdinalIgnoreCase)
        || header.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase)
        || header.Equals("Proxy-Authenticate", StringComparison.OrdinalIgnoreCase)
        || header.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
        || header.Equals("TE", StringComparison.OrdinalIgnoreCase)
        || header.Equals("Trailer", StringComparison.OrdinalIgnoreCase)
        || header.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
        || header.Equals("Upgrade", StringComparison.OrdinalIgnoreCase);
}

public sealed class FakeResponseItem
{
    public FakeRequest? Request { get; set; }

    public FakeResponse? Response { get; set; }
}

public sealed class FakeRequest
{
    public string Method { get; set; } = "";

    public string TargetUrl { get; set; } = "";

    public string? Body { get; set; }

    public Dictionary<string, string>? Headers { get; set; }
}

public sealed class FakeResponse
{
    public int StatusCode { get; set; } = 200;

    public string? ContentType { get; set; }

    public string? Body { get; set; }

    public Dictionary<string, string>? Headers { get; set; }
}