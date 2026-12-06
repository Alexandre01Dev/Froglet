using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Froglet.Packages;

namespace Froglet.Cli;

/// <summary>
/// The launchers of <c>~/.frog/bin</c> (Docs/PACKAGES.md, "Command-line tools"). They hold no secret and no path but
/// frog's, and pass the arguments on untouched:
/// <list type="bullet">
/// <item>Unix: a two-line <c>sh</c> script, <c>exec "&lt;frog&gt;" tool exec &lt;tool&gt; &lt;command&gt; -- "$@"</c>; <c>"$@"</c> is
/// each argument as one word, whatever it holds.</item>
/// <item>Windows: <c>&lt;name&gt;.exe</c>, a hard link to <c>bin\frog.exe</c>; frog sees it was started under another
/// name (<see cref="FrogMulticall"/>) and runs the command. No <c>.cmd</c> (cmd.exe re-parses a batch file's
/// arguments: CVE-2024-24576) and no <c>.ps1</c> (execution policy, and a second quoting).</item>
/// </list>
/// </summary>
internal sealed class FrogLaunchers : IFrogLauncherWriter
{
    /// <summary>The first line under the shebang of every Unix launcher: how frog recognises its own files.</summary>
    internal const string UnixMarker = "# frog tool launcher: runs a command of an installed tool. Written by frog; do not edit.";

    private readonly bool _windows;
    private readonly string? _frog;

    /// <param name="windows">Whether to write Windows launchers (tests write the other kind).</param>
    /// <param name="frog">How a Unix launcher starts frog; null works it out from this process.</param>
    internal FrogLaunchers(bool? windows = null, string? frog = null)
    {
        _windows = windows ?? OperatingSystem.IsWindows();
        _frog = frog;
    }

    /// <summary>The file of launcher <paramref name="name"/>.</summary>
    internal string FileOf(FrogToolPaths paths, string name) => Path.Combine(paths.Bin, _windows ? name + ".exe" : name);

    /// <summary>
    /// Refuses before anything is installed when launchers cannot be written: on Windows they are links to the
    /// installed <c>bin\frog.exe</c>.
    /// </summary>
    internal void Check(FrogToolPaths paths)
    {
        if (_windows && !File.Exists(Path.Combine(paths.Bin, "frog.exe")))
        {
            throw new FrogPackageException(
                $"The tools' commands are links to the installed frog, and {FrogPaths.Display(Path.Combine(paths.Bin, "frog.exe"))} is not there.",
                "Install frog first (installer/frog/install.ps1), then run frog tool install from it.");
        }
    }

    public void Write(FrogToolPaths paths, string name, string tool, string command)
    {
        Directory.CreateDirectory(paths.Bin);
        string file = FileOf(paths, name);
        if (_windows)
            WriteLink(paths, file);
        else
            WriteScript(paths, file, tool, command);
    }

    public void Remove(FrogToolPaths paths, string name)
    {
        string file = FileOf(paths, name);
        if (!File.Exists(file))
            return;
        if (!_windows && !IsOwnScript(file))
            return; // Not a launcher of frog's: left alone.
        try
        {
            File.Delete(file);
        }
        catch (UnauthorizedAccessException) when (_windows)
        {
            // A running program cannot be deleted on Windows, but it can be renamed; frog removes the rest later.
            File.Move(file, file + ".old-" + Guid.NewGuid().ToString("N")[..8]);
        }
        catch (IOException) when (_windows)
        {
            File.Move(file, file + ".old-" + Guid.NewGuid().ToString("N")[..8]);
        }
    }

