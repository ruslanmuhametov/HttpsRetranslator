# HttpsRetranslator

A lightweight HTTPS reverse proxy and request retranslator for Windows.

The application receives HTTP/HTTPS requests, forwards them to a target HTTPS service from the server where HttpsRetranslator is running, and returns the target service response back to the original client.

The application can also return predefined fake responses without sending requests to the target service.

The project is designed to run as a Windows Service and provides file-based logging using Serilog.

---

# English

## Features

- HTTPS request retransmission.
- Dynamic target hosts without hardcoded domains.
- Supports GET, POST, PUT, DELETE, PATCH, and other HTTP methods.
- Forwards:
  - request body;
  - query parameters;
  - HTTP headers.
- Returns:
  - target HTTP status code;
  - response body;
  - response headers.
- Does not automatically follow redirects.
- Does not use cookies.
- Supports predefined Fake Responses.
- Supports wildcard matching using `any` or `*`.
- Health check endpoint.
- Runs as a Windows Service.
- Daily file logging using Serilog.
- Logs are stored next to the application executable.
- Supports HTTPS using a PFX certificate.

---

## How It Works

A client sends a request to HttpsRetranslator:

```text
https://141.105.64.190:4042/retranslate/testapi.example.com/api/orders/123
```

HttpsRetranslator converts the request to:

```text
https://testapi.example.com/api/orders/123
```

The request is sent from the server where HttpsRetranslator is running.

The target service response is then returned to the original client.

This can be useful when a third-party API accepts requests only from specific IP addresses.

---

## Request Format

The proxy endpoint has the following format:

```text
/retranslate/{targetHost}/{targetPath}
```

Example:

```text
https://localhost:4042/retranslate/testapi.example.com/api/orders/123
```

The request will be forwarded to:

```text
https://testapi.example.com/api/orders/123
```

Query parameters are preserved.

Example:

```text
https://localhost:4042/retranslate/testapi.example.com/api/orders?id=123&name=test
```

will be forwarded to:

```text
https://testapi.example.com/api/orders?id=123&name=test
```

---

## Health Check

The application provides a health check endpoint:

```text
GET /health
```

Example:

```cmd
curl -k https://localhost:4042/health
```

Example response:

```json
{
  "status": "OK",
  "time": "2026-07-06T11:00:00+03:00",
  "baseDir": "C:\\HttpsRetranslator\\",
  "fakeResponsesPath": "C:\\HttpsRetranslator\\fake-responses.json",
  "fakeResponsesExists": true
}
```

---

## Fake Responses

HttpsRetranslator can return predefined responses without sending a request to the target service.

Fake responses are configured in:

```text
fake-responses.json
```

The file should be located next to:

```text
HttpsRetranslator.exe
```

Example:

```json
[
  {
    "Request": {
      "Method": "any",
      "TargetUrl": "https://testapi.example.com/api/orders/validate",
      "Body": "any",
      "Headers": {
        "*": "*"
      }
    },
    "Response": {
      "StatusCode": 200,
      "ContentType": "application/json; charset=utf-8",
      "Body": "{\"fake\":true,\"success\":true}",
      "Headers": {
        "X-Fake-Response": "true"
      }
    }
  }
]
```

When a matching request is received, the configured response is returned immediately.

The request is not forwarded to the target service.

---

## Fake Response Matching

The following request properties can be matched:

```text
Method
TargetUrl
Body
Headers
```

Each property can contain either an exact value or a wildcard.

Supported wildcard values:

```text
any
*
```

For example:

```json
{
  "Request": {
    "Method": "any",
    "TargetUrl": "https://testapi.example.com/api/orders/validate",
    "Body": "any",
    "Headers": {
      "*": "*"
    }
  }
}
```

This rule means:

- any HTTP method;
- exact TargetUrl;
- any request body;
- any HTTP headers.

Another example:

