using System.Text;
using System.Text.Json;
using DevOpsAgent.Demo.Config;
using DevOpsAgent.Demo.Models;

namespace DevOpsAgent.Demo.Docker;

public sealed class DockerToolExecutor
{
    private readonly DockerCli _dockerCli;
    private readonly DockerCommandGuard _guard;
    private readonly AgentOptions _options;
    private readonly IHttpClientFactory _httpClientFactory;

    public DockerToolExecutor(DockerCli dockerCli, DockerCommandGuard guard, AgentOptions options, IHttpClientFactory httpClientFactory)
    {
        _dockerCli = dockerCli;
        _guard = guard;
        _options = options;
        _httpClientFactory = httpClientFactory;
    }

    public async Task<ToolExecutionResult> WriteWorkspaceFileAsync(WriteWorkspaceFileArgs args)
    {
        var fullPath = _guard.ValidateWorkspaceRelativePath(args.RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, args.Content, Encoding.UTF8);
        return new(true, $"Wrote file: {fullPath}");
    }

    public async Task<ToolExecutionResult> BuildImageAsync(BuildImageArgs args)
    {
        var contextPath = _guard.ValidateWorkspaceRelativePath(args.ContextRelativePath);
        var dockerfilePath = _guard.ValidateWorkspaceRelativePath(args.DockerfileRelativePath);
        var imageName = _guard.ValidateImageName(args.ImageName);

        var (exitCode, stdout, stderr) = await _dockerCli.RunAsync(
            "build",
            "-t", imageName,
            "-f", dockerfilePath,
            contextPath);

        return BuildDockerResult(exitCode, stdout, stderr, "docker build");
    }

    public async Task<ToolExecutionResult> RunContainerAsync(RunContainerArgs args)
    {
        _guard.ValidateAllowedBaseOrDemoImage(args.ImageName);
        var containerName = _guard.ValidateContainerName(args.ContainerName);
        _guard.ValidatePort(args.HostPort);
        _guard.ValidateContainerPort(args.ContainerPort);

        var dockerArgs = new List<string>
        {
            "run",
            "-d",
            "--name", containerName,
            "-p", $"{args.HostPort}:{args.ContainerPort}",
            "--read-only",
            "--cap-drop", "ALL"
        };

        if (args.Environment is not null)
        {
            foreach (var pair in args.Environment)
            {
                dockerArgs.Add("-e");
                dockerArgs.Add($"{pair.Key}={pair.Value}");
            }
        }

        dockerArgs.Add(args.ImageName);

        var (exitCode, stdout, stderr) = await _dockerCli.RunAsync(dockerArgs.ToArray());
        return BuildDockerResult(exitCode, stdout, stderr, "docker run");
    }

    public async Task<ToolExecutionResult> ListContainersAsync()
    {
        var (exitCode, stdout, stderr) = await _dockerCli.RunAsync(
            "ps",
            "-a",
            "--filter", $"name={_options.ContainerNamePrefix}",
            "--format", "{{json .}}");

        return BuildDockerResult(exitCode, stdout, stderr, "docker ps");
    }

    public async Task<ToolExecutionResult> ListImagesAsync()
    {
        var (exitCode, stdout, stderr) = await _dockerCli.RunAsync(
            "images",
            _options.ImageNamePrefix + "*",
            "--format", "{{json .}}");

        return BuildDockerResult(exitCode, stdout, stderr, "docker images");
    }

    public async Task<ToolExecutionResult> GetLogsAsync(LogsArgs args)
    {
        var containerName = _guard.ValidateContainerName(args.ContainerName);
        var tail = Math.Clamp(args.Tail, 1, 500);

        var (exitCode, stdout, stderr) = await _dockerCli.RunAsync(
            "logs",
            "--tail", tail.ToString(),
            containerName);

        return BuildDockerResult(exitCode, stdout, stderr, "docker logs");
    }

    public async Task<ToolExecutionResult> InspectContainerAsync(InspectArgs args)
    {
        var containerName = _guard.ValidateContainerName(args.ContainerName);
        var (exitCode, stdout, stderr) = await _dockerCli.RunAsync("inspect", containerName);
        return BuildDockerResult(exitCode, stdout, stderr, "docker inspect");
    }

    public async Task<ToolExecutionResult> ExecSafeAsync(ExecArgs args)
    {
        var containerName = _guard.ValidateContainerName(args.ContainerName);
        _guard.ValidateExecCommand(args.Command, args.Arguments ?? []);

        var dockerArgs = new List<string> { "exec", containerName, args.Command };
        dockerArgs.AddRange(args.Arguments ?? []);

        var (exitCode, stdout, stderr) = await _dockerCli.RunAsync(dockerArgs.ToArray());
        return BuildDockerResult(exitCode, stdout, stderr, "docker exec");
    }

    public async Task<ToolExecutionResult> HttpCheckAsync(HttpCheckArgs args)
    {
        if (!Uri.TryCreate(args.Url, UriKind.Absolute, out var uri))
        {
            return BuildHttpFailure("validation_error", "Invalid absolute URL.", args.Url);
        }

        if (uri.Host is not ("localhost" or "127.0.0.1"))
        {
            return BuildHttpFailure("validation_error", "Only localhost HTTP checks are allowed.", args.Url);
        }

        if (uri.Port < _options.PortRangeMin || uri.Port > _options.PortRangeMax)
        {
            return BuildHttpFailure("validation_error", "Port is outside the allowed demo range.", args.Url);
        }

        var client = _httpClientFactory.CreateClient(nameof(DockerToolExecutor));
        client.Timeout = TimeSpan.FromSeconds(_options.HttpCheckTimeoutSeconds);

        try
        {
            using var response = await client.GetAsync(uri);
            var body = await response.Content.ReadAsStringAsync();

            var payload = new
            {
                url = args.Url,
                status = (int)response.StatusCode,
                response.ReasonPhrase,
                headers = response.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value)),
                bodyPreview = body.Length > 800 ? body[..800] : body
            };

            return new(response.IsSuccessStatusCode, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (TaskCanceledException ex)
        {
            return BuildHttpFailure("timeout", ex.Message, args.Url);
        }
        catch (HttpRequestException ex)
        {
            return BuildHttpFailure("request_error", ex.Message, args.Url);
        }
    }

    private static ToolExecutionResult BuildDockerResult(int exitCode, string stdout, string stderr, string operation)
    {
        var payload = new
        {
            operation,
            exitCode,
            stdout,
            stderr
        };

        return new(exitCode == 0, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static ToolExecutionResult BuildHttpFailure(string errorType, string message, string url)
    {
        var payload = new
        {
            url,
            success = false,
            errorType,
            message
        };

        return new(false, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }
}
