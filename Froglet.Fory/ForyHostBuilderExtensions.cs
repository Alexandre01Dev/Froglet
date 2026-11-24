using Froglet.Fory.Codecs;
using Froglet.Hosting;

namespace Froglet.Fory;

/// <summary>How a host opts in to the fory and codec modules.</summary>
public static class ForyHostBuilderExtensions
{
    /// <summary>
    /// Registers <c>fory</c> and <c>codec</c> together, so that the Binary codec writes the wire names
    /// <c>fory.register</c> sets. Neither module is part of the language core; a host that never calls this has
    /// neither.
    /// </summary>
    public static FletHostBuilder AddForyModules(this FletHostBuilder builder, ForyFletModule? fory = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        fory ??= new ForyFletModule();
        return builder.AddModule(fory).AddModule(new CodecFletModule(fory));
    }
}
