using System.Text;
using DevOpsAgent.Demo.Config;
using DevOpsAgent.Demo.Docker;
using DevOpsAgent.Demo.Models;
using DevOpsAgent.Demo.OpenAI;
using DevOpsAgent.Demo.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);
var appBasePath = AppContext.BaseDirectory;

builder.Configuration
    .SetBasePath(appBasePath)
    .AddJsonFile("appsettings.json", optional: false)
    .AddUserSecrets<Program>(optional: true, reloadOnChange: true)
    .AddEnvironmentVariables();

var options = builder.Configuration.GetSection("Agent").Get<AgentOptions>() ?? new AgentOptions();
Directory.CreateDirectory(Path.GetFullPath(options.WorkspacePath));

builder.Services.AddSingleton(options);
builder.Services.AddSingleton<DockerCommandGuard>();
builder.Services.AddSingleton<DockerCli>();
builder.Services.AddHttpClient<ResponsesApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.openai.com/v1/");
    client.Timeout = TimeSpan.FromMinutes(3);
});
builder.Services.AddHttpClient(nameof(DockerToolExecutor));
builder.Services.AddSingleton<DockerToolExecutor>();
builder.Services.AddSingleton<ToolRegistry>();

using var host = builder.Build();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("DevOpsAgent.Demo");
var responsesClient = host.Services.GetRequiredService<ResponsesApiClient>();
var toolRegistry = host.Services.GetRequiredService<ToolRegistry>();

Console.WriteLine("DevOpsAgent.Demo");
Console.WriteLine("Type a request, or 'exit' to quit.");
Console.WriteLine();

while (true)
{
    Console.Write("> ");
    var userInput = Console.ReadLine();

    if (string.IsNullOrWhiteSpace(userInput))
    {
        continue;
    }

    if (string.Equals(userInput, "exit", StringComparison.OrdinalIgnoreCase))
    {
        break;
    }

    try
    {
        var directToolResult = await TryExecuteDirectToolAsync(userInput, toolRegistry);
        if (directToolResult is not null)
        {
            Console.WriteLine();
            Console.WriteLine(directToolResult);
            Console.WriteLine();
            continue;
        }

        var result = await RunAgentAsync(userInput, options, responsesClient, toolRegistry, logger);
        Console.WriteLine();
        Console.WriteLine(result);
        Console.WriteLine();
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Agent failed.");
        Console.WriteLine();
        Console.WriteLine($"ERROR: {ex.Message}");
        Console.WriteLine();
    }
}

static async Task<string?> TryExecuteDirectToolAsync(string userInput, ToolRegistry toolRegistry)
{
    var normalized = userInput.Trim().ToLowerInvariant();

    if (normalized.Contains("list") && normalized.Contains("container"))
    {
        var result = await toolRegistry.ExecuteAsync("docker_list_containers", "{}");
        return result.Output;
    }

    if (normalized.Contains("list") && normalized.Contains("image"))
    {
        var result = await toolRegistry.ExecuteAsync("docker_list_images", "{}");
        return result.Output;
    }

    if (normalized.Contains("healthy") || (normalized.Contains("health") && normalized.Contains("service")))
    {
        const string defaultContainerName = "devops-demo-nginx-minimal";
        const string defaultUrl = "http://localhost:8088/";
        var result = await toolRegistry.ExecuteAsync("docker_check_service_health", $"{{\"containerName\":\"{defaultContainerName}\",\"url\":\"{defaultUrl}\"}}");
        return result.Output;
    }

    return null;
}

