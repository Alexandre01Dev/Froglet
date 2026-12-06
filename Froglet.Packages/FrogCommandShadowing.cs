namespace Froglet.Packages;

/// <summary>A reason a command name cannot be installed: what it would hide, or be hidden by, and where.</summary>
/// <param name="Name">The command name.</param>
/// <param name="What">What already answers to it: <c>/usr/bin/fmt</c>, <c>a shell builtin (sh, bash)</c>, <c>alice.lint</c>.</param>
public sealed record FrogCommandConflict(string Name, string What);

/// <summary>What the shadowing check looks at: the machine's search path, and the tools already installed.</summary>
public sealed class FrogShadowContext
{
    /// <summary>The search path, as <c>PATH</c> holds it.</summary>
    public string? Path { get; init; } = Environment.GetEnvironmentVariable("PATH");

    /// <summary>The extensions Windows tries (<c>PATHEXT</c>).</summary>
    public string? PathExt { get; init; } = Environment.GetEnvironmentVariable("PATHEXT");

    /// <summary>Whether names are looked up the Windows way (extensions, no case).</summary>
    public bool Windows { get; init; } = OperatingSystem.IsWindows();

    /// <summary>The launchers' own folder, left out of the search: what is there is frog's.</summary>
    public required string Bin { get; init; }

    /// <summary>The installed tools' launchers.</summary>
    public required FrogToolIndex Index { get; init; }

    /// <summary>The tool being installed or updated: its own launchers are no conflict.</summary>
    public string? Tool { get; init; }
}

/// <summary>
/// Refuses a command name that would hide something, or be hidden: a word a shell answers itself, a program on the
/// search path, a command of another installed tool, or a name kept for frog (Docs/PACKAGES.md, "Command-line
/// tools"). Compared without case: Windows and macOS find programs regardless of it.
/// </summary>
public static class FrogCommandShadowing
{
    /// <summary>
    /// Words a shell answers before looking at the path — builtins and keywords of sh, bash, zsh and fish, cmd's internal
    /// commands, PowerShell's keywords and default aliases — and common programs whose name a tool must not take even
    /// where they are not installed (they are on most machines).
    /// </summary>
    public static IReadOnlySet<string> ShellWords { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // POSIX sh, bash, zsh, fish: builtins and reserved words.
        "alias", "bg", "bind", "break", "builtin", "caller", "case", "cd", "command", "compgen", "complete", "compopt",
        "continue", "declare", "dirs", "disown", "do", "done", "echo", "elif", "else", "enable", "esac", "eval", "exec",
        "exit", "export", "false", "fc", "fg", "fi", "for", "function", "getopts", "hash", "help", "history", "if", "in",
        "jobs", "kill", "let", "local", "logout", "mapfile", "popd", "printf", "pushd", "pwd", "read", "readarray",
        "readonly", "return", "select", "set", "shift", "shopt", "source", "suspend", "test", "then", "time", "times",
        "trap", "true", "type", "typeset", "ulimit", "umask", "unalias", "unset", "until", "wait", "while",
        "autoload", "bindkey", "chdir", "emulate", "functions", "noglob", "print", "rehash", "repeat", "setopt",
        "unfunction", "unsetopt", "whence", "where", "which", "zle", "zmodload", "zstyle",
        "abbr", "and", "begin", "block", "contains", "count", "emit", "end", "not", "or", "random", "status", "string",
        "switch", "math", "funced", "funcsave", "fish", "set_color",
        // cmd.exe internal commands.
        "assoc", "call", "chcp", "cls", "color", "copy", "date", "del", "dir", "endlocal", "erase", "ftype", "goto",
        "md", "mkdir", "mklink", "move", "path", "pause", "prompt", "rd", "rem", "ren", "rename", "rmdir", "setlocal",
        "start", "title", "ver", "verify", "vol",
        // PowerShell keywords and default aliases.
        "class", "data", "default", "dynamicparam", "enum", "filter", "foreach", "from", "hidden", "param", "process",
        "static", "throw", "trap", "try", "catch", "finally", "using", "workflow",
        "ac", "cat", "cd", "chdir", "clc", "clear", "clhy", "cli", "clp", "clv", "cnsn", "compare", "cp", "cpi", "cpp",
        "cvpa", "dbp", "del", "diff", "dir", "dnsn", "ebp", "epal", "epcsv", "epsn", "etsn", "exsn", "fc", "fhx", "fl",
        "ft", "fw", "gal", "gbp", "gc", "gcb", "gci", "gcm", "gcs", "gdr", "ghy", "gi", "gin", "gjb", "gl", "gm", "gmo",
        "gp", "gps", "gpv", "group", "gsn", "gsv", "gtz", "gu", "gv", "h", "history", "icm", "iex", "ihy", "ii",
        "ipal", "ipcsv", "ipmo", "irm", "ise", "iwmi", "iwr", "kill", "lp", "ls", "man", "md", "measure", "mi", "mount",
        "move", "mp", "mv", "nal", "ndr", "ni", "nmo", "npssc", "nsn", "nv", "ogv", "oh", "popd", "ps", "pushd", "pwd",
        "r", "rbp", "rcjb", "rcsn", "rd", "rdr", "ren", "ri", "rjb", "rm", "rmdir", "rmo", "rni", "rnp", "rp", "rsn",
        "rv", "rvpa", "rwmi", "sajb", "sal", "saps", "sasv", "sbp", "scb", "select", "set", "shcm", "si", "sl", "sleep",
        "sls", "sort", "sp", "spjb", "spps", "spsv", "start", "stz", "sujb", "sv", "swmi", "tee", "trcm", "type", "wget",
        "where", "wjb", "write", "curl",
        // Programs too common to give away, whether or not this machine has them.
        "sh", "bash", "zsh", "dash", "ksh", "csh", "tcsh", "pwsh", "powershell", "cmd", "sudo", "su", "env", "ssh",
        "git", "make", "node", "npm", "npx", "python", "python3", "pip", "dotnet", "cargo", "rustc", "go", "java",
        "cc", "gcc", "clang", "ld", "ln", "chmod", "chown", "find", "grep", "sed", "awk", "head", "tail", "less", "more",
        "open", "xdg-open", "explorer", "notepad", "code", "vi", "vim", "nano", "emacs", "tar", "zip", "unzip", "gzip",
    };

