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
}