static async Task<string> RunAgentAsync(
    string userInput,
    AgentOptions options,
    ResponsesApiClient responsesClient,
    ToolRegistry toolRegistry,
    ILogger logger)
{
    List<object> pendingInputItems =
    [
        new
        {
            role = "user",
            content = userInput
        }
    ];

    string? previousResponseId = null;

    for (var round = 1; round <= options.MaxToolRounds; round++)
    {
        logger.LogInformation("Starting round {Round}", round);

        var request = new ResponsesCreateRequest
        {
            Model = Environment.GetEnvironmentVariable("OPENAI_MODEL") ?? options.OpenAiModel,
            PreviousResponseId = previousResponseId,
            Instructions = BuildInstructions(options),
            Tools = toolRegistry.GetToolDefinitions(),
            ToolChoice = previousResponseId is null ? "required" : "auto",
            Input = pendingInputItems
        };

        var response = await responsesClient.CreateResponseAsync(request);
        var toolCalls = response.Output.Where(x => string.Equals(x.Type, "function_call", StringComparison.Ordinal)).ToList();

        if (toolCalls.Count == 0)
        {
            return ExtractAssistantText(response);
        }

        if (string.IsNullOrWhiteSpace(response.Id))
        {
            throw new InvalidOperationException("OpenAI response did not include an id required for multi-round tool calling.");
        }

        previousResponseId = response.Id;
        pendingInputItems = [];

        foreach (var toolCall in toolCalls)
        {
            var toolName = toolCall.Name ?? string.Empty;
            var arguments = toolCall.Arguments ?? "{}";
            logger.LogInformation("Tool call: {ToolName} {Arguments}", toolName, arguments);

            ToolExecutionResult toolResult;
            try
            {
                toolResult = await toolRegistry.ExecuteAsync(toolName, arguments);
            }
            catch (Exception ex)
            {
                toolResult = new ToolExecutionResult(false, SerializeToolError(toolName, ex));
            }

            pendingInputItems.Add(new
            {
                type = "function_call_output",
                call_id = toolCall.CallId,
                output = toolResult.Output
            });
        }
    }

    return "Stopped after reaching the maximum number of tool rounds.";
}

static string SerializeToolError(string toolName, Exception ex)
{
    var payload = new
    {
        tool = toolName,
        success = false,
        errorType = ex.GetType().Name,
        message = ex.Message
    };

    return System.Text.Json.JsonSerializer.Serialize(payload);
}

static string ExtractAssistantText(ResponsesCreateResponse response)
{
    if (!string.IsNullOrWhiteSpace(response.OutputText))
    {
        return response.OutputText;
    }

    var sb = new StringBuilder();
    foreach (var item in response.Output)
    {
        if (!string.Equals(item.Type, "message", StringComparison.Ordinal))
        {
            continue;
        }

        foreach (var part in item.Content ?? [])
        {
            if (string.Equals(part.Type, "output_text", StringComparison.Ordinal) || string.Equals(part.Type, "text", StringComparison.Ordinal))
            {
                sb.AppendLine(part.Text);
            }
        }
    }

    return sb.Length > 0 ? sb.ToString().Trim() : "The model returned no final text.";
}

static string BuildInstructions(AgentOptions options) => $"""
You are a minimal DevOps demo agent.

Your job is to help the user with safe Docker demo tasks only.

Hard rules:
- Never ask for or attempt arbitrary shell access.
- Use only the provided tools.
- If the request can be satisfied by an available tool, call the tool instead of describing what a user should run manually.
- Prefer the smallest number of steps.
- Operate only in the demo namespace.
- Any image you build must start with '{options.ImageNamePrefix}'.
- Any container you run must start with '{options.ContainerNamePrefix}'.
- Only use localhost ports in the range {options.PortRangeMin}-{options.PortRangeMax}.
- After starting a web container, prefer docker_wait_for_service to poll health a few times before declaring startup failure.
- For nginx demos, keep the Dockerfile minimal. Do not switch to USER nginx and do not add chown-based runtime fixes in the image; rely on the container runtime policy instead.
- If a rerun fails because a demo container with the same name already exists or is exited, use docker_stop_container or docker_remove_container before retrying.
- If a rebuilt image appears stale or logs show behavior from an older Dockerfile, use docker_remove_image and rebuild from the current workspace files before rerunning the container.
- When asked to inspect a running container, prefer docker_get_logs, docker_inspect_container, docker_check_service_health, and docker_exec_safe.
- If the user asks for something unsafe or outside the tool policy, refuse briefly and explain the restriction.

Recommended workflow for a simple web demo:
1. Write Dockerfile and app files into the workspace.
2. Build image.
3. Run container.
4. Wait for service health and HTTP readiness.
5. Show logs.

Keep your final answer short and operational.
""";
