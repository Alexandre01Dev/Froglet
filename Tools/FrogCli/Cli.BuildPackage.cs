using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── build --package (a precompiled library) ─────────────────────────────

    /// <summary>
    /// <c>frog build --package [-o folder]</c>: the library package as it ships without its sources
    /// (FROGLET_SPEC.md §15.5.4): its manifest, readme and licenses, a header for each public module and
    /// <c>&lt;name&gt;.fletbc</c>, its stripped bytecode with its exports. <c>frog publish</c> inside that folder
    /// publishes it; dependents install and import it as any package.
    /// </summary>
    private int BuildPackage()
    {
        FrogProject project = CurrentProject("precompile", "Run frog build --package inside the package's project.");
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(Console.Out), exposeGlobally: true).Build();
        FletPackageBuildResult build = FletPackageBuild.Build(project.Directory, host);
        if (!build.IsSuccess)
        {
            int errors = PrintDiagnostics(build.Diagnostics);
            Console.Error.WriteLine($"error: The package was not precompiled: {errors} error{(errors == 1 ? "" : "s")}");
            return 1;
        }

        string output = Path.GetFullPath(_args.Value("output") ?? Path.Combine(project.Directory, "build", "package"));
        string root = Path.GetFullPath(project.Directory);
        if (string.Equals(output.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            throw new CliUsageException("-o names the package's own folder, whose sources it would replace: choose another folder.");
        Directory.CreateDirectory(output);
        File.Copy(project.ManifestPath, Path.Combine(output, Path.GetFileName(project.ManifestPath)), overwrite: true);
        foreach (string file in Directory.EnumerateFiles(root))
        {
            string name = Path.GetFileName(file);
            if (name.StartsWith("README", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("CHANGELOG", StringComparison.OrdinalIgnoreCase))
                File.Copy(file, Path.Combine(output, name), overwrite: true);
        }
        foreach ((string path, string text) in build.Headers)
        {
            string target = Path.Combine(output, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, text);
        }
        string bytecode = Path.Combine(output, FletPackageBuild.BytecodeFileName(project.Package.Name!));
        File.WriteAllBytes(bytecode, build.Bytecode!);

        Console.WriteLine($"Precompiled {project.Package.Name} {project.Package.Version}");
        Console.WriteLine($"  {DisplayPath(bytecode)}  {build.Bytecode!.Length / 1024.0:0.0} KiB, no sources");
        Console.WriteLine($"  {build.Headers.Count} public module{(build.Headers.Count == 1 ? "" : "s")}: {string.Join(", ", build.Headers.Keys)}");
        Console.WriteLine($"  → frog publish inside {DisplayPath(output)} publishes it.");
        return 0;
    }
}
