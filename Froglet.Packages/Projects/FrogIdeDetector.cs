using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Froglet.Packages.Projects;

/// <summary>An IDE or editor detected on the machine (built-in or contributed by an enabled extension).</summary>
public sealed record FrogDetectedIde(
    string Id,
    string Name,
    bool Available,
    string? Executable,
    string CommandHint,
    string Source);

/// <summary>
/// Declarative IDE detection (<see cref="FrogIdeDetector"/>) for <c>frog doctor</c>, <c>frog new --open &lt;ide&gt;</c>,
/// and the project window's "Ouvrir dans…" step. Never executes commands during detection; checks PATH, filesystem
/// paths (with <c>%VAR%</c> and single-level <c>*</c>), and Windows registry keys.
/// </summary>
public static class FrogIdeDetectorService
{
    private static readonly IReadOnlyList<FrogIdeDetector> BuiltInDetectors =
    [
        new("vscode", "VS Code", ["code", "code.cmd"],
            [
                "%LOCALAPPDATA%/Programs/Microsoft VS Code/Code.exe",
                "%ProgramFiles%/Microsoft VS Code/Code.exe",
                "/Applications/Visual Studio Code.app",
                "/usr/bin/code"
            ],
            [
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\{771FD6B0-FA20-440A-A002-3B3BAC16DC50}_is1\DisplayIcon",
                @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{EA457B21-F73E-494C-ACAB-524FDE069978}_is1\DisplayIcon"
            ],
            []),
        new("cursor", "Cursor", ["cursor", "cursor.cmd"],
            [
                "%LOCALAPPDATA%/Programs/cursor/Cursor.exe",
                "/Applications/Cursor.app",
                "/usr/bin/cursor"
            ],
            [], []),
        new("windsurf", "Windsurf", ["windsurf", "windsurf.cmd"],
            [
                "%LOCALAPPDATA%/Programs/Windsurf/Windsurf.exe",
                "/Applications/Windsurf.app"
            ],
            [], []),
        new("zed", "Zed", ["zed", "zeditor"],
            [
                "%LOCALAPPDATA%/Programs/Zed/Zed.exe",
                "/Applications/Zed.app",
                "/usr/bin/zed"
            ],
            [], []),
        new("vscodium", "VSCodium", ["codium", "codium.cmd"],
            [
                "%LOCALAPPDATA%/Programs/VSCodium/VSCodium.exe",
                "/Applications/VSCodium.app"
            ],
            [], [])
    ];

    /// <summary>
    /// Detects all known IDEs (Tadpole IDE first — always included even when absent so the GUI can disable it — then
    /// built-in editors, then extension-contributed detectors).
    /// </summary>
    public static IReadOnlyList<FrogDetectedIde> DetectAll()
    {
        List<FrogDetectedIde> result = [DetectTadpole()];
        HashSet<string> seen = new(StringComparer.Ordinal) { "tadpole" };

        foreach (FrogIdeDetector detector in BuiltInDetectors)
        {
            if (!seen.Add(detector.Id))
                continue;
            if (Detect(detector, "core") is { Available: true } found)
                result.Add(found);
        }

        foreach (FrogExtensionManifest extension in FrogExtensions.EnabledManifests())
        {
            foreach (FrogIdeDetector detector in extension.IdeDetectors)
            {
                if (!seen.Add(detector.Id))
                    continue;
                if (Detect(detector, $"ext:{extension.Id}") is { Available: true } found)
                    result.Add(found);
            }
        }

        return result;
    }

