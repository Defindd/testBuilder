using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TestBuilder.Blocks.Http;
using TestBuilder.Blocks.Mocking;
using TestBuilder.Core.Templating;
using TestBuilder.MockServer;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = null);

var pathBase = NormalizePathBase(
    Environment.GetEnvironmentVariable("PATHBASE")
    ?? builder.Configuration["PathBase"]
    ?? "/testBuilder");
var publicBaseUrl = (Environment.GetEnvironmentVariable("PUBLIC_BASE_URL")
                     ?? builder.Configuration["PublicBaseUrl"]
                     ?? "http://localhost:5080/testBuilder").TrimEnd('/');
var serviceToken = Environment.GetEnvironmentVariable("SERVICE_TOKEN")
                   ?? builder.Configuration["ServiceToken"]
                   ?? string.Empty;

builder.Services.AddSingleton(new MockServerOptions
{
    PathBase = pathBase,
    PublicBaseUrl = publicBaseUrl,
    ServiceToken = serviceToken,
});
builder.Services.AddSingleton<MockSessionStore>();
builder.Services.AddSingleton<TemplateEngine>();

var app = builder.Build();
if (pathBase.Length > 0)
{
    app.UsePathBase(pathBase);
}

app.Use(async (context, next) =>
{
    var options = context.RequestServices.GetRequiredService<MockServerOptions>();
    if (!string.IsNullOrWhiteSpace(options.ServiceToken) &&
        context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
    {
        var provided = context.Request.Headers["X-Mock-Service-Token"].ToString();
        if (!TokenEquals(provided, options.ServiceToken))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("Invalid X-Mock-Service-Token.");
            return;
        }
    }

    await next();
});

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

var api = app.MapGroup("/api/mocks");
api.MapPost("", async (HttpContext context, MockSessionStore store, MockServerOptions options) =>
{
    MockRegistration? registration;
    try
    {
        registration = await context.Request.ReadFromJsonAsync<MockRegistration>(MockJson.Options);
    }
    catch (JsonException ex)
    {
        return Results.BadRequest(new { error = "Некорректный JSON: " + ex.Message });
    }

    if (registration is null)
    {
        return Results.BadRequest(new { error = "Пустое описание мока." });
    }

    var path = NormalizeMockPath(registration.Path);
    if (path is null)
    {
        return Results.BadRequest(new { error = "Путь мока должен начинаться с '/' и не содержать query/fragment." });
    }

    if (registration.ResponseStatusCode is < 100 or > 599)
    {
        return Results.BadRequest(new { error = "Статус ответа должен быть в диапазоне 100..599." });
    }

    if (registration.ExpectedRequestCount < 0)
    {
        return Results.BadRequest(new { error = "ExpectedRequestCount должен быть >= 0." });
    }

    registration.Path = path;
    var session = store.Register(registration, options.PublicBaseUrl);
    return Results.Json(
        new MockRegistrationResponse
        {
            Id = session.Id,
            Url = session.Url,
            TtlSeconds = Math.Max(options.MinimumTtlSeconds, Math.Max(0, registration.TimeoutSeconds) + 60),
        },
        MockJson.Options);
});

api.MapGet("/{id}", (string id, MockSessionStore store) =>
{
    var session = store.Get(id);
    if (session is null)
    {
        return Results.NotFound(new { error = "Mock not found or expired." });
    }

    return Results.Json(store.Snapshot(session), MockJson.Options);
});

api.MapDelete("/{id}", (string id, MockSessionStore store) =>
{
    return store.Remove(id) ? Results.NoContent() : Results.NotFound();
});

app.MapMethods(
    "/m/{id}/{**requestPath}",
    new[] { "GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS" },
    async (HttpContext context, string id, string? requestPath, MockSessionStore store, TemplateEngine templates) =>
    {
        var session = store.Get(id);
        if (session is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsync("Mock not found or expired.");
            return;
        }

        var request = await ReadIncomingAsync(context, requestPath);
        var variables = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in session.Registration.Variables ?? new Dictionary<string, JsonElement>())
        {
            variables[pair.Key] = pair.Value;
        }

        var errors = MockRequestValidator.Validate(
            session.Registration,
            request,
            templates,
            variables);
        var resolved = MockResponseResolver.Resolve(
            session.Registration,
            request,
            templates,
            variables);

        var call = new MockCallSnapshot
        {
            Method = request.Method,
            Path = request.Path,
            PathAndQuery = request.PathAndQuery,
            Url = session.BaseUrl + request.PathAndQuery,
            Query = new Dictionary<string, string>(request.Query, StringComparer.OrdinalIgnoreCase),
            Headers = new Dictionary<string, string>(request.Headers, StringComparer.OrdinalIgnoreCase),
            Body = request.Body,
            ValidationErrors = errors,
            ResponseStatusCode = resolved.StatusCode,
            ResponseHeaders = new Dictionary<string, string>(resolved.Headers, StringComparer.OrdinalIgnoreCase),
            ResponseBody = resolved.Body,
            ReceivedAt = DateTimeOffset.UtcNow,
        };
        store.AddCall(session, call);

        context.Response.StatusCode = resolved.StatusCode;
        foreach (var pair in resolved.Headers)
        {
            if (string.Equals(pair.Key, "Content-Type", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(pair.Key, "Content-Length", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(pair.Key, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(pair.Key, "Connection", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            context.Response.Headers[pair.Key] = pair.Value;
        }

        context.Response.ContentType = resolved.Headers.TryGetValue("Content-Type", out var contentType)
            ? contentType
            : "application/json";
        await context.Response.WriteAsync(resolved.Body, Encoding.UTF8);
    });

app.Run();

static async Task<MockIncomingRequest> ReadIncomingAsync(HttpContext context, string? requestPath)
{
    var path = "/" + (requestPath ?? string.Empty).TrimStart('/');
    if (path == "/" && string.IsNullOrEmpty(requestPath))
    {
        path = "/";
    }

    var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var pair in context.Request.Query)
    {
        query[pair.Key] = pair.Value.LastOrDefault() ?? string.Empty;
    }

    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var pair in context.Request.Headers)
    {
        headers[pair.Key] = pair.Value.ToString();
    }

    using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
    var body = await reader.ReadToEndAsync();

    var pathAndQuery = path + context.Request.QueryString.Value;
    return new MockIncomingRequest(
        context.Request.Method,
        path,
        pathAndQuery,
        query,
        headers,
        body);
}

static string NormalizePathBase(string value)
{
    var trimmed = value.Trim().TrimEnd('/');
    if (trimmed.Length == 0 || trimmed == "/")
    {
        return string.Empty;
    }

    return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
}

static string? NormalizeMockPath(string? value)
{
    var path = (value ?? "/").Trim();
    if (path.Length == 0)
    {
        path = "/";
    }
    else if (!path.StartsWith('/'))
    {
        path = "/" + path;
    }

    if (path.Contains('?') || path.Contains('#'))
    {
        return null;
    }

    return path;
}

static bool TokenEquals(string provided, string expected)
{
    var providedBytes = Encoding.UTF8.GetBytes(provided);
    var expectedBytes = Encoding.UTF8.GetBytes(expected);
    return providedBytes.Length == expectedBytes.Length &&
           CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
}

/// <summary>Точка входа для WebApplicationFactory в тестах.</summary>
public partial class Program
{
}
