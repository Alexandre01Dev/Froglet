using System.Diagnostics;
using Xunit;
using Xunit.Sdk;

namespace Froglet.Tests;

/// <summary>
/// The helper every native test runs the C compiler and its binaries through: a process that never ends fails
/// its test within the deadline, and one that fills its error stream still returns.
/// </summary>
public sealed class BoundedProcessTests
{
    [Fact]
    public void AProcessThatNeverEndsFailsItsTestWithinTheDeadline()
    {
        if (!File.Exists("/bin/sleep"))
            return;
        Stopwatch elapsed = Stopwatch.StartNew();
        FailException failure = Assert.Throws<FailException>(() =>
            BoundedProcess.Run("/bin/sleep", ["600"], Path.GetTempPath(), TimeSpan.FromSeconds(1)));
        Assert.Contains("did not finish", failure.Message);
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(30), $"The helper took {elapsed.Elapsed} to give up.");
    }

    [Fact]
    public void AProcessFillingItsErrorStreamStillReturns()
    {
        if (!File.Exists("/bin/sh"))
            return;
        // Well past a pipe's buffer on stderr before anything on stdout: reading stdout to its end first, as the
        // helpers did, waits for ever on a process blocked writing stderr.
        (int exitCode, string output, string error) = BoundedProcess.Run("/bin/sh",
            ["-c", "i=0; while [ $i -lt 4000 ]; do echo 'a line of the error stream' >&2; i=$((i+1)); done; echo done"],
            Path.GetTempPath(), TimeSpan.FromSeconds(60));
        Assert.Equal(0, exitCode);
        Assert.Equal("done", output.Trim());
        Assert.True(error.Length > 64 * 1024, $"Only {error.Length} characters of the error stream were read.");
    }
}
