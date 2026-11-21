using Froglet.Runtime;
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

    /// <summary>Registers a CLR object instance and returns its opaque Froglet native-object value.</summary>
    public FletValue RegisterNativeObject<T>(string typeName, T value) where T : class =>
        Host.RegisterNativeObject(typeName, value);

    /// <summary>Resolves an opaque Froglet native-object value to its registered CLR instance.</summary>
    public T ResolveNativeObject<T>(string typeName, FletValue value) where T : class =>
        Host.ResolveNativeObject<T>(typeName, value);

    /// <summary>
    /// Drops the registration behind a Froglet native-object value, typically in a <c>destroy</c> function, so the
    /// host stops keeping the CLR object alive. Later uses of the value fail to resolve.
    /// </summary>
    /// <returns>Whether a registration was dropped.</returns>
    public bool ReleaseNativeObject(FletValue value) => Host.ReleaseNativeObject(value);
}
