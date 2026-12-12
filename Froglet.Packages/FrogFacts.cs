using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Packages;

/// <summary>One declaration of a file: a function, a method, a type, an extern.</summary>
/// <param name="Id">Stable within the project: <c>shop/price.flet#total</c>, <c>shop/cart.flet#Cart.add</c>.</param>
/// <param name="Kind">function, method, class, interface, record, enum, type, extern.</param>
/// <param name="Name">The declared name.</param>
/// <param name="Container">The enclosing type for a method, else null.</param>
/// <param name="Line">First line (from 1).</param>
/// <param name="EndLine">Last line (from 1).</param>
/// <param name="Signature">The header on one line, without the body.</param>
/// <param name="Doc">The <c>///</c> comment above it, or null.</param>
/// <param name="Exported">Whether it is declared with <c>export</c> (a method follows its type).</param>
public sealed record FrogFactDeclaration(
    string Id,
    string Kind,
    string Name,
    string? Container,
    int Line,
    int EndLine,
    string Signature,
    string? Doc,
    bool Exported)
{
    /// <summary>For an extern: the library it binds.</summary>
    public string? ExternLibrary { get; set; }

    /// <summary>For an extern: the C symbol.</summary>
    public string? ExternSymbol { get; set; }

    /// <summary>For an extern the compiler accepted: its C prototype as the compiler calls it.</summary>
    public string? CPrototype { get; set; }
}

/// <summary>An <c>include</c> of a file: the module it names and where it was found.</summary>
/// <param name="Module">The dotted module name, or the path of <c>include "path"</c>.</param>
/// <param name="Alias">The <c>as</c> name, or null.</param>
/// <param name="Line">Its line (from 1).</param>
/// <param name="File">The file it resolved to, relative to the root, or null.</param>
/// <param name="Host">Whether the host provides it (<c>std.process</c>), not a source file.</param>
/// <param name="Package">The package it resolved to when that package's folder lies outside the root (a path
/// dependency), whose file then has no relative path; else null.</param>
public sealed record FrogFactImport(string Module, string? Alias, int Line, string? File, bool Host, string? Package = null);

/// <summary>A use of something by code of the file, as the compiler resolved it.</summary>
/// <param name="From">The declaration whose code makes the use (<c>file#</c> for top-level code).</param>
/// <param name="To">A declaration id, <c>host:std.io.print</c>, or <c>method:add</c> (a call by name on an object).</param>
/// <param name="Kind">call, reference (a function taken as a value), host (a host module's function), method.</param>
/// <param name="Line">The line of the use (from 1).</param>
public sealed record FrogFactUse(string From, string To, string Kind, int Line);

/// <summary>Everything <c>frog facts</c> says about one file.</summary>
public sealed class FrogFactFile
{
    /// <summary>Relative to the root, with <c>/</c>.</summary>
    public required string Path { get; init; }

    /// <summary>SHA-256 of the bytes read, lowercase hex.</summary>
    public required string Sha256 { get; init; }

    /// <summary>The module name it is included by.</summary>
    public required string Module { get; init; }

    /// <summary>The installed package it belongs to (<c>.frog/packages/&lt;name&gt;/…</c>), or null for the project's own.</summary>
    public string? Package { get; init; }

    /// <summary>Whether a program that holds this file compiled; uses are known only then.</summary>
    public bool Compiled { get; set; }

    /// <summary>The first error when it did not compile.</summary>
    public string? Diagnostic { get; set; }

    /// <summary>The comment that opens the file, or null.</summary>
    public string? Doc { get; init; }

    public List<FrogFactDeclaration> Declarations { get; } = [];

    public List<FrogFactImport> Imports { get; } = [];

    public List<FrogFactUse> Uses { get; } = [];
}

