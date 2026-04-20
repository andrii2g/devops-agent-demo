using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DevOpsAgent.Demo.Docker;

public sealed class DockerCli
{
    private static readonly Regex WindowsDrivePathRegex = new("^[A-Za-z]:\\\\", RegexOptions.Compiled);

    public async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(params string[] args)
    {
        try
        {
            return await RunProcessAsync("docker", args);
        }
        catch (Win32Exception ex) when (ShouldFallbackToWsl(ex))
        {
            return await RunProcessAsync("wsl.exe", ["--exec", "docker", .. ConvertArgsForWsl(args)]);
        }
    }

    private static bool ShouldFallbackToWsl(Win32Exception ex)
    {
        return RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && ex.NativeErrorCode == 2;
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(string fileName, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        process.Start();

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static List<string> ConvertArgsForWsl(IEnumerable<string> args)
    {
        var converted = new List<string>();

        foreach (var arg in args)
        {
            converted.Add(IsWindowsAbsolutePath(arg) ? ConvertWindowsPathToWsl(arg) : arg);
        }

        return converted;
    }

    private static bool IsWindowsAbsolutePath(string value)
    {
        return WindowsDrivePathRegex.IsMatch(value);
    }

    private static string ConvertWindowsPathToWsl(string windowsPath)
    {
        var driveLetter = char.ToLowerInvariant(windowsPath[0]);
        var pathWithoutDrive = windowsPath[2..].Replace('\\', '/');
        return $"/mnt/{driveLetter}{pathWithoutDrive}";
    }
}
