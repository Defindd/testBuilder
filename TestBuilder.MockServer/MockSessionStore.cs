using TestBuilder.Blocks.Mocking;

namespace TestBuilder.MockServer;

/// <summary>Активная сессия удалённого мока.</summary>
public sealed class MockSession
{
    /// <summary>Идентификатор.</summary>
    public required string Id { get; init; }

    /// <summary>Описание мока.</summary>
    public required MockRegistration Registration { get; init; }

    /// <summary>Базовый публичный URL без пути мока.</summary>
    public required string BaseUrl { get; init; }

    /// <summary>Публичный URL мока.</summary>
    public required string Url { get; init; }

    /// <summary>Время создания.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Время истечения.</summary>
    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>Принятые вызовы.</summary>
    public List<MockCallSnapshot> Calls { get; } = new();
}

/// <summary>In-memory хранилище сессий MockServer.</summary>
public sealed class MockSessionStore : IDisposable
{
    private readonly Dictionary<string, MockSession> _sessions =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly MockServerOptions _options;
    private readonly Timer _timer;

    /// <summary>Создаёт хранилище.</summary>
    public MockSessionStore(MockServerOptions options)
    {
        _options = options;
        _timer = new Timer(_ => RemoveExpired(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    /// <summary>Регистрирует новый мок.</summary>
    public MockSession Register(MockRegistration registration, string publicBaseUrl)
    {
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid().ToString("N");
        var ttl = Math.Max(_options.MinimumTtlSeconds, Math.Max(0, registration.TimeoutSeconds) + 60);
        var baseUrl = $"{publicBaseUrl.TrimEnd('/')}/m/{id}";
        var path = NormalizePath(registration.Path);
        var session = new MockSession
        {
            Id = id,
            Registration = registration,
            BaseUrl = baseUrl,
            Url = baseUrl + (path == "/" ? "/" : path),
            CreatedAt = now,
            ExpiresAt = now.AddSeconds(ttl),
        };

        lock (_gate)
        {
            RemoveExpiredCore(now);
            _sessions[id] = session;
        }

        return session;
    }

    /// <summary>Возвращает активную сессию или null.</summary>
    public MockSession? Get(string id)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(id, out var session))
            {
                return null;
            }

            if (session.ExpiresAt <= now)
            {
                _sessions.Remove(id);
                return null;
            }

            return session;
        }
    }

    /// <summary>Удаляет сессию.</summary>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            return _sessions.Remove(id);
        }
    }

    /// <summary>Добавляет принятый вызов в сессию.</summary>
    public void AddCall(MockSession session, MockCallSnapshot call)
    {
        lock (_gate)
        {
            if (!_sessions.ContainsKey(session.Id))
            {
                return;
            }

            session.Calls.Add(call);
        }
    }

    /// <summary>Возвращает все активные сессии (для диагностики/тестов).</summary>
    public IReadOnlyList<MockSession> GetAll()
    {
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            RemoveExpiredCore(now);
            return _sessions.Values.ToList();
        }
    }

    /// <summary>Создаёт снимок состояния сессии.</summary>
    public MockStateResponse Snapshot(MockSession session)
    {
        List<MockCallSnapshot> calls;
        lock (_gate)
        {
            calls = session.Calls.ToList();
        }

        var expected = session.Registration.ExpectedRequestCount;
        return new MockStateResponse
        {
            Id = session.Id,
            Url = session.Url,
            ExpectedRequestCount = expected,
            ReceivedCount = calls.Count,
            Completed = expected > 0 && calls.Count >= expected,
            ExpiresInSeconds = Math.Max(0, (int)(session.ExpiresAt - DateTimeOffset.UtcNow).TotalSeconds),
            Calls = calls,
        };
    }

    /// <summary>Удаляет просроченные сессии.</summary>
    public void RemoveExpired()
    {
        lock (_gate)
        {
            RemoveExpiredCore(DateTimeOffset.UtcNow);
        }
    }

    private void RemoveExpiredCore(DateTimeOffset now)
    {
        foreach (var id in _sessions
                     .Where(pair => pair.Value.ExpiresAt <= now)
                     .Select(pair => pair.Key)
                     .ToList())
        {
            _sessions.Remove(id);
        }
    }

    private static string NormalizePath(string? path)
    {
        var value = (path ?? "/").Trim();
        if (value.Length == 0)
        {
            return "/";
        }

        return value.StartsWith('/') ? value : "/" + value;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer.Dispose();
    }
}
