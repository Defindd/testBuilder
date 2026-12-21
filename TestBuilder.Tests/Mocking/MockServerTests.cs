using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TestBuilder.Blocks.Http;
using TestBuilder.Blocks.Mocking;
using TestBuilder.Core.Checks;
using TestBuilder.Core.Execution;
using TestBuilder.Core.Templating;
using TestBuilder.MockServer;
using Xunit;
using ExecutionContext = TestBuilder.Core.Execution.ExecutionContext;

namespace TestBuilder.Tests.Mocking;

/// <summary>
/// Интеграционные тесты TestBuilder.MockServer и удалённого режима блока.
/// </summary>
public sealed class MockServerTests
{
    [Fact]
    public async Task Server_AcceptsConcurrentCalls_EchoesAndResolvesTemplates()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var registration = new MockRegistration
        {
            Path = "/webhook",
            ExpectedMethod = ReceiveRequestMethod.Post,
            ExpectedHeaders = { new KeyValueItem { Key = "X-Token", Value = "abc" } },
            ExpectedQueryParams = { new KeyValueItem { Key = "source", Value = "test" } },
            ExpectedBodyContains = "Ann",
            RequestChecks = { new JsonPathCheck { Path = "$.name", Operator = CheckOperator.Equals, ExpectedValue = "Ann" } },
            ExpectedRequestCount = 2,
            ResponseStatusCode = 201,
            ResponseHeaders = { new KeyValueItem { Key = "X-Result", Value = "created" } },
            ResponseBody = """{"id":"{{random.uuid}}","code":"{{random.string:6}}","echo":{$incoming.body.id},"greeting":"{{greeting}}"}""",
            IncomingVariableName = "incoming",
            TimeoutSeconds = 10,
            Variables = { ["greeting"] = JsonSerializer.SerializeToElement("hello") },
        };

        var register = await client.PostAsJsonAsync(
            "/testBuilder/api/mocks",
            registration,
            MockJson.Options);
        register.StatusCode.Should().Be(HttpStatusCode.OK);
        var info = await register.Content.ReadFromJsonAsync<MockRegistrationResponse>(MockJson.Options);
        info.Should().NotBeNull();

        var url = $"/testBuilder/m/{info!.Id}/webhook?source=test";
        var firstTask = PostAsync(client, url, """{"name":"Ann","id":42}""");
        var secondTask = PostAsync(client, url, """{"name":"Ann","id":43}""");
        var responses = await Task.WhenAll(firstTask, secondTask);

        responses.Should().OnlyContain(response => response.StatusCode == HttpStatusCode.Created);
        responses.Should().OnlyContain(response => response.Headers.GetValues("X-Result").Contains("created"));
        var firstBody = await responses[0].Content.ReadAsStringAsync();
        var secondBody = await responses[1].Content.ReadAsStringAsync();
        using var firstJson = JsonDocument.Parse(firstBody);
        using var secondJson = JsonDocument.Parse(secondBody);
        firstJson.RootElement.GetProperty("echo").GetInt32().Should().Be(42);
        secondJson.RootElement.GetProperty("echo").GetInt32().Should().Be(43);
        firstJson.RootElement.GetProperty("greeting").GetString().Should().Be("hello");
        firstJson.RootElement.GetProperty("code").GetString().Should().HaveLength(6);
        firstJson.RootElement.GetProperty("id").GetString()
            .Should().NotBe(secondJson.RootElement.GetProperty("id").GetString());

        var state = await client.GetFromJsonAsync<MockStateResponse>(
            $"/testBuilder/api/mocks/{info.Id}",
            MockJson.Options);
        state.Should().NotBeNull();
        state!.ReceivedCount.Should().Be(2);
        state.Completed.Should().BeTrue();
        state.Calls.Should().HaveCount(2);
        state.Calls.Should().OnlyContain(call => call.ValidationErrors.Count == 0);
    }

    [Fact]
    public async Task Server_SendsResponseEvenWhenValidationFails()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var registration = new MockRegistration
        {
            Path = "/webhook",
            ExpectedMethod = ReceiveRequestMethod.Get,
            ExpectedRequestCount = 1,
            ResponseStatusCode = 202,
            ResponseBody = """{"accepted":true}""",
            TimeoutSeconds = 10,
        };

        var register = await client.PostAsJsonAsync("/testBuilder/api/mocks", registration, MockJson.Options);
        var info = await register.Content.ReadFromJsonAsync<MockRegistrationResponse>(MockJson.Options);
        info.Should().NotBeNull();

        var response = await PostAsync(client, $"/testBuilder/m/{info!.Id}/webhook", """{"name":"Ann"}""");
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await response.Content.ReadAsStringAsync()).Should().Contain("accepted");

        var state = await client.GetFromJsonAsync<MockStateResponse>(
            $"/testBuilder/api/mocks/{info.Id}",
            MockJson.Options);
        state!.Calls.Should().ContainSingle();
        state.Calls[0].ValidationErrors.Should().Contain(error => error.Contains("POST"));
    }

    [Fact]
    public async Task RemoteBlock_RegistersWaitsForTwoCallsAndSavesResult()
    {
        await using var factory = CreateFactory();
        var store = factory.Services.GetRequiredService<MockSessionStore>();
        using var client = factory.CreateClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var context = new ExecutionContext
        {
            HttpClient = client,
            Logger = NullLogger.Instance,
            CancellationToken = cts.Token,
            Templates = new TemplateEngine(),
            Variables = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase),
        };
        var block = new ReceiveRequestBlock
        {
            Mode = ReceiveRequestMode.Remote,
            ServiceBaseUrl = "http://localhost/testBuilder",
            Path = "/remote",
            ExpectedMethod = ReceiveRequestMethod.Post,
            ExpectedRequestCount = 2,
            ResponseStatusCode = 201,
            ResponseBody = """{"id":"{{random.uuid}}","echo":{$incoming.body.id}}""",
            SaveRequestVariable = "incoming",
            TimeoutSeconds = 10,
        };

        var executeTask = block.ExecuteAsync(context);
        MockSession? session = null;
        for (var i = 0; i < 100 && session is null; i++)
        {
            session = store.GetAll().FirstOrDefault();
            if (session is null)
            {
                await Task.Delay(50, cts.Token);
            }
        }

        session.Should().NotBeNull();
        var url = $"/testBuilder/m/{session!.Id}/remote";
        var responses = await Task.WhenAll(
            PostAsync(client, url, """{"id":42}"""),
            PostAsync(client, url, """{"id":43}"""));
        responses.Should().OnlyContain(response => response.StatusCode == HttpStatusCode.Created);

        var result = await executeTask;
        result.Success.Should().BeTrue(result.Message);
        result.Output["requestCount"].Should().Be(2);
        result.Output["requestMethod"].Should().Be("POST");
        var requestList = result.Output["requests"].Should()
            .BeOfType<List<Dictionary<string, object>>>().Which;
        requestList.Should().HaveCount(2);
        requestList.Select(item => item["requestBody"]).Should()
            .Contain("""{"id":42}""").And.Contain("""{"id":43}""");
        context.Variables.Should().ContainKey("incoming");
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("PathBase", "/testBuilder");
            builder.UseSetting("PublicBaseUrl", "http://localhost/testBuilder");
        });
    }

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client,
        string url,
        string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Token", "abc");
        return await client.SendAsync(request);
    }
}
