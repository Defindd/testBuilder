using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TestBuilder.Core.Blocks;
using TestBuilder.Core.Checks;
using ExecutionContext = TestBuilder.Core.Execution.ExecutionContext;

namespace TestBuilder.Blocks.Http;

/// <summary>
/// Ожидаемый HTTP-метод входящего запроса.
/// </summary>
public enum ReceiveRequestMethod
{
    /// <summary>Любой метод.</summary>
    [Description("Любой")]
    Any,

    /// <summary>GET.</summary>
    [Description("GET")]
    Get,

    /// <summary>POST.</summary>
    [Description("POST")]
    Post,

    /// <summary>PUT.</summary>
    [Description("PUT")]
    Put,

    /// <summary>PATCH.</summary>
    [Description("PATCH")]
    Patch,

    /// <summary>DELETE.</summary>
    [Description("DELETE")]
    Delete,
}

/// <summary>
/// Мини-мок: принимает один HTTP-запрос на локальный порт, проверяет его
/// и отправляет настроенный ответ.
/// </summary>
public sealed class ReceiveRequestBlock : ITestBlock, IValidatableBlock
{
    /// <summary>Стабильный строковый тип блока.</summary>
    public const string TypeName = "receiveRequest";

    private const int MaxHeaderBytes = 64 * 1024;
    private const int MaxBodyBytes = 5 * 1024 * 1024;

    /// <inheritdoc />
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <inheritdoc />
    [BlockProperty("Название", 0)]
    public string Title { get; set; } = "Прием запроса";

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <inheritdoc />
    public string BlockType => TypeName;

    /// <summary>Порт локального HTTP-сервера.</summary>
    [BlockProperty("Порт", 1, PropertyEditorType.Auto, "Локальный адрес: 127.0.0.1.")]
    public int Port { get; set; } = 8080;

    /// <summary>Путь эндпоинта, например <c>/webhook</c>.</summary>
    [BlockProperty("Путь", 2, PropertyEditorType.Auto, "Например: /webhook")]
    public string Path { get; set; } = "/webhook";

    /// <summary>Ожидаемый HTTP-метод.</summary>
    [BlockProperty("Ожидаемый метод", 3)]
    public ReceiveRequestMethod ExpectedMethod { get; set; } = ReceiveRequestMethod.Any;

    /// <summary>Ожидаемые заголовки входящего запроса.</summary>
    [BlockProperty("Ожидаемые заголовки", 4, PropertyEditorType.KeyValueTable)]
    public List<KeyValueItem> ExpectedHeaders { get; set; } = new();

    /// <summary>Ожидаемые query-параметры входящего запроса.</summary>
    [BlockProperty("Ожидаемые query-параметры", 5, PropertyEditorType.KeyValueTable)]
    public List<KeyValueItem> ExpectedQueryParams { get; set; } = new();

    /// <summary>Подстрока, которая должна присутствовать в теле запроса.</summary>
    [BlockProperty(
        "Тело содержит",
        6,
        PropertyEditorType.MultilineText,
        "Необязательная проверка вхождения подстроки в тело входящего запроса.")]
    public string ExpectedBodyContains { get; set; } = string.Empty;

    /// <summary>JSONPath-проверки входящего JSON-тела.</summary>
    [BlockProperty("Проверки JSON тела", 7, PropertyEditorType.JsonPathCheckTable)]
    public List<JsonPathCheck> RequestChecks { get; set; } = new();

    /// <summary>HTTP-статус ответа.</summary>
    [BlockProperty("Статус ответа", 8, PropertyEditorType.Auto, "От 100 до 599.")]
    public int ResponseStatusCode { get; set; } = 200;

    /// <summary>Заголовки ответа.</summary>
    [BlockProperty("Заголовки ответа", 9, PropertyEditorType.KeyValueTable)]
    public List<KeyValueItem> ResponseHeaders { get; set; } = new();

    /// <summary>
    /// Тело ответа. Поддерживаются <c>{{random.uuid}}</c>, <c>{{random.number}}</c>,
    /// <c>{{random.string}}</c>, переменные <c>{{var}}</c> и JSON-фрагменты <c>{$var.path}</c>.
    /// </summary>
    [BlockProperty(
        "Тело ответа",
        10,
        PropertyEditorType.MultilineText,
        "Поддерживаются {{random.uuid}}, {{random.number}}, {{random.string}}, {{var}} и {$var.path}.")]
    public string ResponseBody { get; set; } = string.Empty;

    /// <summary>Content-Type ответа, если он не задан в заголовках ответа.</summary>
    [BlockProperty("Content-Type ответа", 11)]
    public string ResponseContentType { get; set; } = "application/json";