    /// <summary>Finds a detected IDE by id (case-insensitive) or returns null.</summary>
    public static FrogDetectedIde? Find(string id) =>
        DetectAll().FirstOrDefault(ide => string.Equals(ide.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Tadpole IDE (<c>pond view --gui --project &lt;dir&gt;</c>): always listed, disabled when <c>pond</c> is absent.</summary>
    public static FrogDetectedIde DetectTadpole()
    {
        string? pond = FindPond();
        return new FrogDetectedIde(
            "tadpole",
            "Tadpole IDE",
            Available: pond is not null,
            Executable: pond,
            CommandHint: "pond view --gui --project <dir>",
            Source: "core");
    }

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

    private static FrogDetectedIde? Detect(FrogIdeDetector detector, string source)
    {
        if (!MatchesPlatform(detector.Platforms))
            return null;

        string? executable = null;
        foreach (string command in detector.Commands)
        {
            if (ResolveCommand(command) is { } found)
            {
                executable = found;
                break;
            }
        }

        if (executable is null)
        {
            foreach (string pattern in detector.Paths)
            {
                if (ResolveGlobPath(pattern) is { } found)
                {
                    executable = found;
                    break;
                }
            }
        }

        if (executable is null && OperatingSystem.IsWindows())
        {
            foreach (string key in detector.RegistryKeys)
            {
                if (ResolveRegistryPath(key) is { } found)
                {
                    executable = found;
                    break;
                }
            }
        }

        if (executable is null)
            return null;

        return new FrogDetectedIde(detector.Id, detector.Name, Available: true, executable, Path.GetFileName(executable), source);
    }

    private static string? FindPond()
    {
        if (Environment.GetEnvironmentVariable("FROG_POND") is { Length: > 0 } env)
            return File.Exists(env) ? Path.GetFullPath(env) : null;

        string exeName = FrogToolchain.ExecutableName("pond");
        if (Environment.ProcessPath is { } self && Path.GetDirectoryName(self) is { } selfDir)
        {
            string beside = Path.Combine(selfDir, exeName);
            if (File.Exists(beside))
                return beside;
        }
        string installed = Path.Combine(FrogToolchain.Bin, exeName);
        if (File.Exists(installed))
            return installed;
        return ResolveCommand("pond");
    }

    private static bool MatchesPlatform(IReadOnlyList<string> platforms)
    {
        if (platforms.Count == 0)
            return true;
        string current = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        return platforms.Any(platform => string.Equals(platform, current, StringComparison.OrdinalIgnoreCase));
    }

    private static string? ResolveCommand(string name)
    {
        string[] extensions = OperatingSystem.IsWindows() && !Path.HasExtension(name)
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT;.COM")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [""];
        string pathValue = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string directory in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string clean = Environment.ExpandEnvironmentVariables(directory.Trim('"'));
            if (clean.Length == 0)
                continue;
            foreach (string extension in extensions)
            {
                try
                {
                    string candidate = Path.Combine(clean, name + extension);
                    if (File.Exists(candidate))
                        return Path.GetFullPath(candidate);
                }
                catch (ArgumentException)
                {
                }
            }
        }
        return null;
    }

    private static string? ResolveGlobPath(string raw)
    {
        string expanded = Environment.ExpandEnvironmentVariables(raw).Replace('/', Path.DirectorySeparatorChar);
        if (!expanded.Contains('*', StringComparison.Ordinal))
            return File.Exists(expanded) || (OperatingSystem.IsMacOS() && expanded.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Directory.Exists(expanded))
                ? expanded
                : null;

        // Expand single-level '*' wildcards cleanly without backtracking recursion.
        string[] parts = expanded.Split(Path.DirectorySeparatorChar);
        List<string> current = [Path.IsPathRooted(expanded) ? Path.GetPathRoot(expanded) ?? "" : Environment.CurrentDirectory];
        int startIndex = Path.IsPathRooted(expanded) ? 1 : 0;
        for (int index = startIndex; index < parts.Length; index++)
        {
            string part = parts[index];
            if (part.Length == 0)
                continue;
            List<string> next = [];
            bool last = index == parts.Length - 1;
            foreach (string dir in current)
            {
                if (!Directory.Exists(dir))
                    continue;
                if (!part.Contains('*', StringComparison.Ordinal))
                {
                    string candidate = Path.Combine(dir, part);
                    if (last ? (File.Exists(candidate) || Directory.Exists(candidate)) : Directory.Exists(candidate))
                        next.Add(candidate);
                    continue;
                }
                try
                {
                    IEnumerable<string> matches = last
                        ? Directory.EnumerateFileSystemEntries(dir, part)
                        : Directory.EnumerateDirectories(dir, part);
                    next.AddRange(matches.Order(StringComparer.Ordinal));
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
            current = next;
            if (current.Count == 0)
                return null;
        }
        return current.FirstOrDefault(path => File.Exists(path) || (OperatingSystem.IsMacOS() && Directory.Exists(path)));
    }

    [SupportedOSPlatform("windows")]
    private static string? ResolveRegistryPath(string raw)
    {
        int slash = raw.IndexOf('\\');
        if (slash <= 0)
            return null;
        string hiveName = raw[..slash].ToUpperInvariant();
        RegistryKey? hive = hiveName switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
            "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            _ => null
        };
        if (hive is null)
            return null;

        string rest = raw[(slash + 1)..];
        int lastSlash = rest.LastIndexOf('\\');
        if (lastSlash <= 0)
            return null;
        string subKeyPath = rest[..lastSlash];
        string valueName = rest[(lastSlash + 1)..];

        try
        {
            using RegistryKey? key = hive.OpenSubKey(subKeyPath);
            if (key is null)
                return null;
            string? value = key.GetValue(valueName == "(Default)" ? "" : valueName)?.ToString();
            if (string.IsNullOrWhiteSpace(value))
                return null;
            string trimmed = value.Trim();
            if (trimmed.StartsWith('"'))
            {
                int endQuote = trimmed.IndexOf('"', 1);
                if (endQuote > 1)
                    trimmed = trimmed[1..endQuote];
            }
            else
            {
                int comma = trimmed.IndexOf(',');
                if (comma > 0)
                    trimmed = trimmed[..comma];
            }
            return File.Exists(trimmed) ? Path.GetFullPath(trimmed) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
