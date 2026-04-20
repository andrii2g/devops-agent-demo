using System.Text.Json;
using DevOpsAgent.Demo.Docker;
using DevOpsAgent.Demo.Models;

namespace DevOpsAgent.Demo.Tools;

public sealed class ToolRegistry
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly DockerToolExecutor _executor;

    public ToolRegistry(DockerToolExecutor executor)
    {
        _executor = executor;
    }

    public List<object> GetToolDefinitions() =>
    [
        Function("write_workspace_file", "Write a UTF-8 text file inside the demo workspace.", new
        {
            type = "object",
            properties = new
            {
                relativePath = new { type = "string", description = "Relative path under the workspace, for example hello-nginx/Dockerfile" },
                content = new { type = "string", description = "Full file content to write" }
            },
            required = new[] { "relativePath", "content" },
            additionalProperties = false
        }),
        Function("docker_build_image", "Build a Docker image from a workspace Dockerfile. Only demo-prefixed image names are allowed.", new
        {
            type = "object",
            properties = new
            {
                contextRelativePath = new { type = "string" },
                dockerfileRelativePath = new { type = "string" },
                imageName = new { type = "string" }
            },
            required = new[] { "contextRelativePath", "dockerfileRelativePath", "imageName" },
            additionalProperties = false
        }),
        Function("docker_run_container", "Run a demo container from an allowlisted base image or a demo-built image. The tool itself enforces safe flags.", new
        {
            type = "object",
            properties = new
            {
                imageName = new { type = "string" },
                containerName = new { type = "string" },
                hostPort = new { type = "integer" },
                containerPort = new { type = "integer" },
                environment = new
                {
                    anyOf = new object[]
                    {
                        new { type = "object", additionalProperties = new { type = "string" } },
                        new { type = "null" }
                    }
                }
            },
            required = new[] { "imageName", "containerName", "hostPort", "containerPort", "environment" },
            additionalProperties = false
        }),
        Function("docker_list_containers", "List demo containers only.", new
        {
            type = "object",
            properties = new { },
            additionalProperties = false
        }),
        Function("docker_list_images", "List demo images only.", new
        {
            type = "object",
            properties = new { },
            additionalProperties = false
        }),
        Function("docker_stop_container", "Stop a demo container.", new
        {
            type = "object",
            properties = new
            {
                containerName = new { type = "string" }
            },
            required = new[] { "containerName" },
            additionalProperties = false
        }),
        Function("docker_remove_container", "Remove a demo container. Use this to clean up an exited or conflicting demo container before rerunning it.", new
        {
            type = "object",
            properties = new
            {
                containerName = new { type = "string" }
            },
            required = new[] { "containerName" },
            additionalProperties = false
        }),
        Function("docker_remove_image", "Remove a demo image. Use this to discard a stale devops-demo image before rebuilding it from the current workspace files.", new
        {
            type = "object",
            properties = new
            {
                imageName = new { type = "string" }
            },
            required = new[] { "imageName" },
            additionalProperties = false
        }),
        Function("docker_get_logs", "Get logs from a demo container.", new
        {
            type = "object",
            properties = new
            {
                containerName = new { type = "string" },
                tail = new
                {
                    anyOf = new object[]
                    {
                        new { type = "integer" },
                        new { type = "null" }
                    }
                }
            },
            required = new[] { "containerName", "tail" },
            additionalProperties = false
        }),
        Function("docker_inspect_container", "Inspect a demo container.", new
        {
            type = "object",
            properties = new
            {
                containerName = new { type = "string" }
            },
            required = new[] { "containerName" },
            additionalProperties = false
        }),
        Function("docker_http_check", "Perform a localhost HTTP GET request to verify a demo container is serving traffic.", new
        {
            type = "object",
            properties = new
            {
                url = new { type = "string" }
            },
            required = new[] { "url" },
            additionalProperties = false
        }),
        Function("docker_check_service_health", "Check whether a demo container is healthy by inspecting container state and optionally checking a localhost URL.", new
        {
            type = "object",
            properties = new
            {
                containerName = new { type = "string" },
                url = new
                {
                    anyOf = new object[]
                    {
                        new { type = "string" },
                        new { type = "null" }
                    }
                }
            },
            required = new[] { "containerName", "url" },
            additionalProperties = false
        }),
        Function("docker_wait_for_service", "Start checking a demo service after it is launched: poll container health and optional localhost HTTP reachability for a few attempts with delays.", new
        {
            type = "object",
            properties = new
            {
                containerName = new { type = "string" },
                url = new
                {
                    anyOf = new object[]
                    {
                        new { type = "string" },
                        new { type = "null" }
                    }
                },
                maxAttempts = new
                {
                    anyOf = new object[]
                    {
                        new { type = "integer" },
                        new { type = "null" }
                    }
                },
                delayMilliseconds = new
                {
                    anyOf = new object[]
                    {
                        new { type = "integer" },
                        new { type = "null" }
                    }
                }
            },
            required = new[] { "containerName", "url", "maxAttempts", "delayMilliseconds" },
            additionalProperties = false
        }),
        Function("docker_exec_safe", "Run a read-only allowlisted command inside a demo container. Allowed commands are pwd, ls, cat, printenv, ps.", new
        {
            type = "object",
            properties = new
            {
                containerName = new { type = "string" },
                command = new { type = "string" },
                arguments = new
                {
                    anyOf = new object[]
                    {
                        new { type = "array", items = new { type = "string" } },
                        new { type = "null" }
                    }
                }
            },
            required = new[] { "containerName", "command", "arguments" },
            additionalProperties = false
        })
    ];

    public async Task<ToolExecutionResult> ExecuteAsync(string toolName, string argumentsJson)
    {
        return toolName switch
        {
            "write_workspace_file" => await _executor.WriteWorkspaceFileAsync(Deserialize<WriteWorkspaceFileArgs>(argumentsJson)),
            "docker_build_image" => await _executor.BuildImageAsync(Deserialize<BuildImageArgs>(argumentsJson)),
            "docker_run_container" => await _executor.RunContainerAsync(Deserialize<RunContainerArgs>(argumentsJson)),
            "docker_list_containers" => await _executor.ListContainersAsync(),
            "docker_list_images" => await _executor.ListImagesAsync(),
            "docker_stop_container" => await _executor.StopContainerAsync(Deserialize<StopContainerArgs>(argumentsJson)),
            "docker_remove_container" => await _executor.RemoveContainerAsync(Deserialize<RemoveContainerArgs>(argumentsJson)),
            "docker_remove_image" => await _executor.RemoveImageAsync(Deserialize<RemoveImageArgs>(argumentsJson)),
            "docker_get_logs" => await _executor.GetLogsAsync(Deserialize<LogsArgs>(argumentsJson)),
            "docker_inspect_container" => await _executor.InspectContainerAsync(Deserialize<InspectArgs>(argumentsJson)),
            "docker_http_check" => await _executor.HttpCheckAsync(Deserialize<HttpCheckArgs>(argumentsJson)),
            "docker_check_service_health" => await _executor.CheckServiceHealthAsync(Deserialize<ServiceHealthArgs>(argumentsJson)),
            "docker_wait_for_service" => await _executor.WaitForServiceAsync(Deserialize<WaitForServiceArgs>(argumentsJson)),
            "docker_exec_safe" => await _executor.ExecSafeAsync(Deserialize<ExecArgs>(argumentsJson)),
            _ => new ToolExecutionResult(false, $"Unknown tool: {toolName}")
        };
    }

    private static T Deserialize<T>(string json)
        => JsonSerializer.Deserialize<T>(json, JsonOptions)
           ?? throw new InvalidOperationException($"Could not deserialize tool arguments to {typeof(T).Name}.");

    private static object Function(string name, string description, object parameters) => new
    {
        type = "function",
        name,
        description,
        parameters,
        strict = true
    };
}
