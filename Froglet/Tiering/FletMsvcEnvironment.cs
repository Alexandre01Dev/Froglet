using System.Diagnostics;
using System.Text;

namespace Froglet.Tiering;

/// <summary>
/// The Visual C++ environment that a C compiler targeting MSVC needs on Windows: its headers and the Windows SDK's
/// (<c>INCLUDE</c>), its libraries (<c>LIB</c>, <c>LIBPATH</c>) and its tools. A Developer Command Prompt sets them;
/// a plain terminal does not, and clang then stops at <c>'math.h' file not found</c>. Before frog starts a compiler,
/// <see cref="Ensure"/> finds Visual Studio's (or the Build Tools') <c>vcvars64.bat</c> through <c>vswhere</c>, runs it
/// once, and gives its variables to frog's own process, so every compiler it starts inherits them. The result is cached
/// beside frog's other files, keyed by the batch file's path and date, so later runs pay nothing.
/// </summary>
public static class FletMsvcEnvironment
{
    private static readonly object Gate = new();
    private static bool _done;
    private static string? _problem;

    /// <summary>Why the environment could not be set (no Visual C++ found…), or null when it is set or not needed.</summary>
    public static string? Problem
    {
        get
        {
            lock (Gate)
                return _problem;
        }
    }

    /// <summary>
    /// Sets the Visual C++ variables in this process when on Windows and <c>INCLUDE</c> is empty; nothing otherwise
    /// (another platform, a Developer Command Prompt, <c>FROGLET_NO_VCVARS=1</c>). Safe to call often: it works once.
    /// </summary>
    public static void Ensure()
    {
        lock (Gate)
        {
            if (_done)
                return;
            _done = true;
            if (!OperatingSystem.IsWindows() ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("INCLUDE")) ||
                Environment.GetEnvironmentVariable("FROGLET_NO_VCVARS") == "1")
            {
                return;
            }
            try
            {
                string? batch = FindVcVars(out string? why);
                if (batch is null)
                {
                    _problem = why;
                    return;
                }
                Dictionary<string, string>? variables = ReadCached(batch) ?? Run(batch);
                if (variables is null)
                {
                    _problem = $"'{batch}' did not give the Visual C++ variables (INCLUDE, LIB).";
                    return;
                }
                Apply(variables);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                _problem = $"Visual C++ could not be prepared: {exception.Message}";
            }
        }
    }

    /// <summary>
    /// A hint for a compiler's error output that says a standard header is missing on Windows: what frog tried and how
    /// to fix it. Null when the error is something else.
    /// </summary>
    public static string? HintFor(string compilerError)
    {
        if (!OperatingSystem.IsWindows() ||
            !(compilerError.Contains(".h' file not found", StringComparison.Ordinal) ||
              compilerError.Contains(".h: No such file", StringComparison.Ordinal)))
        {
            return null;
        }
        string? problem = Problem;
        return problem is null
            ? "The C compiler does not find the Windows SDK's headers. Install the 'Desktop development with C++' " +
              "workload of Visual Studio (or the Build Tools) with a Windows SDK, or run frog from a Developer " +
              "Command Prompt."
            : problem + " Install the 'Desktop development with C++' workload of Visual Studio (or the Build Tools), " +
              "or run frog from a Developer Command Prompt.";
    }

    private static string? FindVcVars(out string? why)
    {
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string vswhere = Path.Combine(programFilesX86, "Microsoft Visual Studio", "Installer", "vswhere.exe");
        List<string> installations = [];
        if (File.Exists(vswhere))
        {
            string output = RunAndRead(vswhere,
                ["-latest", "-products", "*", "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64",
                 "-property", "installationPath"]);
            installations.AddRange(output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            if (installations.Count == 0)
            {
                output = RunAndRead(vswhere, ["-all", "-products", "*", "-property", "installationPath"]);
                installations.AddRange(output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
        }
        foreach (string installation in installations)
        {
            string batch = Path.Combine(installation, "VC", "Auxiliary", "Build", "vcvars64.bat");
            if (File.Exists(batch))
            {
                why = null;
                return batch;
            }
        }
        why = File.Exists(vswhere)
            ? "No Visual Studio installation with the C++ tools was found (vswhere lists none with vcvars64.bat)."
            : "Visual Studio's installer (vswhere.exe) was not found, so frog cannot find Visual C++ by itself.";
        return null;
    }

    private static string CachePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Froglet", "msvc-environment.txt");

    /// <summary>The variables saved for this batch file at its current date, or null.</summary>
    private static Dictionary<string, string>? ReadCached(string batch)
    {
        string path = CachePath();
        if (!File.Exists(path))
            return null;
        string[] lines = File.ReadAllLines(path);
        if (lines.Length < 2 || lines[0] != Key(batch))
            return null;
        Dictionary<string, string> variables = Parse(lines.Skip(1));
        return variables.ContainsKey("INCLUDE") ? variables : null;
    }

    private static string Key(string batch) => batch + "|" + File.GetLastWriteTimeUtc(batch).Ticks;

    /// <summary>Runs the batch file in cmd and reads the environment it leaves; saves it for next time.</summary>
    private static Dictionary<string, string>? Run(string batch)
    {
        string comspec = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
        string output = RunAndRead(comspec, ["/d", "/s", "/c", $"\"call \"{batch}\" >nul 2>&1 && set\""], rawArguments: true);
        Dictionary<string, string> variables = Parse(output.Split('\n'));
        if (!variables.ContainsKey("INCLUDE") || !variables.ContainsKey("LIB"))
            return null;
        Dictionary<string, string> kept = new(StringComparer.OrdinalIgnoreCase);
        foreach (string name in (string[])["INCLUDE", "LIB", "LIBPATH", "PATH", "VCToolsInstallDir", "WindowsSdkDir",
                     "UCRTVersion", "WindowsSDKVersion", "VSINSTALLDIR", "VCINSTALLDIR"])
        {
            if (variables.TryGetValue(name, out string? value))
                kept[name] = value;
        }
        try
        {
            string path = CachePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            StringBuilder text = new();
            text.Append(Key(batch)).Append('\n');
            foreach ((string name, string value) in kept)
                text.Append(name).Append('=').Append(value).Append('\n');
            File.WriteAllText(path, text.ToString());
        }
        catch (IOException)
        {
            // Not cached: the next run asks vcvars again.
        }
        return kept;
    }

    private static Dictionary<string, string> Parse(IEnumerable<string> lines)
    {
        Dictionary<string, string> variables = new(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in lines)
        {
            string line = raw.TrimEnd('\r');
            int equals = line.IndexOf('=');
            if (equals > 0)
                variables[line[..equals]] = line[(equals + 1)..];
        }
        return variables;
    }

    /// <summary>INCLUDE, LIB and LIBPATH as vcvars gives them; PATH gains its new folders in front.</summary>
    private static void Apply(Dictionary<string, string> variables)
    {
        foreach ((string name, string value) in variables)
        {
            if (name.Equals("PATH", StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name)))
                Environment.SetEnvironmentVariable(name, value);
        }
        if (variables.TryGetValue("PATH", out string? newPath))
        {
            string current = Environment.GetEnvironmentVariable("PATH") ?? "";
            HashSet<string> known = new(current.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries),
                StringComparer.OrdinalIgnoreCase);
            // Visual C++'s folders go first, as vcvars puts them: rustc and cc, seeing VCINSTALLDIR, take the first
            // link.exe on PATH, and Git for Windows' /usr/bin holds a coreutils link.exe that would answer instead.
            StringBuilder path = new();
            foreach (string folder in newPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (known.Add(folder))
                    path.Append(folder).Append(Path.PathSeparator);
            }
            Environment.SetEnvironmentVariable("PATH", path.Append(current).ToString());
        }
    }

    private static string RunAndRead(string file, IReadOnlyList<string> arguments, bool rawArguments = false)
    {
        ProcessStartInfo info = new(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (rawArguments)
            info.Arguments = string.Join(' ', arguments);
        else
        {
            foreach (string argument in arguments)
                info.ArgumentList.Add(argument);
        }
        using Process process = Process.Start(info) ?? throw new InvalidOperationException($"Cannot start {file}.");
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        if (!process.WaitForExit(120_000))
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException($"{Path.GetFileName(file)} did not finish within 2 minutes.");
        }
        _ = error.Result;
        return output;
    }
}
