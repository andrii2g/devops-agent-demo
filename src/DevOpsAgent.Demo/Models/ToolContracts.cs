namespace DevOpsAgent.Demo.Models;

public sealed record ToolExecutionResult(bool Success, string Output);

public sealed record WriteWorkspaceFileArgs(string RelativePath, string Content);
public sealed record BuildImageArgs(string ContextRelativePath, string DockerfileRelativePath, string ImageName);
public sealed record RunContainerArgs(string ImageName, string ContainerName, int HostPort, int ContainerPort, Dictionary<string, string>? Environment);
public sealed record HttpCheckArgs(string Url);
public sealed record ServiceHealthArgs(string ContainerName, string? Url);
public sealed record WaitForServiceArgs(string ContainerName, string? Url, int? MaxAttempts, int? DelayMilliseconds);
public sealed record StopContainerArgs(string ContainerName);
public sealed record RemoveContainerArgs(string ContainerName);
public sealed record RemoveImageArgs(string ImageName);
public sealed record LogsArgs(string ContainerName, int Tail = 200);
public sealed record InspectArgs(string ContainerName);
public sealed record ExecArgs(string ContainerName, string Command, List<string>? Arguments);
