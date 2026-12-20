using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TestBuilder.UI.Updates;
using Xunit;

namespace TestBuilder.Tests.UI;

/// <summary>
/// Проверки релизной проверки обновлений.
/// </summary>
public sealed class UpdateServiceTests
{
    [Fact]
    public async Task CheckForUpdatesAsync_ReturnsNewerReleaseWithAssets()
    {
        const string json = """
                            {
                              "tag_name": "v2.1.0",
                              "name": "Test Builder 2.1.0",
                              "body": "Release notes",
                              "assets": [
                                {
                                  "name": "TestBuilder.UI.exe",
                                  "browser_download_url": "https://example.test/TestBuilder.UI.exe",
                                  "size": 12345
                                },
                                {
                                  "name": "TestBuilder.UI.exe.sha256",
                                  "browser_download_url": "https://example.test/TestBuilder.UI.exe.sha256",
                                  "size": 80
                                }
                              ]
                            }
                            """;
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });
        var service = new UpdateService(
            new HttpClient(handler),
            NullLogger.Instance,
            new Version(1, 0, 0));
        var options = new UpdateOptions { Owner = "owner", Repository = "repo" };

        var info = await service.CheckForUpdatesAsync(options, CancellationToken.None);

        info.Should().NotBeNull();
        info!.Version.Should().Be(new Version(2, 1, 0));
        info.Tag.Should().Be("v2.1.0");
        info.DownloadUrl.Should().Be("https://example.test/TestBuilder.UI.exe");
        info.ChecksumUrl.Should().Be("https://example.test/TestBuilder.UI.exe.sha256");
        info.AssetSize.Should().Be(12345);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ApiRateLimited_FallsBackToWebRedirect()
    {
        var handler = new StubHandler(request =>
        {
            if (string.Equals(request.RequestUri?.Host, "api.github.com", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.RequestMessage = new HttpRequestMessage(
                HttpMethod.Get,
                "https://github.com/owner/repo/releases/tag/v2.0.0");
            return response;
        });
        var service = new UpdateService(
            new HttpClient(handler),
            NullLogger.Instance,
            new Version(1, 0, 0));

        var info = await service.CheckForUpdatesAsync(
            new UpdateOptions { Owner = "owner", Repository = "repo" },
            CancellationToken.None);

        info.Should().NotBeNull();
        info!.Version.Should().Be(new Version(2, 0, 0));
        info.DownloadUrl.Should().Be(
            "https://github.com/owner/repo/releases/download/v2.0.0/TestBuilder.UI.exe");
        info.ChecksumUrl.Should().Be(
            "https://github.com/owner/repo/releases/download/v2.0.0/TestBuilder.UI.exe.sha256");
    }

    [Fact]
    public async Task CheckForUpdatesAsync_SameOrOlderRelease_ReturnsNull()
    {
        const string json = """{"tag_name":"v1.0.0","assets":[]}""";
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });
        var service = new UpdateService(
            new HttpClient(handler),
            NullLogger.Instance,
            new Version(1, 0, 0));

        var info = await service.CheckForUpdatesAsync(
            new UpdateOptions { Owner = "owner", Repository = "repo" },
            CancellationToken.None);

        info.Should().BeNull();
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(_handler(request));
        }
    }
}