/// <summary>
/// <c>frog facts</c>: what a project's files declare, include and use, read from the parser and from the bytecode
/// the compiler makes (the compiler resolves every call), for tools that show how a project is linked (pond). Each
/// file asked for is compiled as an entry, as <c>frog check</c> compiles a file, unless a program compiled before
/// already holds it; a file that does not compile still has its declarations and includes. Docs/PACKAGES.md,
/// "frog facts".
/// </summary>
public static class FrogFacts
{
    /// <summary>The schema of the JSON <see cref="Write"/> produces.</summary>
    public const string Schema = "frog-facts/1";

    /// <summary>The facts of <paramref name="files"/> (absolute paths under <paramref name="root"/>).</summary>
    /// <param name="root">The project folder: paths are written relative to it.</param>
    /// <param name="files">The files to describe.</param>
    /// <param name="hostFor">The host a file is compiled with (the project's, as <c>frog check</c> makes it).</param>
    /// <param name="compile">False to read the syntax only (no uses).</param>
    public static IReadOnlyList<FrogFactFile> Collect(
        string root,
        IReadOnlyList<string> files,
        Func<string, FletHost> hostFor,
        bool compile = true)
    {
        root = Path.GetFullPath(root);
        Dictionary<string, FrogFactFile> wanted = new(StringComparer.Ordinal);
        List<FrogFactFile> result = [];
        SyntaxCache syntax = new(root);
        Layout layout = Layout.Of(root);
        foreach (string file in files.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal))
        {
            string? relative = Relative(root, file);
            if (relative is null || !File.Exists(file))
                continue;
            byte[] bytes = File.ReadAllBytes(file);
            // As File.ReadAllText reads it, which the compiler does: without the UTF-8 byte order mark.
            int start = bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;
            FileSyntax parsed = syntax.Get(file, Encoding.UTF8.GetString(bytes, start, bytes.Length - start))!;
            FrogFactFile facts = new()
            {
                Path = relative,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
                Module = ModuleName(root, relative, layout.SourceRoot),
                Package = PackageOf(relative),
                Doc = parsed.ModuleDoc,
            };
            facts.Declarations.AddRange(parsed.Declarations);
            wanted[file] = facts;
            result.Add(facts);
        }

        if (compile)
        {
            foreach (string file in wanted.Keys.ToList())
            {
                if (wanted[file].Compiled)
                    continue;
                FletHost host = hostFor(file);
                FletCompilationResult compilation;
                try
                {
                    compilation = FletCompilation.Create(syntax.Get(file)!.Text.ToString(), file).Compile(host);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    wanted[file].Diagnostic = $"the compiler stopped: {exception.GetType().Name}: {exception.Message}";
                    continue;
                }
                if (compilation.Module is not BytecodeModule module)
                {
                    wanted[file].Diagnostic = compilation.Diagnostics
                        .FirstOrDefault(diagnostic => diagnostic.Severity == Diagnostics.FletDiagnosticSeverity.Error)?.ToString();
                    continue;
                }
                ReadProgram(module, host, wanted, syntax);
            }
        }