    /// <summary>Every conflict of <paramref name="name"/>; empty when it is free.</summary>
    public static IReadOnlyList<FrogCommandConflict> Find(string name, FrogShadowContext context)
    {
        List<FrogCommandConflict> conflicts = [];
        if (FletCommandNamesRefusal(name) is { } refusal)
            conflicts.Add(new FrogCommandConflict(name, refusal));
        if (ShellWords.Contains(name))
            conflicts.Add(new FrogCommandConflict(name, "a word shells answer themselves, or a program found on most machines"));
        foreach ((string launcher, (string tool, string command)) in context.Index.Entries)
        {
            if (tool != context.Tool && string.Equals(launcher, name, StringComparison.OrdinalIgnoreCase))
                conflicts.Add(new FrogCommandConflict(name, $"the command '{command}' of {tool}"));
        }
        foreach (string program in OnPath(name, context))
            conflicts.Add(new FrogCommandConflict(name, program));
        return conflicts;
    }

    private static string? FletCommandNamesRefusal(string name) => Froglet.ProjectSystem.FletCommandNames.Refusal(name);

    /// <summary>The programs of the search path that answer to <paramref name="name"/>, frog's own folder left out.</summary>
    public static IEnumerable<string> OnPath(string name, FrogShadowContext context)
    {
        if (string.IsNullOrEmpty(context.Path))
            yield break;
        StringComparison comparison = context.Windows || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string bin = Normalize(context.Bin);
        HashSet<string> seen = new(context.Windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        string[] extensions = context.Windows
            ? (context.PathExt ?? ".COM;.EXE;.BAT;.CMD;.VBS;.JS;.WS;.MSC;.PS1")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        char separator = context.Windows ? ';' : ':';
        foreach (string entry in context.Path.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string folder = entry.Trim('"');
            if (folder.Length == 0 || !System.IO.Path.IsPathFullyQualified(folder))
                continue;
            string normalized = Normalize(folder);
            if (string.Equals(normalized, bin, comparison) || !seen.Add(normalized) || !Directory.Exists(folder))
                continue;
            List<string> candidates = [System.IO.Path.Combine(folder, name)];
            candidates.AddRange(extensions.Select(extension => System.IO.Path.Combine(folder, name + extension.ToLowerInvariant())));
            foreach (string candidate in candidates)
            {
                if (IsProgram(candidate, context.Windows))
                {
                    yield return candidate;
                    break;
                }
            }
        }
    }

    private static bool IsProgram(string path, bool windows)
    {
        try
        {
            if (!File.Exists(path))
                return false;
            if (windows || OperatingSystem.IsWindows())
                return true;
            UnixFileMode mode = File.GetUnixFileMode(path);
            return (mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Normalize(string folder)
    {
        try
        {
            return System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(folder));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return folder;
        }
    }
}
