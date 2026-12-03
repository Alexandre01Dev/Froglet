using System.Reflection;
using Froglet.Extensions;
using Froglet.Gpu.Runtime;
using Froglet.Hosting;

namespace Froglet.Gpu;

/// <summary>
/// L'extension `frog.gpu`, à brancher sur un hôte Froglet :
/// <code>
/// GpuRuntime gpu = FrogGpu.Register(builder);          // paquet, gestionnaire @gpu, module natif `gpu`
/// // source : use frog.gpu;   @gpu fun f(…) { for (i in 0..n) { … } }
/// </code>
/// La bibliothèque native frog_gpu est cherchée à l'exécution (`FROG_GPU_LIBRARY`) ; sans elle, ou sans GPU, chaque
/// fonction @gpu tourne en parallèle sur les cœurs.
/// </summary>
public static class FrogGpu
{
    /// <summary>Le manifeste JSON du paquet (`froglet-package.json`), embarqué dans l'assemblage.</summary>
    public static string PackageJson { get; } = ReadPackage();

    private static string ReadPackage()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("frog.gpu.froglet-package.json")
                              ?? throw new InvalidOperationException("frog.gpu : manifeste absent de l'assemblage.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Installe le paquet, son gestionnaire et le module `gpu` (exposé globalement) ; renvoie l'environnement.</summary>
    public static GpuRuntime Register(FletHostBuilder builder, FrogGpuOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        options ??= new FrogGpuOptions();
        FletPackageReadResult read = FletPackageJsonReader.Read(PackageJson, "frog.gpu/froglet-package.json");
        if (read.Package is null)
            throw new InvalidOperationException("frog.gpu : manifeste invalide : " +
                                                string.Join("; ", read.Errors.Select(e => e.ToString())));
        GpuRuntime runtime = new(options);
        builder.AddLoweringHandler(new GpuKernelHandler());
        builder.AddPackage(read.Package);
        builder.AddModule(new GpuFletModule(runtime, options), exposeGlobally: true);
        return runtime;
    }
}
