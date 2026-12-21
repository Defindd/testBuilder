namespace TestBuilder.MockServer;

/// <summary>Настройки сервиса MockServer.</summary>
public sealed class MockServerOptions
{
    /// <summary>Публичный базовый URL, например https://host/testBuilder.</summary>
    public string PublicBaseUrl { get; init; } = "http://localhost:5080/testBuilder";

    /// <summary>PathBase приложения, например /testBuilder.</summary>
    public string PathBase { get; init; } = "/testBuilder";

    /// <summary>Необязательный токен control API.</summary>
    public string ServiceToken { get; init; } = string.Empty;

    /// <summary>Минимальный TTL сессии, секунды.</summary>
    public int MinimumTtlSeconds { get; init; } = 300;
}
