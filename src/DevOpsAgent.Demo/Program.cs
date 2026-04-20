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

builder.Configuration
    .AddJsonFile("appsettings.json", optional: false)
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

static async Task<string> RunAgentAsync(
    string userInput,
    AgentOptions options,
    ResponsesApiClient responsesClient,
    ToolRegistry toolRegistry,
    ILogger logger)
{
    var conversationItems = new List<object>
    {
        new
        {
            role = "user",
            content = userInput
        }
    };

    for (var round = 1; round <= options.MaxToolRounds; round++)
    {
        logger.LogInformation("Starting round {Round}", round);

        var request = new ResponsesCreateRequest
        {
            Model = Environment.GetEnvironmentVariable("OPENAI_MODEL") ?? options.OpenAiModel,
            Instructions = BuildInstructions(options),
            Tools = toolRegistry.GetToolDefinitions(),
            Input = conversationItems,
            Store = false
        };

        var response = await responsesClient.CreateResponseAsync(request);
        var toolCalls = response.Output.Where(x => string.Equals(x.Type, "function_call", StringComparison.Ordinal)).ToList();

        if (toolCalls.Count == 0)
        {
            return ExtractAssistantText(response);
        }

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
                toolResult = new ToolExecutionResult(false, $"Tool execution error: {ex.Message}");
            }

            conversationItems.Add(new
            {
                type = "function_call_output",
                call_id = toolCall.CallId,
                output = toolResult.Output
            });
        }
    }

    return "Stopped after reaching the maximum number of tool rounds.";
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
- Prefer the smallest number of steps.
- Operate only in the demo namespace.
- Any image you build must start with '{options.ImageNamePrefix}'.
- Any container you run must start with '{options.ContainerNamePrefix}'.
- Only use localhost ports in the range {options.PortRangeMin}-{options.PortRangeMax}.
- When verifying a web app, use docker_http_check.
- When asked to inspect a running container, prefer docker_get_logs, docker_inspect_container, and docker_exec_safe.
- If the user asks for something unsafe or outside the tool policy, refuse briefly and explain the restriction.

Recommended workflow for a simple web demo:
1. Write Dockerfile and app files into the workspace.
2. Build image.
3. Run container.
4. HTTP check localhost.
5. Show logs.

Keep your final answer short and operational.
""";
