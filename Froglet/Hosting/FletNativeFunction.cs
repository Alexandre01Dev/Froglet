using Froglet.Runtime;

namespace Froglet.Hosting;

public delegate FletCallResult FletNativeFunction(
    ref FletCallContext context,
    ReadOnlySpan<FletValue> arguments);
