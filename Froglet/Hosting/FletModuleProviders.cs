using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Text;

namespace Froglet.Hosting;

/// <summary>
/// Turns a non-Froglet source file into a typed constant module, for <c>include "path.ext" as alias</c>.
/// </summary>
/// <remarks>
/// Registered explicitly with <see cref="FletHostBuilder.AddSourceModuleProvider"/>. Froglet knows nothing about
/// the file format: a provider claims file extensions and answers with either diagnostics or a
/// <see cref="FletConstantModule"/>. The provider must be deterministic and side-effect free; the compiler may
/// call it again for every compilation (the language server does so on each keystroke).
/// </remarks>
public interface IFletSourceModuleProvider
{
    /// <summary>The claimed extensions, including the dot (for example <c>.fstyl</c>).</summary>
    IReadOnlyList<string> Extensions { get; }

    FletSourceModuleResult Load(FletSourceModuleRequest request);
}

/// <summary>What a source module provider receives.</summary>
/// <param name="FilePath">The absolute path of the included file.</param>
/// <param name="Text">The file contents.</param>
/// <param name="ProjectDirectory">The manifest directory, when the compilation has a project.</param>
public sealed record FletSourceModuleRequest(string FilePath, string Text, string? ProjectDirectory);

/// <summary>The outcome of <see cref="IFletSourceModuleProvider.Load"/>.</summary>
public sealed class FletSourceModuleResult
{
    private FletSourceModuleResult(FletConstantModule? module, IReadOnlyList<FletProviderDiagnostic> diagnostics)
    {
        Module = module;
        Diagnostics = diagnostics;
    }

    public FletConstantModule? Module { get; }

    /// <summary>
    /// The Froglet source the file stands for, when the provider answers with a module of functions and types
    /// rather than constants (<see cref="SuccessSource"/>): a style sheet whose styles are typed functions.
    /// </summary>
    public string? Source { get; private init; }

    /// <summary>True when <see cref="Source"/> is a module of styles: <c>alias.name</c> reads a style that needs no argument.</summary>
    public bool IsStyleModule { get; private init; }

    /// <summary>What a build writes beside the page for this file: a style sheet's CSS, or null.</summary>
    public string? StyleSheet { get; private init; }

    /// <summary>
    /// The file as Froglet source, compiled as a module of its own and reached through the include's alias.
    /// </summary>
    /// <param name="source">The module's source: its exports are the alias's members.</param>
    /// <param name="styleSheet">The CSS a build writes for the file, when it is a style sheet.</param>
    /// <param name="isStyleModule">Whether a function that needs no argument reads as a value (<c>s.card</c>).</param>
    public static FletSourceModuleResult SuccessSource(string source, string? styleSheet = null, bool isStyleModule = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new FletSourceModuleResult(null, Array.Empty<FletProviderDiagnostic>())
        {
            Source = source,
            StyleSheet = styleSheet,
            IsStyleModule = isStyleModule
        };
    }

