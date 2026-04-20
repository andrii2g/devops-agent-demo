using DevOpsAgent.Demo.Config;
using DevOpsAgent.Demo.Docker;

namespace DevOpsAgent.Demo.Tests;

public sealed class DockerCommandGuardTests
{
    [Fact]
    public void ValidateWorkspaceRelativePath_AllowsChildPathInsideWorkspace()
    {
        var workspaceRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "workspace");
        var guard = CreateGuard(workspaceRoot);

        var result = guard.ValidateWorkspaceRelativePath(Path.Combine("hello-nginx", "Dockerfile"));

        Assert.StartsWith(Path.Combine(workspaceRoot, "hello-nginx"), result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateWorkspaceRelativePath_RejectsSiblingFolderWithSharedPrefix()
    {
        var parentRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var workspaceRoot = Path.Combine(parentRoot, "workspace");
        var guard = CreateGuard(workspaceRoot);

        var escapedPath = Path.Combine("..", "workspace-evil", "Dockerfile");

        var ex = Assert.Throws<InvalidOperationException>(() => guard.ValidateWorkspaceRelativePath(escapedPath));

        Assert.Contains("Path escapes the workspace", ex.Message, StringComparison.Ordinal);
    }

    private static DockerCommandGuard CreateGuard(string workspaceRoot)
    {
        return new DockerCommandGuard(new AgentOptions
        {
            WorkspacePath = workspaceRoot
        });
    }
}
