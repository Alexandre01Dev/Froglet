using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Hosting;

public struct FletCallContext
{
    internal FletCallContext(FletHost host, string filePath, TextSpan span, IFletObjectRuntime? runtime = null)
    {
        Host = host;
        FilePath = filePath;
        Span = span;
        Runtime = runtime;
    }

    public FletHost Host { get; }

    public string FilePath { get; }

    public TextSpan Span { get; }

    /// <summary>
    /// The backend running the call, when it lent itself: the virtual machine or a typed IL module. A native
    /// that builds a collection needs it, because a collection's identity comes from the runtime that owns it.
    /// </summary>
    internal IFletObjectRuntime? Runtime { get; }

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