    /// <summary>Errors; spans are relative to the included file unless a diagnostic names another file.</summary>
    public IReadOnlyList<FletProviderDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Where each part of <see cref="Source"/> comes from in the included file (a language workbench's lowering,
    /// Docs/DESIGN-LANG-WORKBENCH.md §4). The module is compiled under <see cref="FletSourceMap.GeneratedPath"/>,
    /// and its diagnostics are reported in the included file.
    /// </summary>
    public FletSourceMap? SourceMap { get; private init; }

    /// <summary>
    /// The folder whose code <see cref="Source"/> is (a language's folder, when a language workbench lowered the
    /// file), or null. The module and everything it includes must stay inside it, and they are held to the
    /// capabilities of the installed package that holds the folder, or to none (DESIGN-LANG-WORKBENCH.md §7.2): a
    /// language reaches nothing its package was not granted, whoever includes its files.
    /// </summary>
    public string? OwnerDirectory { get; private init; }

    /// <summary>The same result with a source map for its <see cref="Source"/>, and the folder its code belongs to.</summary>
    /// <example>
    /// <code>
    /// return FletSourceModuleResult.SuccessSource(lowered.Froglet).WithSourceMap(lowered.Map, languageFolder);
    /// </code>
    /// </example>
    public FletSourceModuleResult WithSourceMap(FletSourceMap sourceMap, string? ownerDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(sourceMap);
        if (Source is null)
            throw new InvalidOperationException("Only a result with Froglet source has a source map.");
        return new FletSourceModuleResult(Module, Diagnostics)
        {
            Source = Source,
            StyleSheet = StyleSheet,
            IsStyleModule = IsStyleModule,
            SourceMap = sourceMap,
            OwnerDirectory = ownerDirectory is null ? null : Path.GetFullPath(ownerDirectory),
        };
    }

    public static FletSourceModuleResult Success(FletConstantModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return new FletSourceModuleResult(module, Array.Empty<FletProviderDiagnostic>());
    }

    public static FletSourceModuleResult Failure(IEnumerable<FletProviderDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        FletProviderDiagnostic[] copy = diagnostics.ToArray();
        if (copy.Length == 0)
            throw new ArgumentException("A failed source module needs at least one diagnostic.", nameof(diagnostics));
        return new FletSourceModuleResult(null, copy);
    }
}

/// <summary>
/// Generates a Froglet source module (text) from the project, under a virtual module name such as
/// <c>routes</c>; <c>include routes</c> and <c>import routes.home</c> then treat it like a <c>.flet</c> file.
/// </summary>
/// <remarks>
/// <see cref="GetInputs"/> must be cheap: it describes what the generated text depends on, and the host only
/// calls <see cref="Generate"/> again when the returned <see cref="FletGeneratedModuleInputs.ContentHash"/>
/// changes. Tools (the language server) can use the same inputs to decide when to re-analyse.
/// </remarks>
public interface IFletGeneratedModuleProvider
{
    /// <summary>The qualified Froglet module name (for example <c>routes</c> or <c>app.routes</c>).</summary>
    string ModuleName { get; }

    FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context);

    FletGeneratedModuleResult Generate(FletGeneratedModuleContext context);
}

/// <summary>The project a generated module is requested for.</summary>
/// <param name="ProjectDirectory">The manifest directory, when a manifest was found.</param>
/// <param name="SourceRoot">The folder source modules resolve from: the manifest's <c>sources</c> folder, else the entry file's directory.</param>
/// <param name="Manifest">The project manifest, when one was found.</param>
public sealed record FletGeneratedModuleContext(
    string? ProjectDirectory,
    string? SourceRoot,
    FletProjectManifest? Manifest)
{
    /// <summary>The directory generated inputs are relative to: the project, else the source root.</summary>
    public string? RootDirectory => ProjectDirectory ?? SourceRoot;
}

