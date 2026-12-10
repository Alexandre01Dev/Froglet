using System.Diagnostics;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Runs a C compiler or a native binary a test built, and gives up after a deadline: a program the backend
/// miscompiled into an endless loop must fail its test, not hold the test host for hours.
/// </summary>
/// <remarks>
/// Both streams are read while the process runs. Reading one to its end before the other, as the helpers used
/// to, blocks for ever once the process fills the second pipe — ASan writes its report to stderr — and a read to
/// the end of a process that never exits never returns, so the deadline would never be reached.
/// </remarks>
internal static class BoundedProcess
{
    /// <summary>Enough for clang with the sanitizers on a loaded machine; a test binary takes milliseconds.</summary>
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);

    private static readonly System.Text.UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// On Windows a program finds the DLLs it links only next to itself or on PATH — there is no rpath — so this is
    /// the environment that puts the folders of the libraries in <paramref name="linkerArguments"/> (a library
    /// file, or <c>-L</c>) first on PATH; null elsewhere, where the link records where they are.
    /// </summary>
    internal static IReadOnlyDictionary<string, string>? WindowsDllPath(IEnumerable<string> linkerArguments)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        List<string> directories = [];
        foreach (string argument in linkerArguments)
        {
            string? directory = argument.StartsWith("-L", StringComparison.Ordinal) ? argument[2..]
                : File.Exists(argument) ? Path.GetDirectoryName(Path.GetFullPath(argument))
                : null;
            if (!string.IsNullOrEmpty(directory) && !directories.Contains(directory, StringComparer.OrdinalIgnoreCase))
                directories.Add(directory);
        }
        if (directories.Count == 0)
            return null;
        directories.Add(Environment.GetEnvironmentVariable("PATH") ?? string.Empty);
        return new Dictionary<string, string> { ["PATH"] = string.Join(Path.PathSeparator, directories) };
    }

    internal static (int ExitCode, string Output, string Error) Run(string file, IEnumerable<string> arguments,
        string directory, TimeSpan? timeout = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        // As frog does before starting a C compiler: the Visual C++ variables (INCLUDE, LIB), found by vswhere.
        Froglet.Tiering.FletMsvcEnvironment.Ensure();
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // Froglet and the C runtime write UTF-8; the console's code page (CP850 on a French Windows) is not it.
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8
        };
        foreach (string argument in Froglet.Tiering.FletMsvcEnvironment.ArgumentsFor(file, arguments))
            info.ArgumentList.Add(argument);
        if (environment is not null)
        {
            foreach ((string name, string value) in environment)
                info.Environment[name] = value;
        }
        using Process process = Process.Start(info) ?? throw new InvalidOperationException($"'{file}' could not start.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        TimeSpan limit = timeout ?? DefaultTimeout;
        if (!process.WaitForExit(limit))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It exited between the wait and the kill.
            }
            process.WaitForExit();
            Assert.Fail($"'{Path.GetFileName(file)}' did not finish within {limit.TotalSeconds:F0} s and was killed." +
                $"{Environment.NewLine}{output.Result}{Environment.NewLine}{error.Result}");
        }
        // The exit is seen before the pipes are drained: wait for both reads to finish too.
        process.WaitForExit();
        return (process.ExitCode, output.Result, error.Result);
    }
}
