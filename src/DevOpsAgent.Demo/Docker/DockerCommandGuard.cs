using System.Text.RegularExpressions;
using DevOpsAgent.Demo.Config;

namespace DevOpsAgent.Demo.Docker;

public sealed class DockerCommandGuard
{
    private static readonly Regex SafeNameRegex = new("^[a-z0-9][a-z0-9_.-]{1,60}$", RegexOptions.Compiled);
    private readonly AgentOptions _options;

    public DockerCommandGuard(AgentOptions options)
    {
        _options = options;
    }

    public string GetFullWorkspacePath()
    {
        return Path.GetFullPath(_options.WorkspacePath);
    }

    public string ValidateWorkspaceRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new InvalidOperationException("Path must not be empty.");
        }

        var combined = Path.GetFullPath(Path.Combine(GetFullWorkspacePath(), relativePath));
        var workspace = Path.TrimEndingDirectorySeparator(GetFullWorkspacePath());
        var workspaceWithSeparator = workspace + Path.DirectorySeparatorChar;
        var isWorkspaceRoot = string.Equals(combined, workspace, StringComparison.OrdinalIgnoreCase);
        var isWorkspaceChild = combined.StartsWith(workspaceWithSeparator, StringComparison.OrdinalIgnoreCase);

        if (!isWorkspaceRoot && !isWorkspaceChild)
        {
            throw new InvalidOperationException("Path escapes the workspace.");
        }

        return combined;
    }

    public string ValidateImageName(string imageName)
    {
        if (string.IsNullOrWhiteSpace(imageName) || !SafeNameRegex.IsMatch(imageName))
        {
            throw new InvalidOperationException("Image name contains unsupported characters.");
        }

        if (!imageName.StartsWith(_options.ImageNamePrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Image name must start with '{_options.ImageNamePrefix}'.");
        }

        return imageName;
    }

    public string ValidateContainerName(string containerName)
    {
        if (string.IsNullOrWhiteSpace(containerName) || !SafeNameRegex.IsMatch(containerName))
        {
            throw new InvalidOperationException("Container name contains unsupported characters.");
        }

        if (!containerName.StartsWith(_options.ContainerNamePrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Container name must start with '{_options.ContainerNamePrefix}'.");
        }

        return containerName;
    }

    public void ValidatePort(int port)
    {
        if (port < _options.PortRangeMin || port > _options.PortRangeMax)
        {
            throw new InvalidOperationException($"Port must be within {_options.PortRangeMin}-{_options.PortRangeMax}.");
        }
    }

    public void ValidateContainerPort(int port)
    {
        if (port < 1 || port > 65535)
        {
            throw new InvalidOperationException("Container port is out of range.");
        }
    }

    public void ValidateAllowedBaseOrDemoImage(string imageName)
    {
        if (imageName.StartsWith(_options.ImageNamePrefix, StringComparison.Ordinal))
        {
            ValidateImageName(imageName);
            return;
        }

        if (!_options.AllowedBaseImages.Contains(imageName, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Image is not in the allowlist and is not a demo-built image.");
        }
    }

    public string ValidateDemoImageName(string imageName)
    {
        return ValidateImageName(imageName);
    }

    public void ValidateExecCommand(string command, IReadOnlyCollection<string>? arguments)
    {
        if (!_options.AllowedExecCommands.Contains(command, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"Command '{command}' is not allowed.");
        }

        foreach (var arg in arguments ?? Array.Empty<string>())
        {
            if (arg.Contains('|') || arg.Contains('&') || arg.Contains(';') || arg.Contains('>') || arg.Contains('<'))
            {
                throw new InvalidOperationException("Shell operators are not allowed in exec arguments.");
            }
        }
    }
}