/// <summary>What a generated module depends on: path patterns and a hash of their current content.</summary>
public sealed class FletGeneratedModuleInputs
{
    public FletGeneratedModuleInputs(IEnumerable<string> patterns, string contentHash)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        ArgumentNullException.ThrowIfNull(contentHash);
        Patterns = patterns.ToArray();
        ContentHash = contentHash;
    }

    /// <summary>Root-relative paths or globs (<c>*</c>, <c>?</c>, <c>**</c>, forward slashes).</summary>
    public IReadOnlyList<string> Patterns { get; }

    /// <summary>Changes whenever the generated text may change.</summary>
    public string ContentHash { get; }

    /// <summary>
    /// Builds inputs from files under <paramref name="rootDirectory"/> matching <paramref name="patterns"/>,
    /// hashing their sorted relative paths and contents (SHA-256, hex).
    /// </summary>
    public static FletGeneratedModuleInputs FromFiles(string? rootDirectory, IEnumerable<string> patterns)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        string[] patternList = patterns.ToArray();
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string pattern in patternList)
            hash.AppendData(Encoding.UTF8.GetBytes("pattern:" + pattern + "\n"));

        foreach (string relativePath in MatchFiles(rootDirectory, patternList))
        {
            hash.AppendData(Encoding.UTF8.GetBytes("file:" + relativePath + "\n"));
            hash.AppendData(File.ReadAllBytes(Path.Combine(rootDirectory!, relativePath)));
            hash.AppendData("\n"u8);
        }

        return new FletGeneratedModuleInputs(patternList, Convert.ToHexString(hash.GetHashAndReset()));
    }

    /// <summary>Lists root-relative file paths (forward slashes, ordinal order) matching the patterns.</summary>
    public static IReadOnlyList<string> MatchFiles(string? rootDirectory, IEnumerable<string> patterns)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        if (rootDirectory is null || !Directory.Exists(rootDirectory))
            return Array.Empty<string>();

        Regex[] matchers = patterns.Select(GlobToRegex).ToArray();
        return Directory.EnumerateFiles(rootDirectory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(rootDirectory, path).Replace('\\', '/'))
            .Where(relative => matchers.Any(matcher => matcher.IsMatch(relative)))
            .OrderBy(relative => relative, StringComparer.Ordinal)
            .ToArray();
    }

    private static Regex GlobToRegex(string pattern)
    {
        StringBuilder builder = new("^");
        string normalized = pattern.Replace('\\', '/').TrimStart('/');
        for (int index = 0; index < normalized.Length; index++)
        {
            char current = normalized[index];
            if (current == '*' && index + 1 < normalized.Length && normalized[index + 1] == '*')
            {
                bool slashFollows = index + 2 < normalized.Length && normalized[index + 2] == '/';
                builder.Append(slashFollows ? "(?:.*/)?" : ".*");
                index += slashFollows ? 2 : 1;
            }
            else if (current == '*')
            {
                builder.Append("[^/]*");
            }
            else if (current == '?')
            {
                builder.Append("[^/]");
            }
            else
            {
                builder.Append(Regex.Escape(current.ToString()));
            }
        }
        builder.Append('$');
        return new Regex(builder.ToString(), RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    }
}

/// <summary>The outcome of <see cref="IFletGeneratedModuleProvider.Generate"/>.</summary>
public sealed class FletGeneratedModuleResult
{
    private FletGeneratedModuleResult(
        string? source,
        string? virtualPath,
        IReadOnlyList<FletProviderDiagnostic> diagnostics)
    {
        Source = source;
        VirtualPath = virtualPath;
        Diagnostics = diagnostics;
    }

    /// <summary>The generated Froglet source text.</summary>
    public string? Source { get; }

    /// <summary>
    /// The path diagnostics in the generated text are reported against; defaults to
    /// <c>&lt;generated:module.name&gt;</c>.
    /// </summary>
    public string? VirtualPath { get; }

    /// <summary>
    /// Errors; a diagnostic without a file path is reported against the generated text, or against the
    /// requesting declaration when there is no text.
    /// </summary>
    public IReadOnlyList<FletProviderDiagnostic> Diagnostics { get; }

    public static FletGeneratedModuleResult Success(string source, string? virtualPath = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new FletGeneratedModuleResult(source, virtualPath, Array.Empty<FletProviderDiagnostic>());
    }

    public static FletGeneratedModuleResult Failure(IEnumerable<FletProviderDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        FletProviderDiagnostic[] copy = diagnostics.ToArray();
        if (copy.Length == 0)
            throw new ArgumentException("A failed generated module needs at least one diagnostic.", nameof(diagnostics));
        return new FletGeneratedModuleResult(null, null, copy);
    }
}

/// <summary>A provider-backed module a compilation depended on, for tools that cache analyses.</summary>
/// <param name="ModuleName">The virtual module name, or the include path for a source module provider.</param>
/// <param name="FilePath">The included file, or the virtual path of generated text.</param>
/// <param name="IsGenerated">True for <see cref="IFletGeneratedModuleProvider"/> modules.</param>
/// <param name="Inputs">The invalidation inputs of a generated module.</param>
public sealed record FletProviderModuleInfo(
    string ModuleName,
    string FilePath,
    bool IsGenerated,
    FletGeneratedModuleInputs? Inputs)
{
    /// <summary>The CSS a build writes beside the page for this file (a style sheet's), or null.</summary>
    public string? StyleSheet { get; init; }
}
