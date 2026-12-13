using System.Security.Cryptography;
using System.Text;
using Froglet.Text;

namespace Froglet.Workbench;

/// <summary>
/// Everything frog and the language server need from one source file (§4): tokens, syntax tree, bindings, the
/// generated Froglet and its source map, the diagnostics of every stage in source coordinates.
/// </summary>
public sealed class LoweredDocument
{
    public required LanguageDeclaration Language { get; init; }

    public required SourceText Source { get; init; }

    public required IReadOnlyList<WorkbenchToken> Tokens { get; init; }

    /// <summary>Skipped tokens that have a semantic type (comments).</summary>
    public required IReadOnlyList<WorkbenchToken> Trivia { get; init; }

    /// <summary>Null when the text does not match the grammar beyond recovery.</summary>
    public CstNode? Root { get; init; }

    /// <summary>The terminals the parser tried at each token index.</summary>
    public required IReadOnlyList<IReadOnlyList<ExpectedTerminal>> Tried { get; init; }

    public IReadOnlyList<WorkbenchDefinition> Definitions { get; init; } = [];

    public IReadOnlyList<WorkbenchReference> References { get; init; } = [];

    public IReadOnlyDictionary<CstNode, WorkbenchScope> Scopes { get; init; } =
        new Dictionary<CstNode, WorkbenchScope>(ReferenceEqualityComparer.Instance);

    /// <summary>The generated Froglet: null when the file could not be parsed or the lowering failed.</summary>
    public string? Froglet { get; init; }

    public FletSourceMap? Map { get; init; }

    /// <summary>Structured constant exports alongside the plain source exports of a data module.</summary>
    public IReadOnlyList<Hosting.FletConstantExport> DataObjects { get; init; } = [];

    /// <summary>The path the generated module is compiled under: beside the language's runtime, under <c>.lowered</c>.</summary>
    public required string GeneratedPath { get; init; }

    public required IReadOnlyList<WorkbenchDiagnostic> Diagnostics { get; init; }

    /// <summary>True when no stage reported anything: the generated module is the whole truth about the file.</summary>
    public bool IsClean => Diagnostics.Count == 0 && Froglet is not null;
}

/// <summary>
/// Lowers a source file of a declared language: lexing, parsing, binding, lowering (§4). Pure: the same declaration
/// and text give the same document.
/// </summary>
/// <example>
/// <code>
/// LoweredDocument lowered = WorkbenchEngine.Lower(dialogue, SourceText.From(text, "tavern.dlg"));
/// Console.WriteLine(lowered.Froglet);   // what `frog lower tavern.dlg` prints
/// </code>
/// </example>
public static class WorkbenchEngine
{
    /// <summary>The generated text is capped at this many times the source, and at least <see cref="MinimumOutputCap"/>.</summary>
    public const int OutputFactor = 16;

    public const int MinimumOutputCap = 1024 * 1024;

    public static LoweredDocument Lower(LanguageDeclaration language, SourceText source) =>
        Lower(language, source, new Extensions.FletFreshNames(source));

    internal static LoweredDocument Lower(LanguageDeclaration language, SourceText source, Extensions.FletFreshNames names)
    {
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(source);
        if (language.DataFormat is { } format)
            return DataLowering.Lower(language, source, format);
        List<WorkbenchDiagnostic> diagnostics = [];
        (IReadOnlyList<WorkbenchToken> tokens, IReadOnlyList<WorkbenchToken> trivia) = WorkbenchLexer.Lex(language, source, diagnostics);
        (CstNode? root, IReadOnlyList<IReadOnlyList<ExpectedTerminal>> tried) = WorkbenchParser.Parse(language, tokens, diagnostics);
        string generatedPath = GeneratedPathFor(language, source.FilePath);
        if (root is null)
        {
            return new LoweredDocument
            {
                Language = language,
                Source = source,
                Tokens = tokens,
                Trivia = trivia,
                Tried = tried,
                GeneratedPath = generatedPath,
                Diagnostics = diagnostics,
            };
        }

        (IReadOnlyList<WorkbenchDefinition> definitions, IReadOnlyList<WorkbenchReference> references,
            IReadOnlyDictionary<CstNode, WorkbenchScope> scopes) = WorkbenchBinder.Bind(language, source, root, tokens, diagnostics);

        string fileName = Path.GetFileNameWithoutExtension(source.FilePath.Trim('<', '>'));
        string? runtimeInclude = language.RuntimePath is null
            ? null
            : "../" + Path.GetRelativePath(language.Folder, language.RuntimePath).Replace('\\', '/');
        // The cap is spent as the lowering writes, so a runaway template stops early instead of filling memory.
        int cap = (int)Math.Min(int.MaxValue / 2, Math.Max(MinimumOutputCap, (long)source.Length * OutputFactor));
        WorkbenchLowerer lowerer = new(language, tokens, diagnostics, fileName, runtimeInclude, cap, names);
        string? froglet = null;
        FletSourceMap? map = null;
        if (lowerer.Lower(root) is ({ } text, { } segments))
        {
            froglet = text;
            map = new FletSourceMap(generatedPath, source, segments);
        }

        return new LoweredDocument
        {
            Language = language,
            Source = source,
            Tokens = tokens,
            Trivia = trivia,
            Root = root,
            Tried = tried,
            Definitions = definitions,
            References = references,
            Scopes = scopes,
            Froglet = froglet,
            Map = map,
            GeneratedPath = generatedPath,
            Diagnostics = diagnostics,
        };
    }

    /// <summary>
    /// <c>&lt;language folder&gt;/.lowered/&lt;file name&gt;.&lt;hash of its full path&gt;.flet</c>: beside the runtime, so that the
    /// generated module includes it by a relative path; the hash keeps two files of one name apart. Nothing is
    /// written there: the path only names the module.
    /// </summary>
    public static string GeneratedPathFor(LanguageDeclaration language, string sourcePath)
    {
        string full = sourcePath.StartsWith('<') ? sourcePath : Path.GetFullPath(sourcePath);
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..8];
        string name = Path.GetFileName(sourcePath.Trim('<', '>'));
        return Path.Combine(language.Folder, ".lowered", $"{name}.{hash}.flet");
    }
}
