using System.Net;
using DevOpsAgent.Demo.Config;
using DevOpsAgent.Demo.Docker;
using Xunit;

namespace DevOpsAgent.Demo.Tests;

public sealed class DockerToolExecutorTests
{
    [Fact]
    public async Task HttpCheckAsync_ReturnsStructuredTimeoutFailure()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "workspace");
        var executor = CreateExecutor(workspaceRoot, new ThrowingHandler(new TaskCanceledException("Timed out waiting for localhost.")));

        var result = await executor.HttpCheckAsync(new("http://localhost:8088/"));

        Assert.False(result.Success);
        Assert.Contains("\"errorType\": \"timeout\"", result.Output, StringComparison.Ordinal);
        Assert.Contains("\"url\": \"http://localhost:8088/\"", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HttpCheckAsync_ReturnsStructuredSuccessPayload()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "workspace");
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("hello from nginx")
        };
        var executor = CreateExecutor(workspaceRoot, new StaticResponseHandler(response));

        var result = await executor.HttpCheckAsync(new("http://localhost:8088/"));

        Assert.True(result.Success);
        Assert.Contains("\"status\": 200", result.Output, StringComparison.Ordinal);
        Assert.Contains("hello from nginx", result.Output, StringComparison.Ordinal);
    }

    private static DockerToolExecutor CreateExecutor(string workspaceRoot, HttpMessageHandler handler)
    {
        Directory.CreateDirectory(workspaceRoot);

        var options = new AgentOptions
        {
            WorkspacePath = workspaceRoot,
            PortRangeMin = 8000,
            PortRangeMax = 8999,
            HttpCheckTimeoutSeconds = 1
        };

        return new DockerToolExecutor(
            new DockerCli(),
            new DockerCommandGuard(options),
            options,
            new FakeHttpClientFactory(handler));
    }

    private sealed class FakeHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;

        public FakeHttpClientFactory(HttpMessageHandler handler)
        {
            _client = new HttpClient(handler, disposeHandler: true);
        }

        public HttpClient CreateClient(string name) => _client;
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        private readonly Exception _exception;

        public ThrowingHandler(Exception exception)
        {
            _exception = exception;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromException<HttpResponseMessage>(_exception);
        }
    }

    private sealed class StaticResponseHandler : HttpMessageHandler
    {
        private readonly HttpResponseMessage _response;

        public StaticResponseHandler(HttpResponseMessage response)
        {
            _response = response;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_response);
        }
    }
}