        foreach (FrogFactFile facts in result)
        {
            string full = Path.Combine(root, facts.Path);
            foreach (FrogFactImport import in syntax.Get(full)!.Imports)
                facts.Imports.Add(Resolve(import, root, facts, hostFor, layout));
        }
        return result;
    }

    /// <summary>The JSON of <c>frog facts --json</c> (schema <see cref="Schema"/>).</summary>
    public static void Write(Stream stream, string root, string frogVersion, IReadOnlyList<FrogFactFile> files)
    {
        using Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = false });
        writer.WriteStartObject();
        writer.WriteString("$schema", Schema);
        writer.WriteString("frog", frogVersion);
        writer.WriteString("root", Path.GetFullPath(root).Replace('\\', '/'));
        writer.WriteStartArray("files");
        foreach (FrogFactFile file in files)
        {
            writer.WriteStartObject();
            writer.WriteString("path", file.Path);
            writer.WriteString("sha256", file.Sha256);
            writer.WriteString("module", file.Module);
            Optional(writer, "package", file.Package);
            writer.WriteBoolean("compiled", file.Compiled);
            Optional(writer, "diagnostic", file.Diagnostic);
            Optional(writer, "doc", file.Doc);
            writer.WriteStartArray("declarations");
            foreach (FrogFactDeclaration declaration in file.Declarations)
            {
                writer.WriteStartObject();
                writer.WriteString("id", declaration.Id);
                writer.WriteString("kind", declaration.Kind);
                writer.WriteString("name", declaration.Name);
                Optional(writer, "container", declaration.Container);
                writer.WriteNumber("line", declaration.Line);
                writer.WriteNumber("endLine", declaration.EndLine);
                writer.WriteString("signature", declaration.Signature);
                Optional(writer, "doc", declaration.Doc);
                writer.WriteBoolean("exported", declaration.Exported);
                if (declaration.ExternLibrary is not null || declaration.ExternSymbol is not null)
                {
                    writer.WriteStartObject("extern");
                    Optional(writer, "library", declaration.ExternLibrary);
                    Optional(writer, "symbol", declaration.ExternSymbol);
                    Optional(writer, "cPrototype", declaration.CPrototype);
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("imports");
            foreach (FrogFactImport import in file.Imports)
            {
                writer.WriteStartObject();
                writer.WriteString("module", import.Module);
                Optional(writer, "alias", import.Alias);
                writer.WriteNumber("line", import.Line);
                Optional(writer, "file", import.File);
                Optional(writer, "package", import.Package);
                writer.WriteBoolean("host", import.Host);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("uses");
            foreach (FrogFactUse use in file.Uses)
            {
                writer.WriteStartObject();
                writer.WriteString("from", use.From);
                writer.WriteString("to", use.To);
                writer.WriteString("kind", use.Kind);
                writer.WriteNumber("line", use.Line);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    // ───────────────────────────── the program ─────────────────────────────

    /// <summary>Reads the uses of every wanted file this program holds, and marks them compiled.</summary>
    private static void ReadProgram(BytecodeModule module, FletHost host, Dictionary<string, FrogFactFile> wanted, SyntaxCache syntax)
    {
        // Which wanted file each source of the program is, and the syntax of every source (callees included).
        FrogFactFile?[] factsOf = new FrogFactFile?[module.Sources.Count];
        FileSyntax?[] syntaxOf = new FileSyntax?[module.Sources.Count];
        for (int index = 0; index < module.Sources.Count; index++)
        {
            string path = module.Sources[index].FilePath;
            if (!IsFile(path))
                continue;
            string full = Path.GetFullPath(path);
            syntaxOf[index] = syntax.Get(full);
            if (wanted.TryGetValue(full, out FrogFactFile? facts) && !facts.Compiled)
                factsOf[index] = facts;
        }
        if (factsOf.All(facts => facts is null))
            return;

        // The declaration each function of the program belongs to, found by the line its code starts on.
        string?[] functionOwner = new string?[module.Functions.Count];
        for (int index = 0; index < module.Functions.Count; index++)
        {
            int entry = module.Functions[index].EntryPoint;
            if (entry < 0 || entry >= module.Instructions.Count)
                continue;
            Instruction first = module.Instructions[entry];
            if (Place(module, syntaxOf, first) is { } place)
                functionOwner[index] = place.Syntax.Owner(place.Line);
        }

        HashSet<(FrogFactFile, string, string, string, int)> seen = [];
        foreach (Instruction instruction in module.Instructions)
        {
            if (instruction.OpCode is not (OpCode.CallFlet or OpCode.MakeClosure or OpCode.CallNative or OpCode.CallObjectMethod or OpCode.CallExtern))
                continue;
            if (instruction.SourceIndex < 0 || instruction.SourceIndex >= factsOf.Length || factsOf[instruction.SourceIndex] is not { } facts)
                continue;
            if (Place(module, syntaxOf, instruction) is not { } place)
                continue;
            string from = place.Syntax.Owner(place.Line);
            (string To, string Kind)? use = instruction.OpCode switch
            {
                OpCode.CallFlet or OpCode.MakeClosure when instruction.Operand >= 0 && instruction.Operand < functionOwner.Length &&
                                                          functionOwner[instruction.Operand] is { } callee =>
                    (callee, instruction.OpCode == OpCode.CallFlet ? "call" : "reference"),
                OpCode.CallNative => HostFunction(host, instruction.Operand) is { } name ? ("host:" + name, "host") : null,
                OpCode.CallObjectMethod when instruction.Operand >= 0 && instruction.Operand < module.Constants.Count &&
                                             module.Constants[instruction.Operand].Kind == Runtime.FletValueKind.String =>
                    ("method:" + MethodName(module.Constants[instruction.Operand].AsString()), "method"),
                _ => null
            };
            if (instruction.OpCode == OpCode.CallExtern && instruction.Operand >= 0 && instruction.Operand < module.Externs.Count)
            {
                // An extern's body is this one call: its C side, as the compiler will call it.
                FletExternFunction external = module.Externs[instruction.Operand];
                if (facts.Declarations.FirstOrDefault(declaration => declaration.Id == from) is { } declaration)
                {
                    declaration.ExternLibrary ??= external.Library;
                    declaration.ExternSymbol ??= external.Symbol;
                    declaration.CPrototype = external.CPrototype;
                }
                continue;
            }
            if (use is not { } found || found.To == from)
                continue;
            if (seen.Add((facts, from, found.To, found.Kind, place.Line)))
                facts.Uses.Add(new FrogFactUse(from, found.To, found.Kind, place.Line));
        }

        foreach (FrogFactFile? facts in factsOf)
        {
            if (facts is not null)
            {
                facts.Compiled = true;
                facts.Diagnostic = null;
            }
        }
    }

    private static (FileSyntax Syntax, int Line)? Place(BytecodeModule module, FileSyntax?[] syntaxOf, Instruction instruction)
    {
        if (instruction.SourceIndex < 0 || instruction.SourceIndex >= syntaxOf.Length || syntaxOf[instruction.SourceIndex] is not { } file)
            return null;
        SourceText source = module.Sources[instruction.SourceIndex];
        int start = Math.Clamp(instruction.Span.Start, 0, source.Length);
        int line = source.GetPosition(start).Line;
        // Code the compiler appended to the entry (json.decode<T>'s decoders) lies past the file's own lines.
        return line > file.LineCount ? null : (file, line);
    }

    private static string? HostFunction(FletHost host, int id)
    {
        try
        {
            return host.GetFunction(id).QualifiedName;
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or KeyNotFoundException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>The source name of a method's runtime name (<c>add</c> of <c>add(2)</c> or <c>Cart.add</c>).</summary>
    internal static string MethodName(string runtimeName)
    {
        int parenthesis = runtimeName.IndexOf('(');
        string name = parenthesis >= 0 ? runtimeName[..parenthesis] : runtimeName;
        int dot = name.LastIndexOf('.');
        return dot >= 0 ? name[(dot + 1)..] : name;
    }

    // ───────────────────────────── includes ─────────────────────────────

    /// <summary>
    /// Where a project's dotted includes resolve from, as the compiler reads them (SourceModuleGraph): the manifest's
    /// <c>sources</c> folder, else the root (FROGLET_SPEC.md §15.1.3); the project's own package name, which its files
    /// may include themselves by; the packages it depends on, path dependencies included.
    /// </summary>
    private sealed class Layout
    {
        public required string SourceRoot { get; init; }

        public string? PackageName { get; init; }

        public FletInstalledPackageSet Packages { get; init; } = FletInstalledPackageSet.Empty;

        public static Layout Of(string root)
        {
            if (!FletProjectManifest.ExistsIn(root))
                return new Layout { SourceRoot = root };
            string path = FletProjectManifest.PathIn(root);
            FletProjectManifestResult read;
            try
            {
                read = FletProjectManifest.ParsePackageManifest(File.ReadAllText(path), path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return new Layout { SourceRoot = root };
            }
            if (read.Manifest is not { } manifest)
                return new Layout { SourceRoot = root };
            FletInstalledPackageSet? packages = null;
            try
            {
                packages = FletInstalledPackageSet.Load(manifest, new DiagnosticBag());
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // The packages are not installed, or the lock cannot be read: they resolve to nothing, as before.
            }
            return new Layout
            {
                SourceRoot = manifest.FullPathOf(manifest.SourcesFolder) ?? root,
                PackageName = manifest.Package.Name,
                Packages = packages ?? FletInstalledPackageSet.Empty,
            };
        }
    }

    /// <summary>The file of the module at <paramref name="stem"/> (a path without extension): <c>stem.flet</c>, else the
    /// component file <c>stem.fletx</c>, as the compiler prefers them; null when neither exists.</summary>
    private static string? ModuleFile(string stem)
    {
        foreach (string extension in new[] { ".flet", ".fletx" })
        {
            string full = Path.GetFullPath(stem + extension);
            if (File.Exists(full))
                return full;
        }
        return null;
    }

    private static FrogFactImport Resolve(FrogFactImport import, string root, FrogFactFile from, Func<string, FletHost> hostFor, Layout layout)
    {
        if (import.Module.Length == 0)
            return import;
        string? found = null;
        string fromFolder = Path.GetDirectoryName(Path.Combine(root, from.Path))!;
        if (import.Module.Contains('/') || import.Module.EndsWith(".flet", StringComparison.Ordinal))
        {
            // include "relative/path.flet"
            string candidate = Path.GetFullPath(Path.Combine(fromFolder, import.Module));
            found = File.Exists(candidate) ? Relative(root, candidate) : null;
            return import with { File = found };
        }
        string[] segments = import.Module.Split('.');
        string stem = Path.Combine(segments);
        // The project's own module (from its sources folder, then its root), then a sibling of the file.
        foreach (string folder in new[] { layout.SourceRoot, root, fromFolder }.Distinct(StringComparer.Ordinal))
        {
            if (ModuleFile(Path.Combine(folder, stem)) is { } full && Relative(root, full) is { } relative)
                return import with { File = relative };
        }
        // The project's own name, owner first: frogengine.heron's files include frogengine.heron.engine.graph.
        if (FletPackageNaming.IsQualified(layout.PackageName) && segments.Length >= 2 &&
            layout.PackageName == segments[0] + "." + segments[1] &&
            ModuleFile(FletInstalledPackageSet.ModuleBasePath(layout.SourceRoot, layout.PackageName!, segments.Skip(2))) is { } own &&
            Relative(root, own) is { } ownRelative)
            return import with { File = ownRelative };
        if (PackageFile(root, import.Module) is { } packaged)
            return import with { File = packaged };
        // A package the project depends on, wherever its folder is (a path dependency may lie outside the root).
        if (layout.Packages.TryResolveImport(segments, out FletInstalledPackage? package, out int consumed) && package is not null &&
            ModuleFile(FletInstalledPackageSet.ModuleBasePath(package.SourceDirectory, package.Name, segments.Skip(consumed))) is { } dependency)
        {
            return Relative(root, dependency) is { } inside ? import with { File = inside } : import with { Package = package.Name };
        }
        // Not a file: a module of the host (std.process), or nothing the project has.
        bool host = IsHostModule(hostFor(Path.Combine(root, from.Path)), import.Module);
        return import with { Host = host };
    }

    private static string? PackageFile(string root, string module)
    {
        string packages = Path.Combine(root, ".frog", "packages");
        if (!Directory.Exists(packages))
            return null;
        // The longest package name the module starts with: owner.name, then owner.name.sub → sub.flet inside it.
        foreach (string folder in Directory.EnumerateDirectories(packages).OrderByDescending(path => path.Length))
        {
            string package = Path.GetFileName(folder);
            string[]? rest = module == package ? []
                : module.StartsWith(package + ".", StringComparison.Ordinal) ? module[(package.Length + 1)..].Split('.')
                : null;
            if (rest is null)
                continue;
            // Under its sources folder and its short name (frogengine.ribbit.core.buffer → ribbit/core/buffer.flet),
            // then as packages were laid out before owners (core/buffer.flet, ribbit.flet).
            string modules = FrogPackageSources.Folder(folder);
            string[] stems =
            [
                FletInstalledPackageSet.ModuleBasePath(modules, package, rest),
                rest.Length == 0 ? Path.Combine(folder, package.Split('.')[^1]) : Path.Combine([folder, .. rest]),
                Path.Combine(folder, package),
            ];
            foreach (string stem in stems)
            {
                if (ModuleFile(stem) is { } found)
                    return Relative(root, found);
            }
        }
        return null;
    }

    /// <summary>Whether the host provides <paramref name="module"/>, looked up as the compiler looks up an include.</summary>
    private static bool IsHostModule(FletHost host, string module) => host.TryGetModuleInfo(module, out _);

    // ───────────────────────────── names and paths ─────────────────────────────

    /// <summary>The module name a project file is included by: <c>shop/price.flet</c> → <c>shop.price</c>.</summary>
    internal static string ModuleName(string relative) => ModuleName(null, relative, null);

    /// <summary>
    /// The module name a file is included by: <c>shop/price.flet</c> → <c>shop.price</c>; under the project's sources
    /// folder, from it (<c>src/model/tree.fletx</c> → <c>model.tree</c>); in an installed package, from its sources
    /// folder and its short name (<c>.frog/packages/frogengine.ribbit/ribbit/core/buffer.flet</c> →
    /// <c>frogengine.ribbit.core.buffer</c>).
    /// </summary>
    internal static string ModuleName(string? root, string relative, string? sourceRoot)
    {
        string path = relative.EndsWith(".fletx", StringComparison.Ordinal) ? relative[..^6]
            : relative.EndsWith(".flet", StringComparison.Ordinal) ? relative[..^5] : relative;
        if (PackageOf(relative) is { } package)
        {
            string prefix = ".frog/packages/" + package + "/";
            string inside = path[prefix.Length..];
            if (root is not null &&
                Relative(FrogPackageSources.Folder(Path.Combine(root, ".frog", "packages", package)), Path.Combine(root, path)) is { } underSources)
                inside = underSources;
            string shortName = FletPackageNaming.ShortName(package);
            if (inside.StartsWith(shortName + "/", StringComparison.Ordinal))
                inside = inside[(shortName.Length + 1)..];
            return inside == shortName || inside == package ? package : package + "." + inside.Replace('/', '.');
        }
        if (root is not null && sourceRoot is not null && Relative(sourceRoot, Path.Combine(root, path)) is { } fromSources)
            return fromSources.Replace('/', '.');
        return path.Replace('/', '.');
    }

    /// <summary>The installed package a relative path lies in, or null.</summary>
    internal static string? PackageOf(string relative)
    {
        const string prefix = ".frog/packages/";
        if (!relative.StartsWith(prefix, StringComparison.Ordinal))
            return null;
        int slash = relative.IndexOf('/', prefix.Length);
        return slash < 0 ? null : relative[prefix.Length..slash];
    }

    /// <summary>The path of <paramref name="full"/> under <paramref name="root"/> with <c>/</c>, or null outside it.</summary>
    public static string? Relative(string root, string full)
    {
        string relative = Path.GetRelativePath(root, full);
        // ".." alone or as the first segment is outside; "..notes.flet" is a file of the root. GetRelativePath
        // separates with DirectorySeparatorChar.
        if (relative is "." or ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relative))
            return null;
        return relative.Replace('\\', '/');
    }

    // A source the compiler made up (`<entry>`) never ends with ".flet" or ".fletx".
    private static bool IsFile(string path) =>
        (path.EndsWith(".flet", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".fletx", StringComparison.OrdinalIgnoreCase)) &&
        File.Exists(path);

    private static void Optional(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
            writer.WriteString(name, value);
    }

    // ───────────────────────────── syntax ─────────────────────────────

    /// <summary>Each file parsed once.</summary>
    private sealed class SyntaxCache(string root)
    {
        private readonly Dictionary<string, FileSyntax?> _files = new(StringComparer.Ordinal);

        public FileSyntax? Get(string full, string? text = null)
        {
            if (_files.TryGetValue(full, out FileSyntax? cached))
                return cached;
            FileSyntax? parsed = null;
            string? relative = Relative(root, full) ?? full.Replace('\\', '/');
            try
            {
                text ??= File.ReadAllText(full, Encoding.UTF8);
                parsed = new FileSyntax(SyntaxTree.Parse(text, full), relative);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                parsed = null;
            }
            _files[full] = parsed;
            return parsed;
        }
    }

    /// <summary>A file's declarations with their line ranges, its includes and its opening comment.</summary>
    private sealed class FileSyntax
    {
        private readonly string _relative;

        public FileSyntax(SyntaxTree tree, string relative)
        {
            _relative = relative;
            Text = tree.Text;
            LineCount = Text.LineCount;
            ModuleDoc = OpeningDoc(Text);
            foreach (StatementSyntax statement in tree.Root.Statements)
                Read(statement, container: null, exported: false);
        }

        public SourceText Text { get; }

        public int LineCount { get; }

        public string? ModuleDoc { get; }

        public List<FrogFactDeclaration> Declarations { get; } = [];

        public List<FrogFactImport> Imports { get; } = [];

        /// <summary>The innermost declaration whose lines hold <paramref name="line"/>, else the file's top level.</summary>
        public string Owner(int line)
        {
            FrogFactDeclaration? best = null;
            foreach (FrogFactDeclaration declaration in Declarations)
            {
                if (line < declaration.Line || line > declaration.EndLine)
                    continue;
                // On a tie (a type and its member on one line) the later, nested one wins.
                if (best is null || declaration.EndLine - declaration.Line <= best.EndLine - best.Line)
                    best = declaration;
            }
            return best?.Id ?? _relative + "#";
        }

        private void Read(StatementSyntax statement, string? container, bool exported)
        {
            switch (statement)
            {
                case ExportDeclarationSyntax export:
                    Read(export.Declaration, container, exported: true);
                    break;
                case IncludeDeclarationSyntax include:
                    Imports.Add(new FrogFactImport(include.ModuleQualifiedName, include.Alias?.Text, LineOf(include.Span.Start), null, false));
                    break;
                case FunctionDeclarationSyntax function:
                {
                    string kind = function.IsExtern ? "extern" : container is null ? "function" : "method";
                    FrogFactDeclaration declaration = Add(statement, kind, function.Identifier.Text, container, exported,
                        Header(statement.Span.Start, function.Body?.Span.Start ?? statement.Span.End));
                    // The parser gives the members of `extern "lib" { … }` as extern functions of their own, each with
                    // its library; the symbol is the `as` literal, else the name.
                    if (function.IsExtern)
                    {
                        declaration.ExternLibrary = function.ExternLibraryName;
                        declaration.ExternSymbol = function.ExternSymbolName;
                    }
                    break;
                }
                case ClassDeclarationSyntax type:
                    Add(statement, "class", type.Identifier.Text, container, exported, Header(statement.Span.Start, type.OpenBraceToken.Span.Start));
                    foreach (StatementSyntax member in type.Members)
                        Read(member, type.Identifier.Text, exported);
                    break;
                case InterfaceDeclarationSyntax type:
                    Add(statement, "interface", type.Identifier.Text, container, exported, Header(statement.Span.Start, type.OpenBraceToken.Span.Start));
                    foreach (StatementSyntax member in type.Members)
                        Read(member, type.Identifier.Text, exported);
                    break;
                case RecordDeclarationSyntax record:
                    Add(statement, "record", record.Identifier.Text, container, exported, Header(statement.Span.Start, record.OpenBrace.Span.Start));
                    break;
                case EnumDeclarationSyntax enumeration:
                    Add(statement, "enum", enumeration.Identifier.Text, container, exported, Header(statement.Span.Start, enumeration.OpenBrace.Span.Start));
                    break;
                case NewtypeDeclarationSyntax newtype:
                    Add(statement, "type", newtype.Identifier.Text, container, exported, Header(statement.Span.Start, statement.Span.End));
                    break;
            }
        }

        private FrogFactDeclaration Add(StatementSyntax statement, string kind, string name, string? container, bool exported, string signature)
        {
            string id = _relative + "#" + (container is null ? name : container + "." + name);
            int line = LineOf(statement.Span.Start);
            int end = Math.Max(line, LineOf(Math.Max(statement.Span.Start, statement.Span.End - 1)));
            // The span of an exported declaration starts after its `export`: the signature shows it as written.
            if (exported && container is null && !signature.StartsWith("export ", StringComparison.Ordinal))
                signature = "export " + signature;
            FrogFactDeclaration declaration = new(id, kind, name, container, line, end, signature, DocAbove(line), exported);
            // Overloads share an id: the first one stands for all.
            if (Declarations.All(existing => existing.Id != id))
                Declarations.Add(declaration);
            return Declarations.First(existing => existing.Id == id);
        }

        private int LineOf(int position) => Text.GetPosition(Math.Clamp(position, 0, Text.Length)).Line;

        private string Header(int start, int end) =>
            OneLine(Text.GetText(TextSpan.FromBounds(start, Math.Clamp(end, start, Text.Length))));

        /// <summary>The <c>///</c> lines directly above <paramref name="line"/> (from 1).</summary>
        private string? DocAbove(int line)
        {
            List<string> lines = [];
            for (int index = line - 2; index >= 0; index--)
            {
                string content = LineText(Text, index).Trim();
                if (!content.StartsWith("///", StringComparison.Ordinal))
                    break;
                lines.Add(StripOne(content[3..]));
            }
            if (lines.Count == 0)
                return null;
            lines.Reverse();
            return string.Join('\n', lines);
        }

        private static string? OpeningDoc(SourceText text)
        {
            List<string> lines = [];
            int index = 0;
            for (; index < text.LineCount; index++)
            {
                string content = LineText(text, index).Trim();
                if (!content.StartsWith("///", StringComparison.Ordinal))
                    break;
                lines.Add(StripOne(content[3..]));
            }
            // A blank line or the end of the file closes it; a declaration right below takes it as its own doc.
            if (lines.Count == 0 || index < text.LineCount && LineText(text, index).Trim().Length != 0)
                return null;
            return string.Join('\n', lines);
        }

        private static string StripOne(string line) => line.StartsWith(' ') ? line[1..] : line;

        private static string LineText(SourceText text, int index) =>
            text.GetText(TextSpan.FromBounds(text.GetLineStart(index), text.GetLineEnd(index)));

        private static string OneLine(string text)
        {
            StringBuilder builder = new(text.Length);
            bool space = false;
            foreach (char character in text)
            {
                if (char.IsWhiteSpace(character))
                {
                    space = builder.Length > 0;
                    continue;
                }
                if (space)
                    builder.Append(' ');
                space = false;
                builder.Append(character);
            }
            string result = builder.ToString();
            return result.Length > 500 ? result[..500] + "…" : result;
        }
    }
}
