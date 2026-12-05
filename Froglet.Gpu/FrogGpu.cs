using System.Reflection;
using Froglet.Extensions;
using Froglet.Gpu.Runtime;
using Froglet.Hosting;

namespace Froglet.Gpu;

/// <summary>
/// The `frog.gpu` extension, to plug into a Froglet host:
/// <code>
/// GpuRuntime gpu = FrogGpu.Register(builder);          // package, @gpu handler, native module `gpu`
/// // source: use frog.gpu;   @gpu fun f(…) { for (i in 0..n) { … } }
/// </code>
/// The native frog_gpu library is looked up at run time (`FROG_GPU_LIBRARY`); without it, or without a GPU, every
/// @gpu function runs in parallel on the CPU cores.
/// </summary>
public static class FrogGpu
{
    /// <summary>The package's JSON manifest (`froglet-package.json`), embedded in the assembly.</summary>
    public static string PackageJson { get; } = ReadPackage();

    private static string ReadPackage()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("frog.gpu.froglet-package.json")
                              ?? throw new InvalidOperationException("frog.gpu: manifest missing from the assembly.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Installs the package, its handler and the `gpu` module (exposed globally); returns the runtime.</summary>
    public static GpuRuntime Register(FletHostBuilder builder, FrogGpuOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        options ??= new FrogGpuOptions();
        FletPackageReadResult read = FletPackageJsonReader.Read(PackageJson, "frog.gpu/froglet-package.json");
        if (read.Package is null)
            throw new InvalidOperationException("frog.gpu: invalid manifest: " +
                                                string.Join("; ", read.Errors.Select(e => e.ToString())));
        GpuRuntime runtime = new(options);
        builder.AddLoweringHandler(new GpuKernelHandler());
        builder.AddPackage(read.Package);
        builder.AddModule(new GpuFletModule(runtime, options), exposeGlobally: true);
        return runtime;
    }
}
