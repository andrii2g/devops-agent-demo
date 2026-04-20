namespace DevOpsAgent.Demo.Config;

public sealed class AgentOptions
{
    public string OpenAiModel { get; set; } = "gpt-5.1";
    public string? OpenAiApiKey { get; set; }
    public string WorkspacePath { get; set; } = "./workspace";
    public string ContainerNamePrefix { get; set; } = "devops-demo-";
    public string ImageNamePrefix { get; set; } = "devops-demo-";
    public int PortRangeMin { get; set; } = 8000;
    public int PortRangeMax { get; set; } = 8999;
    public List<string> AllowedBaseImages { get; set; } = [];
    public List<string> AllowedExecCommands { get; set; } = [];
    public int MaxToolRounds { get; set; } = 12;
    public int HttpCheckTimeoutSeconds { get; set; } = 10;
    public int HttpCheckRetryCount { get; set; } = 5;
    public int HttpCheckRetryDelayMilliseconds { get; set; } = 1000;
}