```json
{
  "Request": {
    "Method": "POST",
    "TargetUrl": "any",
    "Body": "{\"id\":123}",
    "Headers": {
      "Content-Type": "application/json"
    }
  }
}
```

This rule means:

- HTTP method must be `POST`;
- TargetUrl can be any URL;
- request body must exactly match `{"id":123}`;
- the request must contain the specified `Content-Type` header.

All fields can also use wildcards:

```json
{
  "Request": {
    "Method": "any",
    "TargetUrl": "any",
    "Body": "any",
    "Headers": {
      "*": "*"
    }
  }
}
```

This configuration matches every request.

> Rules are evaluated in the order they appear in `fake-responses.json`. The first matching rule is used.

For this reason, more specific rules should be placed before generic wildcard rules.

---

## Configuration

Application settings are stored in:

```text
appsettings.json
```

Example:

```json
{
  "FakeResponsesFile": "fake-responses.json",

  "Kestrel": {
    "Endpoints": {
      "Https": {
        "Url": "https://0.0.0.0:4042",
        "Certificate": {
          "Path": "certs/retranslator.pfx",
          "Password": "YOUR_CERTIFICATE_PASSWORD"
        }
      }
    }
  }
}
```

---

## HTTPS Certificate

The application requires a PFX certificate when HTTPS is enabled.

Expected certificate location:

```text
C:\HttpsRetranslator\certs\retranslator.pfx
```

The password specified in `appsettings.json` must match the password used to create or export the PFX certificate.

Otherwise, the application will fail to start with an error similar to:

```text
System.Security.Cryptography.CryptographicException:
The specified network password is not correct.
```

---

## Logging

Logs are stored in:

```text
logs
```

The directory is created next to the application executable.

Example:

```text
C:\HttpsRetranslator\logs\
```

Log files use daily rolling:

```text
retranslator-20260706.log
retranslator-20260707.log
```

Logs are retained for 30 days.

The application logs:

- application startup;
- incoming requests;
- target URLs;
- outgoing requests;
- target service responses;
- HTTP status codes;
- request processing time;
- Fake Response matches;
- errors and exceptions.

---

## Build

The project targets .NET 8.

Build the application:

```cmd
dotnet build
```

Publish for Windows x64:

```cmd
dotnet publish -c Release -r win-x64 --self-contained false -o C:\Publish\HttpsRetranslator
```

The target server must have the .NET 8 Runtime installed when using:

```text
--self-contained false
```

---

## Recommended Application Directory

```text
C:\HttpsRetranslator\
```

Example directory structure:

```text
C:\HttpsRetranslator\
│
├── HttpsRetranslator.exe
├── HttpsRetranslator.dll
├── HttpsRetranslator.deps.json
├── HttpsRetranslator.runtimeconfig.json
├── appsettings.json
├── fake-responses.json
│
├── certs\
│   └── retranslator.pfx
│
└── logs\
    └── retranslator-YYYYMMDD.log
```

---

## Installing as a Windows Service

Open Command Prompt as Administrator.

Create the service:

```cmd
sc create HttpsRetranslator binPath= "\"C:\HttpsRetranslator\HttpsRetranslator.exe\"" start= auto
```

Set the service description:

```cmd
sc description HttpsRetranslator "HTTPS Request Retranslator Service"
```

Start the service:

```cmd
net start HttpsRetranslator
```

---

## Stopping the Service

```cmd
net stop HttpsRetranslator
```

---

## Checking Service Status

```cmd
sc query HttpsRetranslator
```

---

## Checking the Listening Port

```cmd
netstat -ano | findstr :4042
```

Expected result:

```text
TCP    0.0.0.0:4042    0.0.0.0:0    LISTENING
```

---

## Updating the Application

Stop the Windows Service:

```cmd
net stop HttpsRetranslator
```

Publish the new application version:

```cmd
dotnet publish -c Release -r win-x64 --self-contained false -o C:\Publish\HttpsRetranslator
```

Copy the new application files to:

