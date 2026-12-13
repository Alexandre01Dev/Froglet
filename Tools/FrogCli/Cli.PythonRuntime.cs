using System.Diagnostics;
using System.Text.RegularExpressions;
using Froglet.Hosting;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    private static readonly Lock PythonRuntimeLock = new();
    private static PythonRuntime? s_pythonRuntime;
    private static bool s_pythonRuntimeSearched;

    /// <summary>
    /// The CPython an <c>interop python</c> project embeds (Docs/froglet/python.md, "Python from Froglet"): the
    /// interpreter <c>FROGLET_PYTHON</c> names, else <c>py -3</c> on Windows and <c>python3</c> elsewhere, asked where its
    /// library and its module folders are. Its library is what <c>extern "python3"</c> loads and links against, and its
    /// <c>sys.path</c>, given to the embedded interpreter through <c>FROGLET_PYTHON_PATH</c>, makes the packages
    /// installed for it (a virtual environment's included) importable.
    /// </summary>
    private sealed record PythonRuntime(string Prefix, string? Library, IReadOnlyList<string> Paths);

    /// <summary>Adds the project's embedded Python, when its project.pad has an <c>interop python</c> line.</summary>
    private static void AddPythonRuntime(FletNativeLibraryOptions options, string? projectRoot)
    {
        if (!UsesPythonInterop(projectRoot) || FindPythonRuntime() is not { } python)
            return;

        if (python.Library is not null)
        {
            try
            {
                options.Map("python3", python.Library);
            }
            catch (InvalidOperationException)
            {
                // A package already maps python3: its file wins.
            }
        }
        // Windows: python3.dll beside python.exe, python3.lib (the native build links it) in libs.
        options.AddSearchDirectory(python.Prefix);
        string libs = Path.Combine(python.Prefix, "libs");
        if (Directory.Exists(libs))
            options.AddSearchDirectory(libs);
        if (Environment.GetEnvironmentVariable("FROGLET_PYTHON_PATH") is null && python.Paths.Count > 0)
            Environment.SetEnvironmentVariable("FROGLET_PYTHON_PATH", string.Join(Path.PathSeparator, python.Paths));
    }

    private static bool UsesPythonInterop(string? projectRoot)
    {
        if (projectRoot is null)
            return false;
        string manifest = Path.Combine(projectRoot, "project.pad");
        if (!File.Exists(manifest))
            return false;
        try
        {
            return File.ReadLines(manifest).Any(line => InteropPythonLine().IsMatch(line));
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static PythonRuntime? FindPythonRuntime()
    {
        lock (PythonRuntimeLock)
        {
            if (s_pythonRuntimeSearched)
                return s_pythonRuntime;
            s_pythonRuntimeSearched = true;
            s_pythonRuntime = AskPython();
            return s_pythonRuntime;
        }
    }

    private static PythonRuntime? AskPython()
    {
        const string probe =
            "import os, sys, sysconfig\n" +
            "print(sys.base_prefix)\n" +
            "print(os.path.join(sysconfig.get_config_var('LIBDIR') or '', sysconfig.get_config_var('LDLIBRARY') or ''))\n" +
            "print(os.pathsep.join(p for p in sys.path if p))\n";
        string? named = Environment.GetEnvironmentVariable("FROGLET_PYTHON");
        string file = named is { Length: > 0 } ? named : OperatingSystem.IsWindows() ? "py" : "python3";
        string[] prefix = named is { Length: > 0 } || !OperatingSystem.IsWindows() ? [] : ["-3"];
        try
        {
            ProcessStartInfo start = new(file)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            foreach (string argument in prefix)
                start.ArgumentList.Add(argument);
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(probe);
            using Process? process = Process.Start(start);
            if (process is null)
                return null;
            string output = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            if (!process.WaitForExit(30_000) || process.ExitCode != 0)
                return null;
            string[] lines = output.Split('\n', StringSplitOptions.TrimEntries);
            if (lines.Length < 3 || lines[0].Length == 0)
                return null;
            string? library = !OperatingSystem.IsWindows() && File.Exists(lines[1]) ? lines[1] : null;
            string[] paths = lines[2].Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            return new PythonRuntime(lines[0], library, paths);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException
                                              or InvalidOperationException)
        {
            // No interpreter: the bridge still loads python3 from the system search path, and says so when it cannot.
            return null;
        }
    }

    [GeneratedRegex(@"^\s*interop\b(.*\s)?python(\s|$)")]
    private static partial Regex InteropPythonLine();
}
