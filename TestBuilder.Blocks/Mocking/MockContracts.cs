using System.Text.Json;
using System.Text.Json.Serialization;
using TestBuilder.Blocks.Http;
using TestBuilder.Core.Blocks;
using TestBuilder.Core.Checks;

namespace TestBuilder.Blocks.Mocking;

/// <summary>
/// Описание удалённого мока, регистрируемого в TestBuilder.MockServer.
/// </summary>
public sealed class MockRegistration
{
    /// <summary>Путь публичного endpoint-а относительно <c>/m/{id}</c>.</summary>
    public string Path { get; set; } = "/webhook";

    /// <summary>Ожидаемый HTTP-метод.</summary>
    public ReceiveRequestMethod ExpectedMethod { get; set; } = ReceiveRequestMethod.Any;

    /// <summary>Ожидаемые заголовки входящего запроса.</summary>
    public List<KeyValueItem> ExpectedHeaders { get; set; } = new();

    /// <summary>Ожидаемые query-параметры.</summary>
    public List<KeyValueItem> ExpectedQueryParams { get; set; } = new();

    /// <summary>Подстрока тела входящего запроса.</summary>
    public string ExpectedBodyContains { get; set; } = string.Empty;

    /// <summary>JSONPath-проверки тела.</summary>
    public List<JsonPathCheck> RequestChecks { get; set; } = new();

    /// <summary>Сколько запросов ждать. 0 — принимать до истечения таймаута.</summary>
    public int ExpectedRequestCount { get; set; } = 1;

    /// <summary>HTTP-статус ответа.</summary>
    public int ResponseStatusCode { get; set; } = 200;

    /// <summary>Заголовки ответа (могут содержать шаблоны).</summary>
    public List<KeyValueItem> ResponseHeaders { get; set; } = new();

    /// <summary>Тело ответа (может содержать шаблоны и echo входящего запроса).</summary>
    public string ResponseBody { get; set; } = string.Empty;

    /// <summary>Content-Type ответа по умолчанию.</summary>
    public string ResponseContentType { get; set; } = "application/json";

    /// <summary>Таймаут ожидания, секунды.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Имя переменной для входящего запроса (для echo в ответе).</summary>
    public string IncomingVariableName { get; set; } = string.Empty;

    /// <summary>Снимок переменных TestBuilder для шаблонов ответа.</summary>
    public Dictionary<string, JsonElement> Variables { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Ответ на регистрацию мока.</summary>
public sealed class MockRegistrationResponse
{
    /// <summary>Идентификатор сессии мока.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Публичный URL для клиента.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Срок жизни сессии, секунды.</summary>
    public int TtlSeconds { get; set; }
}

/// <summary>Один принятый удалённым моком вызов.</summary>
public sealed class MockCallSnapshot
{
    /// <summary>HTTP-метод.</summary>
    public string Method { get; set; } = string.Empty;

    /// <summary>Путь.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Путь с query.</summary>
    public string PathAndQuery { get; set; } = string.Empty;

    /// <summary>Публичный URL вызова.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Query-параметры.</summary>
    public Dictionary<string, string> Query { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Заголовки запроса.</summary>
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Тело запроса.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>Ошибки проверок входящего запроса.</summary>
    public List<string> ValidationErrors { get; set; } = new();

    /// <summary>Отправленный HTTP-статус.</summary>
    public int ResponseStatusCode { get; set; }

    /// <summary>Отправленное тело ответа.</summary>
    public string ResponseBody { get; set; } = string.Empty;

    /// <summary>Отправленные заголовки ответа.</summary>
    public Dictionary<string, string> ResponseHeaders { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Время получения.</summary>
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>Состояние удалённого мока.</summary>
public sealed class MockStateResponse
{
    /// <summary>Идентификатор.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Публичный URL.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Ожидаемое число запросов; 0 — без ограничения.</summary>
    public int ExpectedRequestCount { get; set; }

    /// <summary>Уже принято запросов.</summary>
    public int ReceivedCount { get; set; }

    /// <summary>Ожидание завершено по количеству.</summary>
    public bool Completed { get; set; }

    /// <summary>Остаток TTL, секунды.</summary>
    public int ExpiresInSeconds { get; set; }

    /// <summary>Принятые вызовы.</summary>
    public List<MockCallSnapshot> Calls { get; set; } = new();
}

/// <summary>Json-настройки контрактов MockServer.</summary>
public static class MockJson
{
    /// <summary>Общие опции сериализации.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };
}