```text
C:\HttpsRetranslator
```

Be careful not to accidentally overwrite server-specific files:

```text
appsettings.json
fake-responses.json
certs\retranslator.pfx
```

Start the service:

```cmd
net start HttpsRetranslator
```

Check the health endpoint:

```cmd
curl -k https://localhost:4042/health
```

---

## Testing the Proxy

Example GET request:

```cmd
curl -k https://localhost:4042/retranslate/httpbin.org/get
```

Example GET request with query parameters:

```cmd
curl -k "https://localhost:4042/retranslate/httpbin.org/get?id=123&name=test"
```

Example POST request:

```cmd
curl -k -X POST ^
  -H "Content-Type: application/json" ^
  -d "{\"id\":123}" ^
  https://localhost:4042/retranslate/httpbin.org/post
```

---

## Testing Fake Responses

Example:

```cmd
curl -k https://localhost:4042/retranslate/testapi.example.com/api/orders/validate
```

If a matching Fake Response rule exists, the application returns the configured response without contacting the target service.

Example response:

```json
{
  "fake": true,
  "success": true
}
```

---

## Security Considerations

HttpsRetranslator should not be exposed directly to the public Internet without additional security measures.

The current implementation allows clients to specify arbitrary target hosts.

Recommended security improvements include:

- authentication;
- IP allowlists;
- target host allowlists;
- request size limits;
- rate limiting;
- firewall restrictions;
- secure certificate storage.

---

# Русский

## Описание

HttpsRetranslator — небольшая служба для ретрансляции HTTP/HTTPS-запросов.

Приложение принимает запрос, отправляет его целевому HTTPS-сервису от имени сервера, на котором запущен HttpsRetranslator, получает ответ и возвращает его исходному клиенту.

Также приложение поддерживает Fake Responses — заранее настроенные ответы, которые возвращаются без отправки запроса целевому сервису.

Проект предназначен для работы в качестве службы Windows и использует Serilog для записи логов в файлы.

---

## Возможности

- Ретрансляция HTTPS-запросов.
- Динамическое указание целевого сервера без хардкода доменов.
- Поддержка GET, POST, PUT, DELETE, PATCH и других HTTP-методов.
- Передача:
  - тела запроса;
  - query-параметров;
  - HTTP-заголовков.
- Возврат:
  - HTTP-кода ответа;
  - тела ответа;
  - заголовков ответа.
- Отключено автоматическое следование редиректам.
- Отключено использование cookies.
- Поддержка Fake Responses.
- Поддержка wildcard-значений `any` и `*`.
- Endpoint для проверки работоспособности.
- Работа в качестве службы Windows.
- Ежедневная ротация логов.
- Хранение логов рядом с exe-файлом.
- Поддержка HTTPS с использованием PFX-сертификата.

---

## Принцип работы

Клиент отправляет запрос:

```text
https://141.105.64.190:4042/retranslate/testapi.example.com/api/orders/123
```

HttpsRetranslator преобразует его в:

```text
https://testapi.example.com/api/orders/123
```

После этого запрос отправляется с сервера, на котором работает HttpsRetranslator.

Полученный ответ возвращается исходному клиенту.

Это может использоваться в ситуациях, когда сторонний API принимает запросы только с определённых IP-адресов.

---

## Формат запроса

Endpoint ретранслятора имеет следующий формат:

```text
/retranslate/{targetHost}/{targetPath}
```

Например:

```text
https://localhost:4042/retranslate/testapi.example.com/api/orders/123
```

будет преобразован в:

```text
https://testapi.example.com/api/orders/123
```

Query-параметры сохраняются.

Например:

```text
https://localhost:4042/retranslate/testapi.example.com/api/orders?id=123&name=test
```

будет отправлен как:

```text
https://testapi.example.com/api/orders?id=123&name=test
```

---

## Проверка работоспособности

Используется endpoint:

```text
GET /health
```

Пример:

```cmd
curl -k https://localhost:4042/health
```

