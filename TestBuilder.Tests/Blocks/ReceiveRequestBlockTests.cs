using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using TestBuilder.Blocks.Http;
using TestBuilder.Core.Checks;
using TestBuilder.Core.Execution;
using TestBuilder.Core.Templating;
using Xunit;
using ExecutionContext = TestBuilder.Core.Execution.ExecutionContext;

namespace TestBuilder.Tests.Blocks;

/// <summary>
/// Тесты блока «Прием запроса» (локальный мок-сервер).
/// </summary>
public sealed class ReceiveRequestBlockTests
{
    [Fact]
    public async Task Post_WithChecks_SendsConfiguredResponseAndSavesRequest()
    {
        var port = GetFreePort();
        var block = new ReceiveRequestBlock
        {
            Port = port,
            Path = "/hook",
            ExpectedMethod = ReceiveRequestMethod.Post,
            ExpectedHeaders =
            {
                new KeyValueItem { Key = "X-Check", Value = "ok" },
            },
            ExpectedQueryParams =
            {
                new KeyValueItem { Key = "source", Value = "test" },
            },
            RequestChecks =
            {
                new JsonPathCheck
                {
                    Path = "$.name",
                    Operator = CheckOperator.Equals,
                    ExpectedValue = "Ann",
                },
            },
            ResponseStatusCode = 201,
            ResponseHeaders =
            {
                new KeyValueItem { Key = "X-Result", Value = "created" },
            },
            ResponseBody = """{"id":"{{random.uuid}}","code":"{{random.string:6}}","echo":{$incoming.body.id}}""",
            SaveRequestVariable = "incoming",
            TimeoutSeconds = 5,
        };

        using var httpClient = new HttpClient(new HttpClientHandler { UseProxy = false });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var context = CreateContext(httpClient, cts.Token);
        var executeTask = block.ExecuteAsync(context);

        await Task.Delay(200);
        using var response = await SendWithRetryAsync(
            httpClient,
            () => new HttpRequestMessage(
                HttpMethod.Post,
                $"http://127.0.0.1:{port}/hook?source=test")
            {
                Content = new StringContent(
                    """{"name":"Ann","id":42}""",
                    Encoding.UTF8,
                    "application/json"),
                Headers = { { "X-Check", "ok" } },
            },
            cts.Token);
        var body = await response.Content.ReadAsStringAsync(cts.Token);
        var result = await executeTask;

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.GetValues("X-Result").Should().ContainSingle().Which.Should().Be("created");
        using var json = JsonDocument.Parse(body);
        Guid.TryParse(json.RootElement.GetProperty("id").GetString(), out _).Should().BeTrue();
        json.RootElement.GetProperty("code").GetString().Should().HaveLength(6);
        json.RootElement.GetProperty("echo").GetInt32().Should().Be(42);

        result.Success.Should().BeTrue(result.Message);
        context.Variables["incoming"].Should().BeOfType<JObject>();
        result.Output["requestMethod"].Should().Be("POST");
        result.Output["requestBody"].Should().Be("""{"name":"Ann","id":42}""");
    }

    [Fact]
    public async Task InvalidIncomingRequest_StillReceivesResponseAndFailsBlock()
    {
        var port = GetFreePort();
        var block = new ReceiveRequestBlock
        {
            Port = port,
            Path = "/hook",
            ExpectedMethod = ReceiveRequestMethod.Get,
            ResponseStatusCode = 200,
            ResponseBody = """{"accepted":true}""",
            TimeoutSeconds = 5,
        };

        using var httpClient = new HttpClient(new HttpClientHandler { UseProxy = false });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var executeTask = block.ExecuteAsync(CreateContext(httpClient, cts.Token));

        await Task.Delay(200);
        using var response = await SendWithRetryAsync(
            httpClient,
            () => new HttpRequestMessage(
                HttpMethod.Post,
                $"http://127.0.0.1:{port}/hook")
            {
                Content = new StringContent(
                    """{"name":"Ann"}""",
                    Encoding.UTF8,
                    "application/json"),
            },
            cts.Token);
        var result = await executeTask;

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(cts.Token)).Should().Contain("accepted");
        result.Success.Should().BeFalse();
        result.Output["validationErrors"].Should().BeOfType<string>()
            .Which.Should().Contain("POST");
    }

    [Fact]
    public async Task NoRequest_ReturnsTimeoutFailure()
    {
        var block = new ReceiveRequestBlock
        {
            Port = GetFreePort(),
            Path = "/hook",
            TimeoutSeconds = 1,
        };
        using var httpClient = new HttpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var result = await block.ExecuteAsync(CreateContext(httpClient, cts.Token));

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("не получен");
    }

    private static async Task<HttpResponseMessage> SendWithRetryAsync(
        HttpClient client,
        Func<HttpRequestMessage> requestFactory,
        CancellationToken ct)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            using var request = requestFactory();
            try
            {
                return await client.SendAsync(request, ct);
            }
            catch (HttpRequestException ex)
            {
                last = ex;
                await Task.Delay(100, ct);
            }
        }

        throw new InvalidOperationException("Не удалось подключиться к мок-серверу.", last);
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static ExecutionContext CreateContext(HttpClient httpClient, CancellationToken ct)
    {
        return new ExecutionContext
        {
            HttpClient = httpClient,
            Logger = NullLogger.Instance,
            CancellationToken = ct,
            Templates = new TemplateEngine(),
            Variables = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase),
        };
    }
}
