using System.Text;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// A package compiled for shipping without its sources (FROGLET_SPEC.md §15.5.4): its stripped bytecode, with its
/// exports, and a header for each public module, keyed by the module file's path relative to the package folder.
/// </summary>
public sealed record FletPackageBuildResult(
    byte[]? Bytecode,
    IReadOnlyDictionary<string, string> Headers,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool IsSuccess => Bytecode is not null && Diagnostics.Count == 0;
}

/// <summary>
/// Compiles a library package for shipping without its sources: every module of the package goes into one stripped
/// bytecode module, and every public module (all of them without an <c>api</c> block) gets a header that dependents
/// compile against; the linker then puts the package's bytecode in their programs (FROGLET_SPEC.md §15.5.4).
/// </summary>
/// <example>
/// <code>
/// FletPackageBuildResult build = FletPackageBuild.Build("path/to/dreamnet", host);
/// File.WriteAllBytes("build/dreamnet.fletbc", build.Bytecode!);
/// </code>
/// </example>
public static class FletPackageBuild
{
    /// <summary>The bytecode file of a precompiled package, beside its manifest: <c>&lt;short name&gt;.fletbc</c>.</summary>
    public static string BytecodeFileName(string packageName) =>
        FletPackageNaming.ShortName(packageName) + FletBytecodeFile.Extension;

    public static FletPackageBuildResult Build(string projectDirectory, FletHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        string root = Path.GetFullPath(projectDirectory);
        string anchor = Path.Combine(root, "$package.flet");
        FletProjectManifestResult manifestResult = FletProjectManifest.Discover(
            Path.Combine(root, FletProjectManifest.DefaultFileName), host.ManifestDirectiveProviders);
        if (!manifestResult.IsSuccess || manifestResult.Manifest is not { } manifest)
            return Failed(manifestResult.Diagnostics.Count > 0 ? [.. manifestResult.Diagnostics] : [Error(root, "No project.pad in this folder.")]);
        if (manifest.Package.Name is not { } name)
            return Failed([Error(manifest.FilePath, "Only a package can be precompiled: its manifest names no package.")]);
        if (manifest.Dependencies.Count > 0)
        {
            return Failed([Error(manifest.FilePath,
                $"Package '{name}' depends on other packages; a precompiled package may use the standard library only " +
                "for now. Publish it with its sources.")]);
        }

        string sources = manifest.FullPathOf(manifest.SourcesFolder) ?? root;
        Dictionary<string, string> modulesByPath = Modules(sources, name);
        HashSet<string> api = PublicModules(manifest, name, modulesByPath.Values);
        if (api.Count == 0)
            return Failed([Error(manifest.FilePath, $"Package '{name}' has no public module to compile.")]);

        StringBuilder entry = new();
        int alias = 0;
        foreach (string module in api.Order(StringComparer.Ordinal))
            entry.Append("include ").Append(module).Append(" as __package").Append(alias++).Append('\n');
        FletCompilation compilation = new(SyntaxTree.Parse(SourceText.From(entry.ToString(), anchor)))
        {
            ManifestAnchor = Path.Combine(root, FletProjectManifest.DefaultFileName)
        };
        FletCompilationResult compiled = compilation.CompileAsPackage(host);
        if (!compiled.IsSuccess || compiled.Module is not { } module0)
            return Failed([.. compiled.Diagnostics]);

        if (module0.Externs.Count > 0 || module0.EventHandlers.Count > 0)
        {
            return Failed([Error(manifest.FilePath,
                $"Package '{name}' has extern functions or event handlers, which only a package shipped with its sources may have.")]);
        }

        Dictionary<string, string> headers = new(StringComparer.Ordinal);
        List<string> types = [];
        List<Diagnostic> diagnostics = [];
        foreach ((string path, string module) in modulesByPath.OrderBy(pair => pair.Value, StringComparer.Ordinal))
        {
            if (!api.Contains(module))
                continue;
            SyntaxTree tree = SyntaxTree.Parse(SourceText.From(File.ReadAllText(path, Encoding.UTF8), path));
            headers[Path.GetRelativePath(root, path).Replace('\\', '/')] =
                FletPackageHeaders.Generate(tree, imported => !IsOwnModule(imported, name) || api.Contains(imported));
            types.AddRange(ExportedTypes(tree));
        }

        List<FletPackageExport> functions = [];
        for (int id = 0; id < module0.Functions.Count; id++)
        {
            FletFunction function = module0.Functions[id];
            int source = module0.Instructions[function.EntryPoint].SourceIndex;
            if (modulesByPath.TryGetValue(Path.GetFullPath(module0.Sources[source].FilePath), out string? module) &&
                api.Contains(module))
                functions.Add(new FletPackageExport(module, function.Name, id));
        }

        FletPackageExports exports = new(name, [.. api.Order(StringComparer.Ordinal)], functions, types);
        byte[] bytecode;
        try
        {
            bytecode = FletBytecodeFile.Write(module0, host, new FletBytecodeWriteOptions
            {
                Strip = true,
                SourceRoot = root,
                Package = exports
            });
        }
        catch (FletBytecodeFormatException exception)
        {
            return Failed([Error(manifest.FilePath, $"Package '{name}' cannot be precompiled: {exception.Reason}")]);
        }
        return new FletPackageBuildResult(bytecode, headers, diagnostics);
    }