Пример ответа:

```json
{
  "status": "OK",
  "time": "2026-07-06T11:00:00+03:00",
  "baseDir": "C:\\HttpsRetranslator\\",
  "fakeResponsesPath": "C:\\HttpsRetranslator\\fake-responses.json",
  "fakeResponsesExists": true
}
```

---

## Fake Responses

HttpsRetranslator может возвращать заранее настроенные ответы без отправки запроса целевому сервису.

Настройки хранятся в:

```text
fake-responses.json
```

Файл должен находиться рядом с:

```text
HttpsRetranslator.exe
```

Пример:

```json
[
  {
    "Request": {
      "Method": "any",
      "TargetUrl": "https://testapi.example.com/api/orders/validate",
      "Body": "any",
      "Headers": {
        "*": "*"
      }
    },
    "Response": {
      "StatusCode": 200,
      "ContentType": "application/json; charset=utf-8",
      "Body": "{\"fake\":true,\"success\":true}",
      "Headers": {
        "X-Fake-Response": "true"
      }
    }
  }
]
```

Если входящий запрос соответствует правилу, приложение немедленно возвращает настроенный ответ.

Запрос целевому сервису при этом не отправляется.

---

## Правила сопоставления Fake Responses

Можно проверять следующие свойства запроса:

```text
Method
TargetUrl
Body
Headers
```

Для каждого свойства можно указать точное значение или wildcard.

Поддерживаемые wildcard-значения:

```text
any
*
```

Например:

```json
{
  "Request": {
    "Method": "any",
    "TargetUrl": "https://testapi.example.com/api/orders/validate",
    "Body": "any",
    "Headers": {
      "*": "*"
    }
  }
}
```

Означает:

- любой HTTP-метод;
- точное совпадение TargetUrl;
- любое тело запроса;
- любые HTTP-заголовки.

Другой пример:

```json
{
  "Request": {
    "Method": "POST",
    "TargetUrl": "any",
    "Body": "{\"id\":123}",
    "Headers": {
      "Content-Type": "application/json"
    }
  }
}
```

Означает:

- HTTP-метод должен быть `POST`;
- TargetUrl может быть любым;
- тело должно точно совпадать с `{"id":123}`;
- запрос должен содержать указанный заголовок `Content-Type`.

Можно использовать wildcard для всех условий:

```json
{
  "Request": {
    "Method": "any",
    "TargetUrl": "any",
    "Body": "any",
    "Headers": {
      "*": "*"
    }
  }
}
```

Такое правило соответствует любому входящему запросу.

> Правила проверяются в том порядке, в котором они расположены в `fake-responses.json`. Используется первое совпавшее правило.

Поэтому рекомендуется сначала размещать наиболее конкретные правила, а общие wildcard-правила — в конце файла.

---

## Конфигурация

Настройки приложения хранятся в:

```text
appsettings.json
```

Пример:

```json
{
  "FakeResponsesFile": "fake-responses.json",

  "Kestrel": {
    "Endpoints": {
      "Https": {
        "Url": "https://0.0.0.0:4042",
        "Certificate": {
          "Path": "certs/retranslator.pfx",
          "Password": "YOUR_CERTIFICATE_PASSWORD"
        }
      }
    }
  }
}
```

---

## HTTPS-сертификат

Для работы по HTTPS используется PFX-сертификат.

Ожидаемое расположение:

```text
C:\HttpsRetranslator\certs\retranslator.pfx
```

Пароль в `appsettings.json` должен совпадать с паролем, который использовался при создании или экспорте PFX-файла.

В противном случае приложение завершится с ошибкой:

```text
System.Security.Cryptography.CryptographicException:
The specified network password is not correct.
```

---

## Логирование

Логи хранятся в каталоге:

```text
logs
```

Каталог создаётся рядом с exe-файлом.

Например:

```text
C:\HttpsRetranslator\logs\
```

