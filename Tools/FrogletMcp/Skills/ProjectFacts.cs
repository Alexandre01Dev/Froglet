using Froglet.Diagnostics;
using Froglet.LanguageServer.Engine;
using Froglet.LanguageServer.Language;
using Froglet.ProjectSystem;
using Froglet.Syntax;

namespace Froglet.LanguageServer.Mcp.Skills;

/// <summary>A module a project can use, with its main names.</summary>
public sealed record ModuleFacts(string Name, string Origin, IReadOnlyList<string> Types, IReadOnlyList<string> Functions);

/// <summary>An installed library package and the modules it offers.</summary>
public sealed record PackageFacts(string Name, string Version, IReadOnlyList<ModuleFacts> Modules);

/// <summary>What the skill says about one project, read from its manifest, its lock and its interface files.</summary>
public sealed class ProjectFacts
{
    public required string Directory { get; init; }

    /// <summary>The manifest's path, or null for a folder without one.</summary>
    public string? ManifestPath { get; init; }

    /// <summary>Why the manifest could not be read, when it could not.</summary>
    public string? ManifestProblem { get; init; }

    public FletProjectManifest? Manifest { get; init; }

    public IReadOnlyList<PackageFacts> Packages { get; init; } = [];

    /// <summary>Why the installed packages could not be read (for example, frog install was never run).</summary>
    public string? PackagesProblem { get; init; }

    public IReadOnlyList<ModuleFacts> Interfaces { get; init; } = [];

    public int SourceFileCount { get; init; }

    public int TestFileCount { get; init; }

    public string Name => Manifest?.Package.Name ?? Path.GetFileName(Directory.TrimEnd(Path.DirectorySeparatorChar));

    /// <summary>Reads the facts of the project at <paramref name="directory"/>.</summary>
    public static ProjectFacts Read(string directory)
    {
        string root = Path.GetFullPath(directory);
        string manifestPath = Path.Combine(root, FletProjectManifest.DefaultFileName);
        FletProjectManifest? manifest = null;
        string? manifestProblem = null;
        if (File.Exists(manifestPath))
        {
            // Read as a consumer reads a dependency's manifest: lines a host claims (web, server…) are skipped,
            // not reported, since this reader registers no host.
            FletProjectManifestResult parsed = FletProjectManifest.ParsePackageManifest(File.ReadAllText(manifestPath), manifestPath);
            manifest = parsed.Manifest;
            if (!parsed.IsSuccess)
                manifestProblem = string.Join("; ", parsed.Diagnostics.Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
        }

        List<PackageFacts> packages = [];
        string? packagesProblem = null;
        if (manifest is not null && (manifest.Dependencies.Count > 0 || File.Exists(Path.Combine(root, "frog.lock"))))
        {
            DiagnosticBag diagnostics = new();
            FletInstalledPackageSet? installed = FletInstalledPackageSet.Load(manifest, diagnostics);
            if (installed is null)
            {
                packagesProblem = string.Join("; ", diagnostics.ToArray().Select(diagnostic => diagnostic.Message));
            }
            else
            {
                foreach (FletInstalledPackage package in installed.Packages.OrderBy(package => package.Name, StringComparer.Ordinal))
                    packages.Add(new PackageFacts(package.Name, package.Version, PackageModules(package)));
            }
        }

        List<string> sources = SourceFiles(root);
        return new ProjectFacts
        {
            Directory = root,
            ManifestPath = File.Exists(manifestPath) ? manifestPath : null,
            ManifestProblem = manifestProblem,
            Manifest = manifest,
            Packages = packages,
            PackagesProblem = packagesProblem,
            Interfaces = InterfaceModules(root),
            SourceFileCount = sources.Count,
            TestFileCount = sources.Count(path => Path.GetFileName(path).EndsWith("_test.flet", StringComparison.OrdinalIgnoreCase)),
        };
    }

    /// <summary>The native modules the project's <c>.fleti</c> files declare, as the language server finds them.</summary>
    private static IReadOnlyList<ModuleFacts> InterfaceModules(string root)
    {
        List<ModuleFacts> modules = [];
        foreach (string path in InterfaceFileReader.Discover(Path.Combine(root, "main.flet")))
        {
            InterfaceModule? module = InterfaceFileReader.Read(path);
            if (module is null || modules.Any(existing => existing.Name == module.ModuleName))
                continue;
            modules.Add(new ModuleFacts(
                module.ModuleName,
                Path.GetRelativePath(root, path),
                module.MembersByType.Keys.Order(StringComparer.Ordinal).ToArray(),
                module.Globals.Where(entry => entry.Kind == LibraryEntryKind.Function)
                    .Select(entry => entry.Name).Distinct().Order(StringComparer.Ordinal).ToArray()));
        }
        return modules.OrderBy(module => module.Name, StringComparer.Ordinal).ToArray();
    }

    /// <summary>A package's modules (its .flet files as dotted paths) and what each one exports.</summary>
    private static IReadOnlyList<ModuleFacts> PackageModules(FletInstalledPackage package)
    {
        List<ModuleFacts> modules = [];
        foreach (string file in SourceFiles(package.RootDirectory))
        {
            if (Path.GetFileName(file).EndsWith("_test.flet", StringComparison.OrdinalIgnoreCase))
                continue;
            string relative = Path.ChangeExtension(Path.GetRelativePath(package.RootDirectory, file), null);
            string[] segments = relative.Split(Path.DirectorySeparatorChar);
            string moduleName = segments.Length == 1 && segments[0] == package.Name
                ? package.Name
                : package.Name + "." + string.Join('.', segments);

            SyntaxTree tree = SyntaxTree.Parse(File.ReadAllText(file), file);
            List<TextSpanRange> exported = tree.Root.Statements.OfType<ExportDeclarationSyntax>()
                .Select(export => new TextSpanRange(export.Declaration.Span.Start, export.Declaration.Span.End))
                .ToList();
            List<string> types = [];
            List<string> functions = [];
            foreach (Declaration declaration in DeclarationIndex.Build(tree.Root))
            {
                if (!exported.Any(range => range.Contains(declaration.NameSpan.Start)))
                    continue;
                if (declaration.Kind is DeclarationKind.Function)
                    functions.Add(declaration.Name);
                else if (declaration.Kind is DeclarationKind.Class or DeclarationKind.Struct or DeclarationKind.Record
                         or DeclarationKind.Enum or DeclarationKind.Interface)
                    types.Add(declaration.Name);
            }
            modules.Add(new ModuleFacts(moduleName, Path.GetRelativePath(package.RootDirectory, file),
                types.Distinct().ToArray(), functions.Distinct().ToArray()));
        }
        return modules.OrderBy(module => module.Name, StringComparer.Ordinal).ToArray();
    }

    private readonly record struct TextSpanRange(int Start, int End)
    {
        public bool Contains(int position) => position >= Start && position < End;
    }

    private static List<string> SourceFiles(string root)
    {
        List<string> found = [];
        if (!System.IO.Directory.Exists(root))
            return found;
        Walk(root);
        found.Sort(StringComparer.Ordinal);
        return found;

        void Walk(string directory)
        {
            found.AddRange(System.IO.Directory.EnumerateFiles(directory, "*.flet"));
            foreach (string child in System.IO.Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                if (name.StartsWith('.') || name is "bin" or "obj" or "node_modules")
                    continue;
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                    continue;
                Walk(child);
            }
        }
    }
}
