using System.Text.RegularExpressions;

namespace Froglet.Workbench;

/// <summary>
/// A language read from its <c>.fgram</c> file (Docs/DESIGN-LANG-WORKBENCH.md §3): tokens and modes, rules with their
/// binding and node annotations, recovery points, lowering templates. Immutable once read and checked.
/// </summary>
public sealed class LanguageDeclaration
{
    /// <summary>The mode lexing starts in.</summary>
    public const string DefaultMode = "default";

    public required string Id { get; init; }

    internal string? DataFormat { get; init; }
    public bool Embedded { get; init; }
    public bool Module { get; init; } = true;

    public string Version { get; init; } = "0.0.0";

    /// <summary>The rule a whole file must match.</summary>
    public required string Start { get; init; }

    /// <summary>The folder of the declaration (its language.json and .fgram).</summary>
    public required string Folder { get; init; }

    /// <summary>The absolute path of the Froglet runtime module the templates include, if any.</summary>
    public string? RuntimePath { get; init; }

    /// <summary>The file extensions the language claims, dot included.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];

    public required IReadOnlyDictionary<string, ModeDeclaration> Modes { get; init; }

    public required IReadOnlyDictionary<string, RuleDeclaration> Rules { get; init; }

    /// <summary><c>recover Rule until TOKEN</c>, by rule name.</summary>
    public required IReadOnlyDictionary<string, string> Recovers { get; init; }

    /// <summary>The lowering templates, by rule or token name.</summary>
    public required IReadOnlyDictionary<string, Template> Lowerings { get; init; }

    /// <summary>Every token declared, in every mode, by name (the first declaration of a name wins).</summary>
    public IReadOnlyDictionary<string, TokenDeclaration> TokensByName { get; init; } =
        new Dictionary<string, TokenDeclaration>(StringComparer.Ordinal);

    /// <summary>The texts of the literal tokens and keywords of every mode.</summary>
    public IReadOnlySet<string> LiteralTexts { get; init; } = new HashSet<string>(StringComparer.Ordinal);
}

/// <summary>A lexer mode: the tokens it can read.</summary>
public sealed record ModeDeclaration(string Name, IReadOnlyList<TokenDeclaration> Tokens);

/// <summary>What happens to the mode stack after a token.</summary>
public enum ModeAction
{
    None,
    Push,
    Pop,
    PushFroglet,
}

/// <summary>A token of a mode: a literal text or a linear regular expression.</summary>
public sealed class TokenDeclaration
{
    public required string Name { get; init; }

    public string? Literal { get; init; }

    /// <summary>Compiled with <see cref="RegexOptions.NonBacktracking"/>, anchored at the start.</summary>
    public Regex? Pattern { get; init; }

    public bool Skip { get; init; }

    public bool IsKeyword { get; init; }

    /// <summary>The semantic-token type (<c>as keyword</c>).</summary>
    public string? SemanticType { get; init; }

    /// <summary>Optional editor completion vocabulary for this token. Does not affect matching or lowering.</summary>
    public string? CompletionLanguage { get; init; }

    public ModeAction Action { get; init; }

    /// <summary>The mode pushed (<see cref="ModeAction.Push"/>) or the Froglet entry (<see cref="ModeAction.PushFroglet"/>).</summary>
    public string? Target { get; init; }

    /// <summary>For <see cref="ModeAction.PushFroglet"/>: the text that closes the Froglet at nesting depth zero.</summary>
    public string? Until { get; init; }
}

/// <summary>A rule: its PEG expression and its annotations.</summary>
public sealed record RuleDeclaration(string Name, Expression Body, IReadOnlyList<Annotation> Annotations, int Line);

/// <summary>A PEG expression.</summary>
public abstract record Expression;

public sealed record SequenceExpression(IReadOnlyList<Expression> Items) : Expression;

public sealed record ChoiceExpression(IReadOnlyList<Expression> Alternatives) : Expression;

/// <summary><c>e*</c> (0, unbounded), <c>e+</c> (1, unbounded), <c>e?</c> (0, 1).</summary>
public sealed record RepeatExpression(Expression Item, int Minimum, bool Unbounded) : Expression;

/// <summary><c>&amp;e</c> (Positive) or <c>!e</c>.</summary>
public sealed record LookaheadExpression(Expression Item, bool Positive) : Expression;

public sealed record LabeledExpression(string Label, Expression Item) : Expression;

/// <summary>A rule, a token by name, <c>froglet.expression</c> and the like, or <c>EOF</c>.</summary>
public sealed record ReferenceExpression(string Name) : Expression;

/// <summary>A quoted literal: any token whose text is this text.</summary>
public sealed record LiteralExpression(string Text) : Expression;

/// <summary>An annotation after a rule.</summary>
public abstract record Annotation;

/// <summary><c>@scope(name)</c>: the node opens a scope.</summary>
public sealed record ScopeAnnotation(string Name) : Annotation;

/// <summary><c>@define(kind, label, in: scope, unique, export)</c>.</summary>
public sealed record DefineAnnotation(string Kind, string Label, string? InScope, bool Unique, bool Export) : Annotation;

/// <summary><c>@ref(kind, label)</c>.</summary>
public sealed record RefAnnotation(string Kind, string Label) : Annotation;

/// <summary><c>@node(outline: label, symbol: kind, detail: label, fold)</c>.</summary>
public sealed record NodeAnnotation(string? Outline, string? Symbol, string? Detail, bool Fold) : Annotation;

/// <summary>A lowering template: text and splices (§3.6).</summary>
public sealed record Template(string Owner, IReadOnlyList<TemplatePart> Parts);

public abstract record TemplatePart;

public sealed record TextPart(string Text) : TemplatePart;

/// <summary>
/// <c>{path}</c>, <c>{path:pascal}</c>, <c>{escape(path)}</c>, <c>{path: Type}</c>. A path starting with a rule name
/// reads from the nearest ancestor of that rule; <c>file.name</c> and <c>runtime</c> are the file's base name and the
/// runtime's include path.
/// </summary>
public sealed record SplicePart(IReadOnlyList<string> Path, IReadOnlyList<string> Transforms, string? Type) : TemplatePart;

/// <summary><c>{each path sep "…" or "…"}</c>.</summary>
public sealed record EachPart(IReadOnlyList<string> Path, string Separator, string? Empty) : TemplatePart;
