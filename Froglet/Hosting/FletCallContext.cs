using Froglet.Text;

namespace Froglet.Hosting;

public struct FletCallContext
{
    internal FletCallContext(FletHost host, string filePath, TextSpan span)
    {
        Host = host;
        FilePath = filePath;
        Span = span;
    }

    public FletHost Host { get; }

    public string FilePath { get; }

    public TextSpan Span { get; }
}
