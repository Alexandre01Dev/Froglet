using System.Diagnostics;
using Froglet.Packages;
using Froglet.Packages.Projects;

namespace Froglet.Cli;

/// <summary>Starts an IDE that <see cref="FrogIdeDetectorService"/> found. It lives in frog, not in Froglet.Packages: that assembly starts no process.</summary>
internal static class FrogIdeLauncher
{
    /// <summary>Launches <paramref name="ide"/> on <paramref name="projectDirectory"/> without waiting for it to exit.</summary>
    public static void Launch(FrogDetectedIde ide, string projectDirectory)
    {
        if (!ide.Available || string.IsNullOrWhiteSpace(ide.Executable))
            throw new FrogPackageException($"IDE '{ide.Name}' ({ide.Id}) is not available on this machine.");

        string fullDirectory = Path.GetFullPath(projectDirectory);
        if (!Directory.Exists(fullDirectory))
            throw new FrogPackageException($"Project directory '{fullDirectory}' does not exist.");

        ProcessStartInfo start;
        if (ide.Id == "tadpole")
        {
            start = new ProcessStartInfo(ide.Executable) { UseShellExecute = false, WorkingDirectory = fullDirectory };
            start.ArgumentList.Add("view");
            start.ArgumentList.Add("--gui");
            start.ArgumentList.Add("--project");
            start.ArgumentList.Add(fullDirectory);
        }
        else if (OperatingSystem.IsMacOS() && ide.Executable.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
        {
            start = new ProcessStartInfo("open") { UseShellExecute = false, WorkingDirectory = fullDirectory };
            start.ArgumentList.Add("-a");
            start.ArgumentList.Add(ide.Executable);
            start.ArgumentList.Add(fullDirectory);
        }
        else if (OperatingSystem.IsWindows() &&
                 (ide.Executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                  ide.Executable.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)))
        {
            if (DirectProgram(ide.Executable) is { } program)
            {
                // The editor's own program, as its Start menu entry runs it: no command interpreter reads the folder.
                start = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = fullDirectory };
                start.ArgumentList.Add(fullDirectory);
            }
            else
            {
                // cmd /c reads & | < > ^ % ! and parentheses even in a folder name without a space.
                if (FrogIdeSafety.HasCmdMetacharacter(fullDirectory) || FrogIdeSafety.HasCmdMetacharacter(ide.Executable, allowParentheses: true))
                {
                    throw new FrogPackageException($"{ide.Name} is started through cmd.exe, which would read part of '{fullDirectory}' as commands.",
                        "Open the folder from the editor, or move the project to a folder whose name has none of & | < > ^ % ! ( ) \".");
                }
                string comspec = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
                start = new ProcessStartInfo(comspec)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = fullDirectory
                };
                start.ArgumentList.Add("/c");
                start.ArgumentList.Add(ide.Executable);
                start.ArgumentList.Add(fullDirectory);
            }
        }
        else
        {
            start = new ProcessStartInfo(ide.Executable) { UseShellExecute = false, WorkingDirectory = fullDirectory };
            start.ArgumentList.Add(fullDirectory);
        }

        try
        {
            Process.Start(start);
        }
        catch (Exception exception)
        {
            throw new FrogPackageException($"Could not open {ide.Name}: {exception.Message}");
        }
    }

    /// <summary>
    /// The program a VS Code family launcher (<c>…\bin\code.cmd</c>) belongs to, which opens a folder given on its command
    /// line: <c>…\Code.exe</c>, one folder up. Null for any other <c>.cmd</c>.
    /// </summary>
    private static string? DirectProgram(string launcher)
    {
        string? bin = Path.GetDirectoryName(launcher);
        if (bin is null || !string.Equals(Path.GetFileName(bin), "bin", StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(bin) is not { } install)
            return null;
        string? program = Path.GetFileNameWithoutExtension(launcher).ToLowerInvariant() switch
        {
            "code" => "Code.exe",
            "cursor" => "Cursor.exe",
            "windsurf" => "Windsurf.exe",
            "codium" => "VSCodium.exe",
            _ => null
        };
        string? full = program is null ? null : Path.Combine(install, program);
        return full is not null && File.Exists(full) ? full : null;
    }
}
