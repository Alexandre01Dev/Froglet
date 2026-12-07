using System.Text;
using Froglet.Packages;

namespace Froglet.Cli;

/// <summary>
/// The whole of <c>frog</c> behind one call: the <c>frog</c> executable is nothing else, and the deprecated
/// <c>FrogletCli</c> forwards its command lines here, so both behave the same.
/// </summary>
public static class FrogCommandLine
{
    /// <summary>
    /// Runs one command line and returns the process exit code. Started under a tool command's name (a launcher of
    /// <c>~/.frog/bin</c> on Windows), frog runs that command with every argument (<see cref="FrogMulticall"/>).
    /// </summary>
    public static async Task<int> RunAsync(string[] args) => await RunAsync(args, multicall: true);

    internal static async Task<int> RunAsync(string[] args, bool multicall)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        // frog examples check runs a command example's frog with its errors in its output, in the order a terminal
        // shows them (Froglet.CodeRun.CodeRunCommands).
        if (Environment.GetEnvironmentVariable(Froglet.CodeRun.CodeRunCommands.MergeStreamsVariable) == "1")
            Console.SetError(Console.Out);
        if (multicall)
        {
            try
            {
                if (await FrogMulticall.TryRunAsync(args, Environment.ProcessPath) is { } code)
                    return code;
            }
            catch (FrogPackageException exception)
            {
                Console.Error.WriteLine("error: " + exception.Message + (exception.Hint is null ? "" : "\n  → " + exception.Hint));
                return Cli.FailureExitCode;
            }
        }

        CliArguments parsed;
        try
        {
            parsed = CliArguments.Parse(args);
        }
        catch (CliUsageException exception)
        {
            Terminal plain = Terminal.Detect(forcePlain: true);
            plain.Error("frog: " + exception.Message);
            plain.Error("Help: frog help");
            return Cli.UsageExitCode;
        }

        Terminal terminal = Terminal.Detect(parsed.Flag("plain") || parsed.Flag("no-color"));
        Cli cli = new(terminal, parsed);
        try
        {
            return await cli.RunAsync();
        }
        catch (CliUsageException exception)
        {
            // Point at the command's own help only when the command exists.
            string help = parsed.Command is { } command && Cli.IsCommand(command) ? "frog help " + command : "frog help";
            cli.Fail("Invalid command", exception.Message, "Help: " + help);
            return Cli.UsageExitCode;
        }
        catch (FrogPackageException exception)
        {
            cli.Fail(exception switch
            {
                FrogResolutionException => "Cannot resolve the dependencies",
                FrogCapabilityException => "New capabilities need your approval",
                FrogPublishForbiddenException => "Publishing refused",
                _ => "Failed"
            }, exception.Message, exception.Hint);
            return Cli.FailureExitCode;
        }
        catch (OperationCanceledException)
        {
            cli.Fail("Interrupted", null, null);
            return Cli.FailureExitCode;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            cli.Fail("File access error", FrogFormat.Describe(exception), null);
            return Cli.FailureExitCode;
        }
    }
}
