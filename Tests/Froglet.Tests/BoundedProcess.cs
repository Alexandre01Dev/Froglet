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

    internal static (int ExitCode, string Output, string Error) Run(string file, IEnumerable<string> arguments,
        string directory, TimeSpan? timeout = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments)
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
