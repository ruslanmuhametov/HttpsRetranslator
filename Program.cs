using System.Diagnostics;
using System.Net.Http.Headers;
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

    app.MapGet("/health", () => Results.Ok(new
    {
        status = "OK",
        time = DateTimeOffset.Now,
        baseDir
    }));

    app.Map("/retranslate/{targetHost}/{**targetPath}", async (
        HttpContext context,
        IHttpClientFactory httpClientFactory,
        string targetHost,
        string? targetPath) =>
    {
        var sw = Stopwatch.StartNew();
        var request = context.Request;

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