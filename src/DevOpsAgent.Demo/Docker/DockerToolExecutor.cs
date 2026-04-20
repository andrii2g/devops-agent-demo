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

        if (LooksLikeNginxImage(args.ImageName))
        {
            // Nginx needs writable temp/runtime paths even when the root filesystem is read-only.
            dockerArgs.Add("--tmpfs");
            dockerArgs.Add("/var/cache/nginx");
            dockerArgs.Add("--tmpfs");
            dockerArgs.Add("/var/run");
            dockerArgs.Add("--tmpfs");
            dockerArgs.Add("/tmp");
            // The stock nginx image needs a very small capability set to chown temp dirs,
            // switch worker uid/gid, and bind to port 80 inside the container.
            dockerArgs.Add("--cap-add");
            dockerArgs.Add("CHOWN");
            dockerArgs.Add("--cap-add");
            dockerArgs.Add("SETUID");
            dockerArgs.Add("--cap-add");
            dockerArgs.Add("SETGID");
            dockerArgs.Add("--cap-add");
            dockerArgs.Add("NET_BIND_SERVICE");
        }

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

    public async Task<ToolExecutionResult> StopContainerAsync(StopContainerArgs args)
    {
        var containerName = _guard.ValidateContainerName(args.ContainerName);
        var (exitCode, stdout, stderr) = await _dockerCli.RunAsync("stop", containerName);
        return BuildDockerResult(exitCode, stdout, stderr, "docker stop");
    }

    public async Task<ToolExecutionResult> RemoveContainerAsync(RemoveContainerArgs args)
    {
        var containerName = _guard.ValidateContainerName(args.ContainerName);
        var (exitCode, stdout, stderr) = await _dockerCli.RunAsync("rm", "-f", containerName);
        return BuildDockerResult(exitCode, stdout, stderr, "docker rm");
    }

    public async Task<ToolExecutionResult> RemoveImageAsync(RemoveImageArgs args)
    {
        var imageName = _guard.ValidateDemoImageName(args.ImageName);
        var (exitCode, stdout, stderr) = await _dockerCli.RunAsync("rmi", "-f", imageName);
        return BuildDockerResult(exitCode, stdout, stderr, "docker rmi");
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

        var attempts = Math.Max(1, _options.HttpCheckRetryCount);

        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                using var response = await client.GetAsync(uri);
                var body = await response.Content.ReadAsStringAsync();

                var payload = new
                {
                    url = args.Url,
                    attempt,
                    attempts,
                    status = (int)response.StatusCode,
                    response.ReasonPhrase,
                    headers = response.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value)),
                    bodyPreview = body.Length > 800 ? body[..800] : body
                };

                return new(response.IsSuccessStatusCode, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (TaskCanceledException) when (attempt < attempts)
            {
                await Task.Delay(_options.HttpCheckRetryDelayMilliseconds);
            }
            catch (HttpRequestException) when (attempt < attempts)
            {
                await Task.Delay(_options.HttpCheckRetryDelayMilliseconds);
            }
            catch (TaskCanceledException ex)
            {
                return BuildHttpFailure("timeout", ex.Message, args.Url, attempt, attempts);
            }
            catch (HttpRequestException ex)
            {
                return BuildHttpFailure("request_error", ex.Message, args.Url, attempt, attempts);
            }
        }

        return BuildHttpFailure("request_error", "HTTP check exhausted all retry attempts.", args.Url, attempts, attempts);
    }

    public async Task<ToolExecutionResult> CheckServiceHealthAsync(ServiceHealthArgs args)
    {
        var containerName = _guard.ValidateContainerName(args.ContainerName);
        var (inspectExitCode, inspectStdout, inspectStderr) = await _dockerCli.RunAsync(
            "inspect",
            "--format",
            "{{json .State}}",
            containerName);

        if (inspectExitCode != 0)
        {
            return BuildDockerResult(inspectExitCode, inspectStdout, inspectStderr, "docker inspect");
        }

        object? containerState;
        try
        {
            containerState = JsonSerializer.Deserialize<JsonElement>(inspectStdout.Trim());
        }
        catch (JsonException)
        {
            containerState = inspectStdout.Trim();
        }

        ToolExecutionResult? httpCheckResult = null;
        if (!string.IsNullOrWhiteSpace(args.Url))
        {
            httpCheckResult = await HttpCheckAsync(new HttpCheckArgs(args.Url));
        }

        var payload = new
        {
            operation = "docker_check_service_health",
            containerName,
            containerState,
            httpCheck = httpCheckResult is null ? null : DeserializeToolOutput(httpCheckResult.Output),
            healthy = InferHealthy(containerState, httpCheckResult)
        };

        return new(InferHealthy(containerState, httpCheckResult), JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    public async Task<ToolExecutionResult> WaitForServiceAsync(WaitForServiceArgs args)
    {
        var containerName = _guard.ValidateContainerName(args.ContainerName);
        var maxAttempts = Math.Clamp(args.MaxAttempts ?? 3, 1, 10);
        var delayMilliseconds = Math.Clamp(args.DelayMilliseconds ?? 1000, 200, 10000);
        var attempts = new List<object>();
        ToolExecutionResult? lastResult = null;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            lastResult = await CheckServiceHealthAsync(new ServiceHealthArgs(containerName, args.Url));
            attempts.Add(new
            {
                attempt,
                result = DeserializeToolOutput(lastResult.Output)
            });

            if (lastResult.Success)
            {
                break;
            }

            if (attempt < maxAttempts)
            {
                await Task.Delay(delayMilliseconds);
            }
        }

        var payload = new
        {
            operation = "docker_wait_for_service",
            containerName,
            url = args.Url,
            maxAttempts,
            delayMilliseconds,
            healthy = lastResult?.Success ?? false,
            attempts
        };

        return new(lastResult?.Success ?? false, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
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

    private static bool LooksLikeNginxImage(string imageName)
    {
        return imageName.Contains("nginx", StringComparison.OrdinalIgnoreCase);
    }

    private static object? DeserializeToolOutput(string output)
    {
        try
        {
            return JsonSerializer.Deserialize<JsonElement>(output);
        }
        catch (JsonException)
        {
            return output;
        }
    }

    private static bool InferHealthy(object? containerState, ToolExecutionResult? httpCheckResult)
    {
        var running = false;
        var healthStatus = string.Empty;

        if (containerState is JsonElement stateElement && stateElement.ValueKind == JsonValueKind.Object)
        {
            if (stateElement.TryGetProperty("Running", out var runningElement) &&
                (runningElement.ValueKind == JsonValueKind.True || runningElement.ValueKind == JsonValueKind.False))
            {
                running = runningElement.GetBoolean();
            }

            if (stateElement.TryGetProperty("Health", out var healthElement) &&
                healthElement.ValueKind == JsonValueKind.Object &&
                healthElement.TryGetProperty("Status", out var statusElement) &&
                statusElement.ValueKind == JsonValueKind.String)
            {
                healthStatus = statusElement.GetString() ?? string.Empty;
            }
        }

        var containerHealthy = running && (string.IsNullOrWhiteSpace(healthStatus) || string.Equals(healthStatus, "healthy", StringComparison.OrdinalIgnoreCase));
        return httpCheckResult is null ? containerHealthy : containerHealthy && httpCheckResult.Success;
    }

    private static ToolExecutionResult BuildHttpFailure(string errorType, string message, string url, int? attempt = null, int? attempts = null)
    {
        var payload = new
        {
            url,
            success = false,
            errorType,
            message,
            attempt,
            attempts
        };

        return new(false, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }
}