Для логов используется ежедневная ротация:

```text
retranslator-20260706.log
retranslator-20260707.log
```

Срок хранения логов — 30 дней.

Логируются:

- запуск приложения;
- входящие запросы;
- целевые URL;
- исходящие запросы;
- ответы целевого сервиса;
- HTTP-коды;
- время обработки запросов;
- совпадения Fake Response;
- ошибки и исключения.

---

## Сборка

Проект использует .NET 8.

Сборка:

```cmd
dotnet build
```

Публикация для Windows x64:

```cmd
dotnet publish -c Release -r win-x64 --self-contained false -o C:\Publish\HttpsRetranslator
```

При использовании:

```text
--self-contained false
```

на сервере должен быть установлен .NET 8 Runtime.

---

## Рекомендуемая структура каталогов

```text
C:\HttpsRetranslator\
│
├── HttpsRetranslator.exe
├── HttpsRetranslator.dll
├── HttpsRetranslator.deps.json
├── HttpsRetranslator.runtimeconfig.json
├── appsettings.json
├── fake-responses.json
│
├── certs\
│   └── retranslator.pfx
│
└── logs\
    └── retranslator-YYYYMMDD.log
```

---

## Установка службы Windows

Откройте командную строку от имени администратора.

Создание службы:

```cmd
sc create HttpsRetranslator binPath= "\"C:\HttpsRetranslator\HttpsRetranslator.exe\"" start= auto
```

Добавление описания:

```cmd
sc description HttpsRetranslator "HTTPS Request Retranslator Service"
```

Запуск:

```cmd
net start HttpsRetranslator
```

---

## Остановка службы

```cmd
net stop HttpsRetranslator
```

---

## Проверка состояния службы

```cmd
sc query HttpsRetranslator
```

---

## Проверка порта

```cmd
netstat -ano | findstr :4042
```

Ожидаемый результат:

```text
TCP    0.0.0.0:4042    0.0.0.0:0    LISTENING
```

---

## Обновление приложения

Остановить службу:

```cmd
net stop HttpsRetranslator
```

Опубликовать новую версию:

```cmd
dotnet publish -c Release -r win-x64 --self-contained false -o C:\Publish\HttpsRetranslator
```

Скопировать новые файлы в:

```text
C:\HttpsRetranslator
```

При обновлении следует внимательно следить, чтобы случайно не перезаписать серверные файлы:

```text
appsettings.json
fake-responses.json
certs\retranslator.pfx
```

Запустить службу:

```cmd
net start HttpsRetranslator
```

Проверить работоспособность:

```cmd
curl -k https://localhost:4042/health
```

---

## Тестирование ретранслятора

Пример GET-запроса:

```cmd
curl -k https://localhost:4042/retranslate/httpbin.org/get
```

GET с query-параметрами:

```cmd
curl -k "https://localhost:4042/retranslate/httpbin.org/get?id=123&name=test"
```

Пример POST-запроса:

```cmd
curl -k -X POST ^
  -H "Content-Type: application/json" ^
  -d "{\"id\":123}" ^
  https://localhost:4042/retranslate/httpbin.org/post
```

---

## Тестирование Fake Responses

Пример:

```cmd
curl -k https://localhost:4042/retranslate/testapi.example.com/api/orders/validate
```

Если существует подходящее правило Fake Response, приложение вернёт настроенный ответ без обращения к целевому сервису.

Пример ответа:

```json
{
  "fake": true,
  "success": true
}
```

---

## Безопасность

Не рекомендуется предоставлять HttpsRetranslator прямой публичный доступ из интернета без дополнительных мер безопасности.

Текущая реализация позволяет клиенту самостоятельно указывать целевой сервер.

Рекомендуемые улучшения:

- авторизация;
- ограничение доступа по IP-адресам;
- белый список целевых серверов;
- ограничение размера запросов;
- Rate Limiting;
- настройка Firewall;
- безопасное хранение сертификата и его пароля.