    /// <summary>Every module file of the package, by full path, with its dotted name; tests and per-platform files left out.</summary>
    internal static Dictionary<string, string> Modules(string sources, string package)
    {
        Dictionary<string, string> modules = new(StringComparer.Ordinal);
        string shortName = FletPackageNaming.ShortName(package);
        string rootFile = Path.Combine(sources, shortName + ".flet");
        if (File.Exists(rootFile))
            modules[Path.GetFullPath(rootFile)] = package;
        string folder = Path.Combine(sources, shortName);
        if (Directory.Exists(folder))
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*.flet", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(folder, file);
                string stem = relative[..^".flet".Length];
                if (stem.EndsWith("_test", StringComparison.Ordinal) || Path.GetFileName(stem).Contains('.'))
                    continue;
                modules[Path.GetFullPath(file)] = package + "." + stem.Replace('\\', '.').Replace('/', '.');
            }
        }
        return modules;
    }

    private static HashSet<string> PublicModules(FletProjectManifest manifest, string package, IEnumerable<string> modules)
    {
        if (manifest.ApiModules.Count == 0)
            return new HashSet<string>(modules, StringComparer.Ordinal);
        HashSet<string> listed = new(
            manifest.ApiModules.Select(module => module.Length == 0 ? package : package + "." + module),
            StringComparer.Ordinal);
        listed.IntersectWith(modules);
        return listed;
    }

    private static bool IsOwnModule(string module, string package) =>
        module == package || module.StartsWith(package + ".", StringComparison.Ordinal);

    private static IEnumerable<string> ExportedTypes(SyntaxTree tree)
    {
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            if (statement is not ExportDeclarationSyntax { IsInternal: false } export)
                continue;
            SyntaxToken? identifier = export.Declaration switch
            {
                ClassDeclarationSyntax declaration => declaration.Identifier,
                InterfaceDeclarationSyntax declaration => declaration.Identifier,
                EnumDeclarationSyntax declaration => declaration.Identifier,
                RecordDeclarationSyntax declaration => declaration.Identifier,
                _ => null
            };
            if (identifier is not null)
                yield return identifier.Text;
        }
    }

    private static Diagnostic Error(string path, string message) =>
        new("FLET1754", message, path, new TextSpan(0, 0), new TextPosition(1, 1));

    private static FletPackageBuildResult Failed(IReadOnlyList<Diagnostic> diagnostics) =>
        new(null, new Dictionary<string, string>(), diagnostics);
}