    /// <summary>Максимальное время ожидания запроса, секунды.</summary>
    [BlockProperty("Таймаут, с", 12)]
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Имя переменной для сохранения входящего запроса.</summary>
    [BlockProperty(
        "Сохранить запрос в переменную",
        13,
        PropertyEditorType.Auto,
        "Необязательно. Запрос сохраняется как JSON-объект method/path/query/headers/body.")]
    public string SaveRequestVariable { get; set; } = string.Empty;

    /// <inheritdoc />
    public IEnumerable<string> Validate()
    {
        if (Port is < 1 or > 65535)
        {
            yield return "Порт должен быть в диапазоне 1..65535.";
        }

        if (string.IsNullOrWhiteSpace(Path))
        {
            yield return "Путь эндпоинта обязателен.";
        }
        else if (!Path.StartsWith('/'))
        {
            yield return "Путь эндпоинта должен начинаться с '/'.";
        }

        if (ResponseStatusCode is < 100 or > 599)
        {
            yield return "Статус ответа должен быть в диапазоне 100..599.";
        }

        if (TimeoutSeconds <= 0)
        {
            yield return "Таймаут ожидания должен быть больше нуля.";
        }
    }

    /// <inheritdoc />
    public async Task<BlockResult> ExecuteAsync(ExecutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        var validationErrors = Validate().ToArray();
        if (validationErrors.Length > 0)
        {
            return CreateResult(
                success: false,
                message: string.Join(" ", validationErrors),
                elapsed: TimeSpan.Zero,
                output: new Dictionary<string, object>());
        }

        var path = Path.Trim();
        var stopwatch = Stopwatch.StartNew();
        var listener = new TcpListener(IPAddress.Loopback, Port);
        TcpClient? client = null;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.CancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));

        try
        {
            try
            {
                listener.Start();
            }
            catch (SocketException ex)
            {
                stopwatch.Stop();
                return CreateResult(
                    success: false,
                    message: $"Не удалось открыть порт {Port}: {ex.Message}",
                    elapsed: stopwatch.Elapsed,
                    output: BuildListeningOutput(path, stopwatch.Elapsed));
            }

            ctx.Logger.LogInformation(
                "ReceiveRequestBlock: ожидание запроса на http://127.0.0.1:{Port}{Path}.",
                Port,
                path);

            try
            {
                client = await listener.AcceptTcpClientAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ctx.CancellationToken.IsCancellationRequested)
            {
                stopwatch.Stop();
                return CreateResult(
                    success: false,
                    message: $"Запрос не получен за {TimeoutSeconds} с.",
                    elapsed: stopwatch.Elapsed,
                    output: BuildListeningOutput(path, stopwatch.Elapsed));
            }

            client.NoDelay = true;
            IncomingRequest request;
            try
            {
                request = await ReadRequestAsync(client, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ctx.CancellationToken.IsCancellationRequested)
            {
                stopwatch.Stop();
                return CreateResult(
                    success: false,
                    message: $"Таймаут чтения входящего запроса ({TimeoutSeconds} с).",
                    elapsed: stopwatch.Elapsed,
                    output: BuildListeningOutput(path, stopwatch.Elapsed));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                await TrySendSimpleResponseAsync(
                    client,
                    400,
                    "Bad Request: " + ex.Message,
                    "text/plain; charset=utf-8",
                    ctx.CancellationToken).ConfigureAwait(false);

                stopwatch.Stop();
                return CreateResult(
                    success: false,
                    message: $"Некорректный HTTP-запрос: {ex.Message}",
                    elapsed: stopwatch.Elapsed,
                    output: BuildListeningOutput(path, stopwatch.Elapsed));
            }

            var requestUrl = $"http://127.0.0.1:{Port}{request.PathAndQuery}";
            var errors = ValidateIncomingRequest(ctx, request, path);
            var requestJson = BuildRequestVariable(request);

            var saveRequestVariable = ctx.Templates.Resolve(SaveRequestVariable, ctx.Variables).Trim();
            if (saveRequestVariable.Length > 0)
            {
                ctx.Variables[saveRequestVariable] = requestJson;
            }

            var responseBody = ctx.Templates.ResolveJson(ResponseBody, ctx.Variables);
            var responseHeaders = ResolveResponseHeaders(ctx);
            var responseStatus = ResponseStatusCode;

            await SendResponseAsync(
                client,
                responseStatus,
                responseHeaders,
                responseBody,
                ctx.CancellationToken).ConfigureAwait(false);

            stopwatch.Stop();

            var output = new Dictionary<string, object>
            {
                ["requestMethod"] = request.Method,
                ["requestUrl"] = requestUrl,
                ["requestBody"] = request.Body,
                ["requestHeaders"] = requestJson["headers"]?.ToString(Formatting.None) ?? "{}",
                ["requestQuery"] = requestJson["query"]?.ToString(Formatting.None) ?? "{}",
                ["statusCode"] = responseStatus,
                ["responseBody"] = responseBody,
                ["listeningUrl"] = $"http://127.0.0.1:{Port}{path}",
                ["durationMs"] = stopwatch.Elapsed.TotalMilliseconds,
            };
            if (errors.Count > 0)
            {
                output["validationErrors"] = string.Join(Environment.NewLine, errors);
            }

            ctx.Logger.LogInformation(
                "ReceiveRequestBlock: {Method} {Url} обработан, ответ HTTP {Status}.",
                request.Method,
                requestUrl,
                responseStatus);

            if (errors.Count > 0)
            {
                return CreateResult(
                    success: false,
                    message:
                        "Входящий запрос не прошёл проверки:" +
                        Environment.NewLine +
                        string.Join(Environment.NewLine, errors.Select(error => " • " + error)),
                    elapsed: stopwatch.Elapsed,
                    output: output);
            }

            return CreateResult(
                success: true,
                message: $"Запрос {request.Method} {request.PathAndQuery} принят; отправлен ответ HTTP {responseStatus}.",
                elapsed: stopwatch.Elapsed,
                output: output);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            stopwatch.Stop();
            return CreateResult(
                success: false,
                message: $"Ошибка мок-сервера: {ex.Message}",
                elapsed: stopwatch.Elapsed,
                output: BuildListeningOutput(path, stopwatch.Elapsed));
        }
        finally
        {
            client?.Dispose();
            listener.Stop();
            stopwatch.Stop();
        }
    }

    private List<string> ValidateIncomingRequest(
        ExecutionContext ctx,
        IncomingRequest request,
        string expectedPath)
    {
        var errors = new List<string>();

        if (!string.Equals(request.Path, expectedPath, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"Ожидался путь '{expectedPath}', получен '{request.Path}'.");
        }

        if (ExpectedMethod != ReceiveRequestMethod.Any &&
            !string.Equals(
                request.Method,
                ExpectedMethod.ToString(),
                StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"Ожидался метод {ExpectedMethod}, получен {request.Method}.");
        }

        foreach (var item in ExpectedHeaders ?? Enumerable.Empty<KeyValueItem>())
        {
            var name = ctx.Templates.Resolve(item.Key, ctx.Variables).Trim();
            if (name.Length == 0)
            {
                continue;
            }

            var expected = ctx.Templates.Resolve(item.Value, ctx.Variables);
            if (!request.Headers.TryGetValue(name, out var actual))
            {
                errors.Add($"Отсутствует заголовок '{name}'.");
            }
            else if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                errors.Add($"Заголовок '{name}': ожидалось '{expected}', получено '{actual}'.");
            }
        }

        foreach (var item in ExpectedQueryParams ?? Enumerable.Empty<KeyValueItem>())
        {
            var name = ctx.Templates.Resolve(item.Key, ctx.Variables).Trim();
            if (name.Length == 0)
            {
                continue;
            }

            var expected = ctx.Templates.Resolve(item.Value, ctx.Variables);
            if (!request.Query.TryGetValue(name, out var actual))
            {
                errors.Add($"Отсутствует query-параметр '{name}'.");
            }
            else if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                errors.Add($"Query-параметр '{name}': ожидалось '{expected}', получено '{actual}'.");
            }
        }

        var bodyContains = ctx.Templates.Resolve(ExpectedBodyContains, ctx.Variables);
        if (bodyContains.Length > 0 &&
            !request.Body.Contains(bodyContains, StringComparison.Ordinal))
        {
            errors.Add($"Тело запроса не содержит '{bodyContains}'.");
        }

        JToken? jsonBody = null;
        var checks = RequestChecks ?? new List<JsonPathCheck>();
        if (checks.Count > 0)
        {
            try
            {
                jsonBody = JToken.Parse(request.Body);
            }
            catch (JsonException)
            {
                errors.Add("Тело входящего запроса не является корректным JSON.");
            }
        }

        if (jsonBody is not null)
        {
            foreach (var check in checks)
            {
                if (check is null)
                {
                    errors.Add("В списке проверок найден пустой элемент.");
                    continue;
                }

                var checkPath = ctx.Templates.Resolve(check.Path, ctx.Variables).Trim();
                if (checkPath.Length == 0)
                {
                    checkPath = "$";
                }

                var resolvedCheck = new JsonPathCheck
                {
                    Path = checkPath,
                    Operator = check.Operator,
                    ExpectedValue = ctx.Templates.Resolve(check.ExpectedValue, ctx.Variables),
                };

                JToken? token;
                try
                {
                    token = jsonBody.SelectToken(checkPath);
                }
                catch (JsonException ex)
                {
                    errors.Add($"Некорректный JSONPath '{checkPath}': {ex.Message}");
                    continue;
                }

                var (success, message) = CheckEvaluator.Evaluate(token, resolvedCheck);
                if (!success)
                {
                    errors.Add(message);
                }
            }
        }

        return errors;
    }

    private JObject BuildRequestVariable(IncomingRequest request)
    {
        JToken? jsonBody = null;
        try
        {
            jsonBody = JToken.Parse(request.Body);
        }
        catch (JsonException)
        {
            // Тело не JSON: сохраняем строкой.
        }

        var headers = new JObject();
        foreach (var pair in request.Headers)
        {
            headers[pair.Key] = pair.Value;
        }

        var query = new JObject();
        foreach (var pair in request.Query)
        {
            query[pair.Key] = pair.Value;
        }

        return new JObject
        {
            ["method"] = request.Method,
            ["path"] = request.Path,
            ["query"] = query,
            ["headers"] = headers,
            ["body"] = jsonBody ?? new JValue(request.Body),
        };
    }

    private Dictionary<string, string> ResolveResponseHeaders(ExecutionContext ctx)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in ResponseHeaders ?? Enumerable.Empty<KeyValueItem>())
        {
            var name = ctx.Templates.Resolve(item.Key, ctx.Variables).Trim();
            if (name.Length == 0 ||
                string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Connection", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            headers[name] = ctx.Templates.Resolve(item.Value, ctx.Variables);
        }

        if (!headers.ContainsKey("Content-Type"))
        {
            headers["Content-Type"] = string.IsNullOrWhiteSpace(ResponseContentType)
                ? "application/json"
                : ResponseContentType.Trim();
        }

        return headers;
    }

    private static async Task SendResponseAsync(
        TcpClient client,
        int statusCode,
        IReadOnlyDictionary<string, string> headers,
        string body,
        CancellationToken ct)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var builder = new StringBuilder();
        builder.Append("HTTP/1.1 ")
            .Append(statusCode.ToString(CultureInfo.InvariantCulture))
            .Append(' ')
            .Append(GetReasonPhrase(statusCode))
            .Append("\r\n");

        foreach (var pair in headers)
        {
            builder.Append(SanitizeHeader(pair.Key))
                .Append(": ")
                .Append(SanitizeHeader(pair.Value))
                .Append("\r\n");
        }

        builder.Append("Content-Length: ")
            .Append(bodyBytes.Length.ToString(CultureInfo.InvariantCulture))
            .Append("\r\nConnection: close\r\n\r\n");

        var headBytes = Encoding.ASCII.GetBytes(builder.ToString());
        var stream = client.GetStream();
        await stream.WriteAsync(headBytes, ct).ConfigureAwait(false);
        if (bodyBytes.Length > 0)
        {
            await stream.WriteAsync(bodyBytes, ct).ConfigureAwait(false);
        }

        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task TrySendSimpleResponseAsync(
        TcpClient client,
        int statusCode,
        string body,
        string contentType,
        CancellationToken ct)
    {
        try
        {
            await SendResponseAsync(
                client,
                statusCode,
                new Dictionary<string, string> { ["Content-Type"] = contentType },
                body,
                ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Клиент уже мог закрыть соединение — исходная ошибка важнее.
        }
    }

    private static async Task<IncomingRequest> ReadRequestAsync(
        TcpClient client,
        CancellationToken ct)
    {
        var stream = client.GetStream();
        var buffer = new List<byte>(4096);
        var readBuffer = new byte[4096];
        var headerEnd = -1;

        while (headerEnd < 0)
        {
            var read = await stream.ReadAsync(readBuffer.AsMemory(), ct).ConfigureAwait(false);
            if (read == 0)
            {
                throw new InvalidDataException("Соединение закрыто до получения заголовков.");
            }

            for (var index = 0; index < read; index++)
            {
                buffer.Add(readBuffer[index]);
            }

            if (buffer.Count > MaxHeaderBytes)
            {
                throw new InvalidDataException("Слишком большой блок HTTP-заголовков.");
            }

            headerEnd = FindHeaderEnd(buffer);
        }

        var headerText = Encoding.ASCII.GetString(buffer.GetRange(0, headerEnd + 4).ToArray());
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            throw new InvalidDataException("Пустой HTTP-запрос.");
        }

        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2)
        {
            throw new InvalidDataException("Некорректная строка запроса.");
        }

        var method = requestLine[0].Trim();
        var target = requestLine[1].Trim();
        var pathAndQuery = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                           target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? Uri.TryCreate(target, UriKind.Absolute, out var absoluteUri)
                ? absoluteUri.PathAndQuery
                : target
            : target;
        var queryIndex = pathAndQuery.IndexOf('?');
        var path = queryIndex >= 0 ? pathAndQuery[..queryIndex] : pathAndQuery;
        var query = queryIndex >= 0
            ? ParseQuery(pathAndQuery[(queryIndex + 1)..])
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; index < lines.Length; index++)
        {
            var separator = lines[index].IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }

            var name = lines[index][..separator].Trim();
            var value = lines[index][(separator + 1)..].Trim();
            headers[name] = headers.TryGetValue(name, out var existing)
                ? existing + ", " + value
                : value;
        }

        var bodyStart = headerEnd + 4;
        var availableBody = buffer.Count - bodyStart;
        if (headers.TryGetValue("Transfer-Encoding", out var transferEncoding) &&
            transferEncoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Transfer-Encoding: chunked пока не поддерживается.");
        }

        var contentLength = 0;
        if (headers.TryGetValue("Content-Length", out var contentLengthText))
        {
            if (!int.TryParse(
                    contentLengthText,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out contentLength) ||
                contentLength < 0)
            {
                throw new InvalidDataException("Некорректный Content-Length.");
            }
        }

        if (contentLength > MaxBodyBytes)
        {
            throw new InvalidDataException("Тело запроса слишком большое.");
        }

        var bodyBytes = new byte[contentLength];
        var copied = Math.Min(availableBody, contentLength);
        if (copied > 0)
        {
            buffer.CopyTo(bodyStart, bodyBytes, 0, copied);
        }

        var received = copied;
        while (received < contentLength)
        {
            var read = await stream
                .ReadAsync(bodyBytes.AsMemory(received, contentLength - received), ct)
                .ConfigureAwait(false);
            if (read == 0)
            {
                throw new InvalidDataException("Соединение закрыто до получения тела запроса.");
            }

            received += read;
        }

        var body = Encoding.UTF8.GetString(bodyBytes);
        return new IncomingRequest(
            method,
            path,
            pathAndQuery,
            query,
            headers,
            body);
    }

    private static int FindHeaderEnd(IReadOnlyList<byte> buffer)
    {
        for (var index = 0; index <= buffer.Count - 4; index++)
        {
            if (buffer[index] == '\r' &&
                buffer[index + 1] == '\n' &&
                buffer[index + 2] == '\r' &&
                buffer[index + 3] == '\n')
            {
                return index;
            }
        }

        return -1;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var name = separator >= 0 ? pair[..separator] : pair;
            var value = separator >= 0 ? pair[(separator + 1)..] : string.Empty;
            name = Uri.UnescapeDataString(name.Replace('+', ' '));
            value = Uri.UnescapeDataString(value.Replace('+', ' '));
            result[name] = value;
        }

        return result;
    }

    private static string SanitizeHeader(string value)
    {
        return value.Replace("\r", string.Empty).Replace("\n", string.Empty);
    }

    private static string GetReasonPhrase(int statusCode)
    {
        return statusCode switch
        {
            200 => "OK",
            201 => "Created",
            202 => "Accepted",
            204 => "No Content",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            409 => "Conflict",
            422 => "Unprocessable Entity",
            500 => "Internal Server Error",
            _ => ((HttpStatusCode)statusCode).ToString(),
        };
    }

    private Dictionary<string, object> BuildListeningOutput(string path, TimeSpan elapsed)
    {
        return new Dictionary<string, object>
        {
            ["requestUrl"] = $"http://127.0.0.1:{Port}{path}",
            ["durationMs"] = elapsed.TotalMilliseconds,
        };
    }

    private static BlockResult CreateResult(
        bool success,
        string message,
        TimeSpan elapsed,
        Dictionary<string, object> output)
    {
        return new BlockResult
        {
            Success = success,
            Message = message,
            Duration = elapsed,
            Output = output,
        };
    }

    private sealed record IncomingRequest(
        string Method,
        string Path,
        string PathAndQuery,
        IReadOnlyDictionary<string, string> Query,
        IReadOnlyDictionary<string, string> Headers,
        string Body);
}
