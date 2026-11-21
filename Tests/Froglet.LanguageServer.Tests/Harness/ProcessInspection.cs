using System.Diagnostics;

namespace Froglet.LanguageServer.Tests.Harness;

/// <summary>
/// What a running process has loaded and started, read from outside it by the operating system: the files mapped into
/// its memory (every native library and every managed assembly it loaded) and its child processes. The process being
/// inspected has no say in the answer, which is the point: a test of "the server loads nothing" must not ask the server.
/// </summary>
/// <remarks>
/// macOS reads <c>lsof</c>, Linux reads <c>/proc/&lt;pid&gt;/maps</c>; Windows has no equivalent without extra tools, so the
/// methods return null there and the tests fall back to their canary files. A test that relies on this should first
/// prove the inspection sees a library it loads itself (see <c>HostileProjectTests</c>), so it can never pass blind.
/// </remarks>
internal static class ProcessInspection
{
    public static bool IsSupported => OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();

    /// <summary>Every file mapped into or held open by process <paramref name="pid"/>, as absolute paths.</summary>
    public static IReadOnlyList<string>? MappedFiles(int pid)
    {
        if (OperatingSystem.IsLinux())
        {
            return File.ReadLines($"/proc/{pid}/maps")
                .Select(line => line.Split(' ', 6, StringSplitOptions.RemoveEmptyEntries))
                .Where(fields => fields.Length == 6 && fields[5].StartsWith('/'))
                .Select(fields => fields[5].Trim())
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        if (OperatingSystem.IsMacOS())
        {
            // -F n: one "n<path>" line per open or mapped file ("txt" entries are the mapped libraries and assemblies).
            string output = Run("/usr/sbin/lsof", "-w", "-n", "-P", "-p", pid.ToString(), "-F", "n");
            return output.Split('\n')
                .Where(line => line.StartsWith("n/", StringComparison.Ordinal))
                .Select(line => line[1..])
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        return null;
    }

    /// <summary>The processes whose parent is <paramref name="pid"/>, as "pid command" lines.</summary>
    public static IReadOnlyList<string>? Children(int pid)
    {
        if (!IsSupported)
            return null;

        string output = Run("/bin/ps", "-A", "-o", "ppid=", "-o", "pid=", "-o", "comm=");
        List<string> children = [];
        foreach (string line in output.Split('\n'))
        {
            string[] fields = line.Trim().Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 2 && fields[0] == pid.ToString())
                children.Add(string.Join(' ', fields.Skip(1)));
        }
        return children;
    }

    /// <summary>The mapped files of <paramref name="pid"/> that lie inside <paramref name="folder"/>.</summary>
    public static IReadOnlyList<string>? MappedFilesInside(int pid, string folder)
    {
        IReadOnlyList<string>? files = MappedFiles(pid);
        if (files is null)
            return null;
        string[] roots = [Path.GetFullPath(folder), ResolveLinks(Path.GetFullPath(folder))];
        return files
            .Where(file => roots.Any(root => file.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal)))
            .ToArray();
    }

    /// <summary>
    /// <paramref name="path"/> with its symbolic links resolved: macOS temporary folders live under <c>/var</c>, which is a
    /// link to <c>/private/var</c>, and <c>lsof</c> prints the resolved form.
    /// </summary>
    public static string ResolveLinks(string path)
    {
        string full = Path.GetFullPath(path);
        string? parent = Path.GetDirectoryName(full);
        string resolvedParent = parent is null || parent == full ? full : ResolveLinks(parent);
        string combined = parent is null || parent == full ? full : Path.Combine(resolvedParent, Path.GetFileName(full));
        FileSystemInfo info = Directory.Exists(combined) ? new DirectoryInfo(combined) : new FileInfo(combined);
        return info.LinkTarget is { } target
            ? Path.GetFullPath(Path.IsPathRooted(target) ? target : Path.Combine(resolvedParent, target))
            : combined;
    }

    private static string Run(string executable, params string[] arguments)
    {
        ProcessStartInfo startInfo = new(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);
        using Process process = Process.Start(startInfo)!;
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        string output = process.StandardOutput.ReadToEnd();
        if (!process.WaitForExit(30_000))
        {
            process.Kill();
            throw new TimeoutException($"{executable} did not answer within 30 s");
        }
        return output;
    }
}