    /// <summary>Removes the launchers <see cref="Remove"/> renamed aside while they ran.</summary>
    internal static void CleanRenamed(FrogToolPaths paths)
    {
        if (!Directory.Exists(paths.Bin))
            return;
        foreach (string file in Directory.EnumerateFiles(paths.Bin, "*.exe.old-*"))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Still running: next time.
            }
        }
    }

    // ───────────────────────────── Unix ─────────────────────────────

    /// <summary>The text of a Unix launcher.</summary>
    internal static string ScriptText(string frog, string tool, string command) =>
        "#!/bin/sh\n" +
        UnixMarker + "\n" +
        $"exec {frog} tool exec {tool} {command} -- \"$@\"\n";

    /// <summary>
    /// How a launcher starts frog, as shell words: beside it in bin when this frog is the installed one, else its
    /// absolute path (or <c>dotnet frog.dll</c> for a build).
    /// </summary>
    internal static string UnixFrog(FrogToolPaths paths)
    {
        string? self = Environment.ProcessPath;
        if (self is not null && Path.GetFileName(self) == "frog")
        {
            return string.Equals(Path.GetDirectoryName(Path.GetFullPath(self)), Path.GetFullPath(paths.Bin), StringComparison.Ordinal)
                ? "\"$(dirname -- \"$0\")/frog\""
                : ShellQuote(Path.GetFullPath(self));
        }
        string installed = Path.Combine(paths.Bin, "frog");
        if (File.Exists(installed))
            return "\"$(dirname -- \"$0\")/frog\"";
        // A build run with `dotnet frog.dll`: the launcher runs the same build.
        string assembly = typeof(FrogLaunchers).Assembly.Location;
        if (self is not null && assembly.Length > 0)
            return ShellQuote(self) + " " + ShellQuote(assembly);
        throw new FrogPackageException("frog cannot tell where it is installed, so it cannot write the tools' commands.");
    }

    /// <summary>
    /// The executable a program should start to run a frog command (<c>std.cli.frogPath()</c>), or null: this process
    /// when it is frog; <c>frog(.exe)</c> beside a launcher (a launcher itself would run its tool again); the apphost
    /// beside <c>frog.dll</c> when frog runs as <c>dotnet frog.dll</c>.
    /// </summary>
    internal static string? FrogExecutable()
    {
        string executable = OperatingSystem.IsWindows() ? "frog.exe" : "frog";
        string? self = Environment.ProcessPath;
        if (self is not null)
        {
            string name = Path.GetFileNameWithoutExtension(self);
            if (name.Equals("frog", StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(self);
            if (!name.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            {
                string beside = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(self))!, executable);
                return File.Exists(beside) ? beside : null;
            }
        }
        string apphost = Path.Combine(AppContext.BaseDirectory, executable);
        return File.Exists(apphost) ? apphost : null;
    }

    /// <summary>One shell word holding <paramref name="text"/> exactly: single quotes, a quote written <c>'\''</c>.</summary>
    internal static string ShellQuote(string text) => "'" + text.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private void WriteScript(FrogToolPaths paths, string file, string tool, string command)
    {
        if (File.Exists(file) && !IsOwnScript(file))
            throw new FrogPackageException($"{FrogPaths.Display(file)} is not a launcher of frog's; it was left alone.");
        string temporary = file + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        File.WriteAllText(temporary, ScriptText(_frog ?? UnixFrog(paths), tool, command), new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        File.Move(temporary, file, overwrite: true);
    }

    private static bool IsOwnScript(string file)
    {
        try
        {
            using StreamReader reader = new(file);
            return reader.ReadLine() == "#!/bin/sh" && reader.ReadLine() == UnixMarker;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // ───────────────────────────── Windows ─────────────────────────────

    private static void WriteLink(FrogToolPaths paths, string file)
    {
        string frog = Path.Combine(paths.Bin, "frog.exe");
        if (!File.Exists(frog))
            throw new FrogPackageException($"{FrogPaths.Display(frog)} is not there: the tools' commands are links to it.");
        string temporary = file + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        if (!OperatingSystem.IsWindows() || !CreateHardLink(temporary, frog, IntPtr.Zero))
        {
            // Another volume or a file system without links: a copy, which frog relink replaces after an update.
            File.Copy(frog, temporary);
        }
        try
        {
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The old launcher is running: set it aside, then take its place.
            File.Move(file, file + ".old-" + Guid.NewGuid().ToString("N")[..8]);
            File.Move(temporary, file);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);
}

/// <summary>
/// frog started under a tool command's name: <c>~/.frog/bin/fmt.exe</c>, a link to <c>frog.exe</c>. Every argument is
/// the tool's; frog's own options are not read.
/// </summary>
internal static class FrogMulticall
{
    /// <summary>
    /// The command line frog runs for <paramref name="args"/> when this process is a launcher, or null when it is
    /// frog itself. A launcher left over from an older frog (frog was replaced since) forwards to the new one.
    /// </summary>
    internal static async Task<int?> TryRunAsync(string[] args, string? processPath)
    {
        if (processPath is null)
            return null;
        string name = Path.GetFileNameWithoutExtension(processPath);
        if (name.Equals("frog", StringComparison.OrdinalIgnoreCase) || name.Equals("FrogletCli", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            return null;
        string bin = Path.GetDirectoryName(Path.GetFullPath(processPath))!;
        if (!Path.GetFileName(bin).Equals("bin", StringComparison.OrdinalIgnoreCase))
            return null;
        FrogToolPaths paths = new(Path.GetDirectoryName(bin)!);
        if (!File.Exists(paths.CommandsIndex))
            return null;

        string lower = name.ToLowerInvariant();
        FrogToolIndex index = FrogToolIndex.Load(paths);
        if (!index.Entries.TryGetValue(lower, out (string Tool, string Command) entry))
        {
            Console.Error.WriteLine($"{name}: no installed tool has this command any more. See frog tool list; frog tool relink rewrites the commands.");
            return Cli.FailureExitCode;
        }
        string[] forwarded = ["tool", "exec", entry.Tool, entry.Command, "--", .. args];

        string frog = Path.Combine(bin, "frog.exe");
        if (File.Exists(frog) && IsStale(processPath, frog))
        {
            ProcessStartInfo start = new(frog) { UseShellExecute = false };
            foreach (string argument in forwarded)
                start.ArgumentList.Add(argument);
            try
            {
                using Process process = Process.Start(start)!;
                await process.WaitForExitAsync();
                return process.ExitCode;
            }
            catch (Win32Exception)
            {
                // frog.exe cannot start: this older copy runs the command itself.
            }
        }
        return await FrogCommandLine.RunAsync(forwarded, multicall: false);
    }

    /// <summary>Whether the launcher is not the same file as frog.exe any more (frog was updated since it was linked).</summary>
    private static bool IsStale(string launcher, string frog)
    {
        FileInfo self = new(launcher);
        FileInfo current = new(frog);
        return self.Length != current.Length || self.LastWriteTimeUtc != current.LastWriteTimeUtc;
    }
}
