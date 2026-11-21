using Froglet.DebugAdapter;

namespace Froglet.Cli;

/// <summary>
/// <c>frog debug</c>: the debug adapter. An editor starts it and speaks the Debug Adapter Protocol on its standard
/// input and output to drive a program on the VM (breakpoints, stepping, variables); see the "Debugging" page of
/// Docs/guide. Nothing may write to the console before the session takes it over, or the protocol is corrupted.
/// </summary>
internal sealed partial class Cli
{
    private int Debug()
    {
        if (_args.Positionals.Count > 0)
            throw new CliUsageException("frog debug takes no argument: the editor sends the program in its launch request.");
        return FrogletDebugSession.RunOnStandardStreams();
    }
}
