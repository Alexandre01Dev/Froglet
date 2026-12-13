
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Text;

namespace Froglet.Workbench;

/// <summary>A problem in a <c>.fgram</c> file, at a 1-based line and column.</summary>
public sealed record FgramProblem(int Line, int Column, string Message)
{
    public override string ToString() => $"{Line}:{Column}: {Message}";
}

/// <summary>A declaration refused as a whole, with every problem found.</summary>
public sealed class FgramException(string path, IReadOnlyList<FgramProblem> problems)
    : Exception($"{path}: {string.Join("; ", problems)}")
{
    public string Path { get; } = path;

    public IReadOnlyList<FgramProblem> Problems { get; } = problems;
}

/// <summary>
/// Reads a <c>.fgram</c> file (Docs/DESIGN-LANG-WORKBENCH.md §3) into a <see cref="LanguageDeclaration"/>, and refuses
/// what a declaration may not hold: an unknown block or key, a pattern that would need backtracking, left recursion,
/// a repetition of something that can match nothing, a name nothing declares, more than the caps allow.
/// </summary>
/// <example>
/// <code>
/// LanguageDeclaration dialogue = FgramReader.Read(File.ReadAllText(path), path, folder, [".dlg"]);
/// </code>
/// </example>
public static class FgramReader
{
    public const int MaximumBytes = 512 * 1024;
    public const int MaximumTokens = 256;
    public const int MaximumRules = 256;
    public const int MaximumModes = 64;
    public const int MaximumPatternLength = 256;

    /// <summary>Groups, labels and lookaheads nest at most this deep in one rule.</summary>
    public const int MaximumNesting = 64;

    /// <summary>One element takes at most this many suffixes (<c>* + ?</c>).</summary>
    public const int MaximumSuffixes = 2;

    public const int MaximumAnnotationArguments = 16;

    /// <summary>A refused declaration lists at most this many problems.</summary>
    public const int MaximumProblems = 100;

    private static readonly HashSet<string> FrogletEntries = new(StringComparer.Ordinal)
    {
        "expression", "type", "parameters", "statements", "block",
    };

    public static LanguageDeclaration Read(string text, string path, string folder, IReadOnlyList<string> extensions) =>
        ReadCore(text, path, folder, extensions, null);

    /// <summary>Collect exact, editable ranges without re-lexing the declaration in a visual editor.</summary>
    public static LanguageDeclaration Read(string text, string path, string folder, IReadOnlyList<string> extensions,
        out FgramSourceIndex index)
    {
        index = new();
        return ReadCore(text, path, folder, extensions, index);
    }

    private static LanguageDeclaration ReadCore(string text, string path, string folder,
        IReadOnlyList<string> extensions, FgramSourceIndex? index)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Encoding.UTF8.GetByteCount(text) > MaximumBytes)
            throw new FgramException(path, [new FgramProblem(1, 1, $"the declaration is larger than {MaximumBytes} bytes")]);
        return new Reader(text, path, folder, extensions, index).ReadAll();
    }

    private sealed class Reader(string text, string path, string folder, IReadOnlyList<string> extensions, FgramSourceIndex? index)
    {
        private readonly List<FgramProblem> _problems = [];
        private readonly Dictionary<string, List<TokenDeclaration>> _modes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, RuleDeclaration> _rules = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _recovers = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (int Line, string Until)> _recoverLines = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Template> _lowerings = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _lowerLines = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _modeLines = new(StringComparer.Ordinal);
        private readonly List<(int Line, string Mode)> _pushes = [];
        private string? _id;
        private string _version = "0.0.0";
        private bool _embedded, _module;
        private string? _start;
        private string? _runtime;
        private int _position;
        private int _nesting;
        private int[]? _lineStarts;
        private HashSet<string>? _nullableRules;

        public LanguageDeclaration ReadAll()
        {
            try
            {
                ReadBlocks();
            }
            catch (SyntaxStop)
            {
                // The problem is recorded; the rest of the file cannot be read reliably.
            }
            if (_problems.Count == 0)
                Check();
            if (_problems.Count > 0)
                throw new FgramException(path, _problems);

            Dictionary<string, TokenDeclaration> byName = new(StringComparer.Ordinal);
            HashSet<string> literals = new(StringComparer.Ordinal);
            foreach (List<TokenDeclaration> tokens in _modes.Values)
            {
                foreach (TokenDeclaration token in tokens)
                {
                    byName.TryAdd(token.Name, token);
                    if (token.Literal is not null)
                        literals.Add(token.Literal);
                }
            }

            return new LanguageDeclaration
            {
                Id = _id!,
                Version = _version,
                Start = _start!,
                Embedded = _embedded,
                Module = _module || !_embedded,
                Folder = folder,
                RuntimePath = _runtime is null ? null : Path.GetFullPath(Path.Combine(folder, _runtime)),
                Extensions = extensions,
                Modes = _modes.ToDictionary(pair => pair.Key, pair => new ModeDeclaration(pair.Key, pair.Value), StringComparer.Ordinal),
                Rules = _rules,
                Recovers = _recovers,
                Lowerings = _lowerings,
                TokensByName = byName,
                LiteralTexts = literals,
            };
        }

        // ───────────────────────────── blocks ─────────────────────────────

        private void ReadBlocks()
        {
            while (true)
            {
                SkipSpace();
                if (AtEnd)
                    break;
                int at = _position;
                string block = Identifier("a block (language, tokens, mode, rules, lower)");
                switch (block)
                {
                    case "language":
                        ReadLanguage();
                        break;
                    case "tokens":
                        ReadTokens(LanguageDeclaration.DefaultMode, at);
                        break;
                    case "mode":
                        SkipSpace();
                        int nameAt = _position;
                        string mode = Identifier("a mode name");
                        if (mode == LanguageDeclaration.DefaultMode)
                            Fail(nameAt, "'default' is the mode of the tokens block");
                        ReadTokens(mode, nameAt);
                        break;
                    case "rules":
                        ReadRules();
                        break;
                    case "lower":
                        ReadLower();
                        break;
                    case "layout" or "checks":
                        Fail(at, $"the {block} block is not implemented by this version of the workbench");
                        break;
                    default:
                        Fail(at, $"unknown block '{block}' (language, tokens, mode, rules, lower)");
                        break;
                }
            }
        }

        private void ReadLanguage()
        {
            SkipSpace();
            int nameAt = _position;
            _id = Identifier("the language id");
            if (!Regex.IsMatch(_id, "^[a-z][a-z0-9]*$"))
                Problem(nameAt, $"'{_id}' is not a language id here: lower-case letters and digits");
            Expect('{');
            while (true)
            {
                SkipSpace();
                if (TryChar('}'))
                    break;
                int keyAt = _position;
                string key = Identifier("a key");
                SkipInlineSpace();
                Expect('=');
                SkipInlineSpace();
                switch (key)
                {
                    case "version":
                        _version = QuotedString();
                        break;
                    case "froglet":
                        _ = QuotedString();
                        break;
                    case "start":
                        _start = Identifier("the start rule");
                        break;
                    case "runtime":
                        int runtimeAt = _position;
                        _runtime = QuotedString();
                        if (Path.IsPathRooted(_runtime) || _runtime.Contains("..", StringComparison.Ordinal) || _runtime.Contains(':'))
                            Problem(runtimeAt, "the runtime is a path inside the language's folder");
                        break;
                    case "forms":
                        do
                        {
                            SkipInlineSpace();
                            int formAt = _position;
                            string form = Identifier("a form (module, embedded)");
                            if (form == "embedded")
                                _embedded = true;
                            else if (form == "module")
                                _module = true;
                            else
                                Problem(formAt, $"unknown form '{form}' (module, embedded)");
                            SkipInlineSpace();
                        }
                        while (TryChar(','));
                        break;
                    default:
                        Fail(keyAt, $"unknown key '{key}' (version, froglet, forms, start, runtime)");
                        break;
                }
            }
            if (_start is null)
                Problem(nameAt, "the language names its start rule (start = Rule)");
        }

        private void ReadTokens(string mode, int at)
        {
            if (_modes.ContainsKey(mode))
                Fail(at, $"the mode '{mode}' is declared twice");
            List<TokenDeclaration> tokens = [];
            _modes[mode] = tokens;
            _modeLines[mode] = LineOf(at);
            if (_modes.Count > MaximumModes)
                Fail(at, $"more than {MaximumModes} modes");
            Expect('{');
            while (true)
            {
                SkipSpace();
                if (TryChar('}'))
                {
                    if (index is not null && mode == LanguageDeclaration.DefaultMode)
                        index.TokensEnd = _position - 1;
                    break;
                }
                int lineAt = _position;
                string word = Identifier("skip, token or keywords");
                switch (word)
                {
                    case "keywords":
                    {
                        List<string> words = [];
                        SkipInlineSpace();
                        while (Current == '"')
                        {
                            words.Add(QuotedString());
                            SkipInlineSpace();
                        }
                        if (words.Count == 0)
                            Fail(lineAt, "keywords lists quoted words");
                        string? type = ReadTokenOptions(lineAt, out ModeAction action, out string? target, out string? until, out string? completion);
                        if (completion is not null)
                            Problem(lineAt, "Only a token can declare completion.");
                        if (action != ModeAction.None)
                            Problem(lineAt, "keywords cannot change the mode");
                        foreach (string keyword in words)
                        {
                            tokens.Add(new TokenDeclaration
                            {
                                Name = keyword,
                                Literal = keyword,
                                IsKeyword = true,
                                SemanticType = type ?? "keyword",
                            });
                        }
                        break;
                    }
                    case "skip" or "token":
                    {
                        SkipInlineSpace();
                        int nameAt = _position;
                        string name = Identifier("a token name");
                        if (!Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9_]*$"))
                            Problem(nameAt, $"'{name}' is not a token name");
                        SkipInlineSpace();
                        Expect('=');
                        SkipInlineSpace();
                        int patternAt = _position;
                        string? literal = null;
                        Regex? pattern = null;
                        if (Current == '"')
                        {
                            literal = QuotedString();
                            if (literal.Length == 0)
                                Problem(patternAt, "a literal token is not empty");
                        }
                        else if (Current == '/')
                        {
                            pattern = RegularExpression(patternAt);
                        }
                        else
                        {
                            Fail(patternAt, "a token is a quoted text or a /pattern/");
                        }
                        if (index is not null && mode == LanguageDeclaration.DefaultMode)
                            index.Patterns[name] = TextSpan.FromBounds(patternAt, _position);
                        string? type = ReadTokenOptions(lineAt, out ModeAction action, out string? target, out string? until, out string? completion);
                        if (word == "skip" && completion is not null)
                            Problem(lineAt, "A skipped token cannot declare completion.");
                        if (word == "skip" && action != ModeAction.None)
                            Problem(lineAt, "a skipped token cannot change the mode");
                        if (action == ModeAction.Push)
                            _pushes.Add((LineOf(lineAt), target!));
                        tokens.Add(new TokenDeclaration
                        {
                            Name = name,
                            Literal = literal,
                            Pattern = pattern,
                            Skip = word == "skip",
                            SemanticType = type,
                            CompletionLanguage = completion,
                            Action = action,
                            Target = target,
                            Until = until,
                        });
                        break;
                    }
                    default:
                        Fail(lineAt, $"unknown token line '{word}' (skip, token, keywords)");
                        break;
                }
                if (_modes.Values.Sum(list => list.Count) > MaximumTokens)
                    Fail(lineAt, $"more than {MaximumTokens} tokens");
            }
        }

        /// <summary><c>as type</c>, <c>complete language</c>, <c>push mode</c>, <c>pop</c>, <c>push froglet.entry until "x"</c>, up to the end of the line.</summary>
        private string? ReadTokenOptions(int lineAt, out ModeAction action, out string? target, out string? until,
            out string? completion)
        {
            completion = null;
            string? type = null;
            action = ModeAction.None;
            target = null;
            until = null;
            while (true)
            {
                SkipInlineSpace();
                if (AtEnd || Current is '\n' or '\r' or '}' || (Current == '/' && Peek(1) == '/'))
                    return type;
                int optionAt = _position;
                string option = Identifier("as, complete, push or pop");
                SkipInlineSpace();
                switch (option)
                {
                    case "complete":
                        if (completion is not null)
                            Problem(optionAt, "A token can only select one completion language.");
                        completion = Identifier("a completion language");
                        break;
                    case "as":
                        int typeAt = _position;
                        type = QualifiedIdentifier("a semantic token type");
                        if (type.Contains('.'))
                            type = type[..type.IndexOf('.')];
                        if (!Regex.IsMatch(type, "^[a-z][A-Za-z0-9]*$"))
                            Problem(typeAt, $"'{type}' is not a semantic token type");
                        break;
                    case "pop":
                        action = ModeAction.Pop;
                        break;
                    case "push":
                        int targetAt = _position;
                        string pushed = QualifiedIdentifier("a mode or froglet.entry");
                        if (pushed.StartsWith("froglet.", StringComparison.Ordinal))
                        {
                            string entry = pushed["froglet.".Length..];
                            if (!FrogletEntries.Contains(entry))
                                Problem(targetAt, $"'{pushed}' is not a Froglet entry (froglet.{string.Join(", froglet.", FrogletEntries.Order())})");
                            SkipInlineSpace();
                            if (Identifier("until") != "until")
                                Fail(targetAt, "push froglet.entry is followed by until \"closing text\"");
                            SkipInlineSpace();
                            until = QuotedString();
                            if (until.Length != 1)
                                Problem(targetAt, "until is one character that closes the Froglet at nesting depth zero");
                            action = ModeAction.PushFroglet;
                            target = pushed;
                        }
                        else
                        {
                            action = ModeAction.Push;
                            target = pushed;
                        }
                        break;
                    default:
                        Fail(optionAt, $"unknown token option '{option}' (as, complete, push, pop)");
                        break;
                }
            }
        }

        private void ReadRules()
        {
            Expect('{');
            while (true)
            {
                SkipSpace();
                if (TryChar('}'))
                {
                    if (index is not null)
                        index.RulesEnd = _position - 1;
                    break;
                }
                int at = _position;
                string name = Identifier("a rule");
                if (name == "recover" && !NextIsEquals())
                {
                    SkipInlineSpace();
                    string rule = Identifier("the rule to recover");
                    SkipInlineSpace();
                    if (Identifier("until") != "until")
                        Fail(at, "recover Rule until TOKEN");
                    SkipInlineSpace();
                    string untilToken = Current == '"' ? QuotedString() : Identifier("a token");
                    _recovers[rule] = untilToken;
                    _recoverLines[rule] = (LineOf(at), untilToken);
                    continue;
                }
                if (!Regex.IsMatch(name, "^[A-Z][A-Za-z0-9_]*$"))
                    Problem(at, $"'{name}' is not a rule name: rules start with an upper-case letter");
                SkipInlineSpace();
                Expect('=');
                Expression body = ParseChoice();
                List<Annotation> annotations = [];
                while (true)
                {
                    SkipSpace();
                    if (Current != '@')
                        break;
                    annotations.Add(ParseAnnotation());
                }
                if (!_rules.TryAdd(name, new RuleDeclaration(name, body, annotations, LineOf(at))))
                    Problem(at, $"the rule '{name}' is declared twice");
                if (_rules.Count > MaximumRules)
                    Fail(at, $"more than {MaximumRules} rules");
            }
        }

        private void ReadLower()
        {
            Expect('{');
            int total = 0;
            while (true)
            {
                SkipSpace();
                if (TryChar('}'))
                    break;
                int at = _position;
                string owner = Identifier("a rule or token");
                SkipInlineSpace();
                Expect('=');
                SkipInlineSpace();
                int templateAt = _position;
                string body = QuotedString();
                total += body.Length;
                if (total > 256 * 1024)
                    Fail(at, "the templates hold more than 256 KB");
                if (index is not null)
                    index.Templates[owner] = TextSpan.FromBounds(templateAt, _position);
                _lowerLines[owner] = LineOf(at);
                if (!_lowerings.TryAdd(owner, ParseTemplate(owner, body, templateAt)))
                    Problem(at, $"'{owner}' is lowered twice");
            }
        }

        // ───────────────────────────── expressions ─────────────────────────────

        private Expression ParseChoice()
        {
            List<Expression> alternatives = [ParseSequence()];
            while (true)
            {
                SkipSpace();
                if (Current != '/')
                    break;
                _position++;
                alternatives.Add(ParseSequence());
            }
            return alternatives.Count == 1 ? alternatives[0] : new ChoiceExpression(alternatives);
        }

        private Expression ParseSequence()
        {
            List<Expression> items = [];
            while (true)
            {
                SkipSpace();
                if (AtEnd || Current is '/' or ')' or '}' or '@')
                    break;
                if (IsIdentifierStart(Current) && StartsNewRule())
                    break;
                int start = _position;
                Expression item = ParsePrefix();
                items.Add(item);
                if (index is not null)
                {
                    int end = _position;
                    while (end > start && text[end - 1] is ' ' or '\t')
                        end--;
                    index.Elements[item] = TextSpan.FromBounds(start, end);
                }
            }
            if (items.Count == 0)
                Fail(_position, "an expression is expected here");
            return items.Count == 1 ? items[0] : new SequenceExpression(items);
        }

        private Expression ParsePrefix()
        {
            if (TryChar('&'))
                return new LookaheadExpression(ParseSuffix(), Positive: true);
            if (TryChar('!'))
                return new LookaheadExpression(ParseSuffix(), Positive: false);
            return ParseSuffix();
        }

        /// <summary>
        /// Every nesting goes through here (a group, a label, a lookahead), so the depth is counted here: the checks and
        /// the parser walk the expressions recursively, and a declaration must not be able to overflow their stack.
        /// </summary>
        private Expression ParseSuffix()
        {
            if (_nesting >= MaximumNesting)
                Fail(_position, $"a rule nests deeper than {MaximumNesting} groups, labels and lookaheads");
            _nesting++;
            try
            {
                Expression primary = ParsePrimary();
                int suffixes = 0;
                while (true)
                {
                    SkipInlineSpace();
                    int at = _position;
                    if (TryChar('*'))
                        primary = new RepeatExpression(primary, 0, true);
                    else if (TryChar('+'))
                        primary = new RepeatExpression(primary, 1, true);
                    else if (TryChar('?'))
                        primary = new RepeatExpression(primary, 0, false);
                    else
                        return primary;
                    if (++suffixes > MaximumSuffixes)
                        Fail(at, $"an element takes at most {MaximumSuffixes} suffixes (* + ?)");
                }
            }
            finally
            {
                _nesting--;
            }
        }

        private Expression ParsePrimary()
        {
            SkipSpace();
            if (TryChar('('))
            {
                Expression inner = ParseChoice();
                SkipSpace();
                Expect(')');
                return inner;
            }
            if (Current == '"')
                return new LiteralExpression(QuotedString());
            if (!IsIdentifierStart(Current))
                Fail(_position, $"unexpected '{Current}' in a rule");
            string name = QualifiedIdentifier("a rule, a token or a label");
            if (Current == ':' && Peek(1) != ':' && !name.Contains('.'))
            {
                _position++;
                return new LabeledExpression(name, ParseSuffix());
            }
            return new ReferenceExpression(name);
        }

        private Annotation ParseAnnotation()
        {
            int at = _position;
            Expect('@');
            string kind = Identifier("an annotation");
            Expect('(');
            List<(string? Key, string Value)> arguments = [];
            while (true)
            {
                SkipSpace();
                if (TryChar(')'))
                    break;
                if (arguments.Count == MaximumAnnotationArguments)
                    Fail(_position, $"an annotation takes at most {MaximumAnnotationArguments} arguments");
                string first = Identifier("an argument");
                SkipInlineSpace();
                if (TryChar(':'))
                {
                    SkipInlineSpace();
                    arguments.Add((first, Identifier("a value")));
                }
                else
                {
                    arguments.Add((null, first));
                }
                SkipSpace();
                if (!TryChar(','))
                {
                    SkipSpace();
                    Expect(')');
                    break;
                }
            }

            string[] positional = arguments.Where(argument => argument.Key is null).Select(argument => argument.Value).ToArray();
            string? Named(string key) => arguments.FirstOrDefault(argument => argument.Key == key).Value;
            switch (kind)
            {
                case "scope":
                    if (positional.Length != 1)
                        Problem(at, "@scope(name)");
                    return new ScopeAnnotation(positional.FirstOrDefault() ?? "scope");
                case "define":
                    if (positional.Length < 2)
                        Problem(at, "@define(kind, label, unique, export, in: scope)");
                    foreach (string flag in positional.Skip(2))
                    {
                        if (flag is not ("unique" or "export"))
                            Problem(at, $"unknown @define flag '{flag}' (unique, export)");
                    }
                    return new DefineAnnotation(positional.ElementAtOrDefault(0) ?? "", positional.ElementAtOrDefault(1) ?? "",
                        Named("in"), positional.Contains("unique"), positional.Contains("export"));
                case "ref":
                    if (positional.Length != 2)
                        Problem(at, "@ref(kind, label)");
                    return new RefAnnotation(positional.ElementAtOrDefault(0) ?? "", positional.ElementAtOrDefault(1) ?? "");
                case "node":
                    foreach (string flag in positional)
                    {
                        if (flag != "fold")
                            Problem(at, $"unknown @node flag '{flag}' (fold)");
                    }
                    foreach ((string? key, _) in arguments)
                    {
                        if (key is not (null or "outline" or "symbol" or "detail"))
                            Problem(at, $"unknown @node key '{key}' (outline, symbol, detail)");
                    }
                    return new NodeAnnotation(Named("outline"), Named("symbol"), Named("detail"), positional.Contains("fold"));
                default:
                    Fail(at, $"unknown annotation '@{kind}' (scope, define, ref, node)");
                    return null!;
            }
        }

        // ───────────────────────────── templates ─────────────────────────────

        private Template ParseTemplate(string owner, string body, int at)
        {
            List<TemplatePart> parts = [];
            StringBuilder literal = new();
            int index = 0;
            while (index < body.Length)
            {
                char character = body[index];
                if (character == '{' && index + 1 < body.Length && (char.IsAsciiLetter(body[index + 1]) || body[index + 1] == '_'))
                {
                    int close = FindSpliceEnd(body, index + 1);
                    if (close < 0)
                    {
                        Problem(at, $"in the lowering of '{owner}': a splice opened at '{Excerpt(body, index)}' is not closed");
                        break;
                    }
                    if (literal.Length > 0)
                    {
                        parts.Add(new TextPart(literal.ToString()));
                        literal.Clear();
                    }
                    TemplatePart? part = ParseSplice(owner, body[(index + 1)..close].Trim(), at);
                    if (part is not null)
                        parts.Add(part);
                    index = close + 1;
                    continue;
                }
                literal.Append(character);
                index++;
            }
            if (literal.Length > 0)
                parts.Add(new TextPart(literal.ToString()));
            return new Template(owner, parts);
        }

        private static int FindSpliceEnd(string body, int start)
        {
            bool quoted = false;
            for (int index = start; index < body.Length; index++)
            {
                char character = body[index];
                if (quoted)
                {
                    if (character == '\\')
                        index++;
                    else if (character == '"')
                        quoted = false;
                }
                else if (character == '"')
                {
                    quoted = true;
                }
                else if (character == '}')
                {
                    return index;
                }
                else if (character is '{' or '\n')
                {
                    return -1;
                }
            }
            return -1;
        }

        private TemplatePart? ParseSplice(string owner, string splice, int at)
        {
            if (splice.StartsWith("each ", StringComparison.Ordinal))
            {
                Match each = Regex.Match(splice,
                    "^each\\s+([A-Za-z_][A-Za-z0-9_.]*)(?:\\s+sep\\s+\"((?:[^\"\\\\]|\\\\.)*)\")?(?:\\s+or\\s+\"((?:[^\"\\\\]|\\\\.)*)\")?$");
                if (!each.Success)
                {
                    Problem(at, $"in the lowering of '{owner}': '{{{splice}}}' is not each path sep \"…\" or \"…\"");
                    return null;
                }
                return new EachPart(each.Groups[1].Value.Split('.'), Unescape(each.Groups[2].Value),
                    each.Groups[3].Success ? Unescape(each.Groups[3].Value) : null);
            }

            List<string> transforms = [];
            string rest = splice;
            while (true)
            {
                Match call = Regex.Match(rest, "^(escape|unescape)\\((.*)\\)$");
                if (!call.Success)
                    break;
                transforms.Insert(0, call.Groups[1].Value);
                rest = call.Groups[2].Value.Trim();
            }
            string? type = null;
            int colon = rest.IndexOf(':');
            if (colon >= 0)
            {
                string after = rest[(colon + 1)..];
                if (after.Length > 0 && char.IsWhiteSpace(after[0]))
                {
                    type = after.Trim();
                    if (!Regex.IsMatch(type, "^[A-Z][A-Za-z0-9]*$"))
                        Problem(at, $"in the lowering of '{owner}': '{type}' is not a type a splice can check (a type name)");
                }
                else if (after is "pascal" or "camel")
                {
                    transforms.Add(after);
                }
                else
                {
                    Problem(at, $"in the lowering of '{owner}': unknown transformation ':{after}' (pascal, camel)");
                }
                rest = rest[..colon].Trim();
            }
            if (!Regex.IsMatch(rest, "^[A-Za-z_][A-Za-z0-9_]*(\\.[A-Za-z_][A-Za-z0-9_]*)*$"))
            {
                Problem(at, $"in the lowering of '{owner}': '{{{splice}}}' is not a splice");
                return null;
            }
            return new SplicePart(rest.Split('.'), transforms, type);
        }

        private static string Excerpt(string text, int index) =>
            text.Substring(index, Math.Min(24, text.Length - index)).ReplaceLineEndings(" ");

        // ───────────────────────────── checks ─────────────────────────────

        private void Check()
        {
            if (_id is null)
            {
                Problem(0, "the file declares no language block");
                return;
            }
            if (!_modes.ContainsKey(LanguageDeclaration.DefaultMode))
                Problem(0, "the file declares no tokens block");
            foreach ((int line, string mode) in _pushes)
            {
                if (!_modes.ContainsKey(mode))
                    _problems.Add(new FgramProblem(line, 1, $"push {mode}: no mode is named '{mode}'"));
            }
            if (_runtime is not null && !File.Exists(Path.Combine(folder, _runtime)))
                Problem(0, $"the runtime '{_runtime}' does not exist in the language's folder");
            if (_start is not null && !_rules.ContainsKey(_start))
                Problem(0, $"the start rule '{_start}' is not declared");

            HashSet<string> tokenNames = new(_modes.Values.SelectMany(list => list).Select(token => token.Name), StringComparer.Ordinal);
            HashSet<string> literals = new(_modes.Values.SelectMany(list => list).Where(token => token.Literal is not null)
                .Select(token => token.Literal!), StringComparer.Ordinal);
            HashSet<string> frogletTokens = new(_modes.Values.SelectMany(list => list)
                .Where(token => token.Action == ModeAction.PushFroglet).Select(token => token.Target!), StringComparer.Ordinal);

            foreach (RuleDeclaration rule in _rules.Values)
            {
                foreach (Expression reference in Walk(rule.Body))
                {
                    switch (reference)
                    {
                        case ReferenceExpression { Name: var name }
                            when name != "EOF" && !_rules.ContainsKey(name) && !tokenNames.Contains(name) && !frogletTokens.Contains(name):
                            Line(rule.Line, $"in rule '{rule.Name}': '{name}' is neither a rule nor a token");
                            break;
                        case LiteralExpression { Text: var literal } when !literals.Contains(literal):
                            Line(rule.Line, $"in rule '{rule.Name}': no token reads \"{literal}\"");
                            break;
                        case RepeatExpression { Unbounded: true } repeat when Nullable(repeat.Item):
                            Line(rule.Line, $"in rule '{rule.Name}': a repetition of something that can match nothing would never end");
                            break;
                    }
                }
                HashSet<string> labels = Labels(rule.Body);
                foreach (Annotation annotation in rule.Annotations)
                {
                    string? label = annotation switch
                    {
                        DefineAnnotation define => define.Label,
                        RefAnnotation reference => reference.Label,
                        NodeAnnotation node => node.Outline,
                        _ => null,
                    };
                    if (label is not null && !labels.Contains(label))
                        Line(rule.Line, $"in rule '{rule.Name}': no element is labelled '{label}'");
                    if (annotation is NodeAnnotation { Detail: { } detail } && !labels.Contains(detail))
                        Line(rule.Line, $"in rule '{rule.Name}': no element is labelled '{detail}'");
                }
            }

            foreach ((string rule, (int line, string until)) in _recoverLines)
            {
                if (!_rules.ContainsKey(rule))
                    Line(line, $"recover {rule}: no rule is named '{rule}'");
                if (!tokenNames.Contains(until) && !literals.Contains(until))
                    Line(line, $"recover {rule} until {until}: no token is named or reads '{until}'");
            }

            foreach ((string owner, Template template) in _lowerings)
            {
                int line = _lowerLines[owner];
                if (!_rules.ContainsKey(owner) && !tokenNames.Contains(owner))
                {
                    Line(line, $"lower {owner}: no rule or token is named '{owner}'");
                    continue;
                }
                HashSet<string> labels = _rules.TryGetValue(owner, out RuleDeclaration? ownerRule) ? Labels(ownerRule.Body) : [];
                foreach (TemplatePart part in template.Parts)
                {
                    IReadOnlyList<string>? splicePath = part switch
                    {
                        SplicePart splice => splice.Path,
                        EachPart each => each.Path,
                        _ => null,
                    };
                    if (splicePath is null)
                        continue;
                    string first = splicePath[0];
                    bool known = (splicePath is ["local", _] && part is SplicePart) ||
                                 labels.Contains(first) || _rules.ContainsKey(first) || first is "runtime" or "text" ||
                                 (first == "file" && splicePath.Count == 2 && splicePath[1] == "name");
                    if (!known)
                        Line(line, $"lower {owner}: '{string.Join('.', splicePath)}' names no label of '{owner}', no rule, nor file.name, runtime or text");
                    if (first == "runtime" && _runtime is null)
                        Line(line, $"lower {owner}: {{runtime}} needs runtime = \"…\" in the language block");
                }
            }

            CheckLeftRecursion();
        }

        private void CheckLeftRecursion()
        {
            Dictionary<string, HashSet<string>> leftmost = _rules.Values.ToDictionary(
                rule => rule.Name, rule => Leftmost(rule.Body), StringComparer.Ordinal);
            HashSet<string> done = new(StringComparer.Ordinal);
            List<string> stack = [];
            foreach (string rule in _rules.Keys.Order(StringComparer.Ordinal))
            {
                if (Visit(rule))
                    return;
            }

            bool Visit(string rule)
            {
                int index = stack.IndexOf(rule);
                if (index >= 0)
                {
                    string cycle = string.Join(" -> ", stack.Skip(index).Append(rule));
                    Line(_rules[rule].Line, $"left recursion: {cycle} (use * or an operator table)");
                    return true;
                }
                if (!done.Add(rule))
                    return false;
                stack.Add(rule);
                foreach (string next in leftmost[rule].Order(StringComparer.Ordinal))
                {
                    if (leftmost.ContainsKey(next) && Visit(next))
                        return true;
                }
                stack.RemoveAt(stack.Count - 1);
                return false;
            }
        }

        /// <summary>The rules an expression may call before it consumes a token.</summary>
        private HashSet<string> Leftmost(Expression expression)
        {
            HashSet<string> result = new(StringComparer.Ordinal);
            Add(expression);
            return result;

            void Add(Expression current)
            {
                switch (current)
                {
                    case SequenceExpression sequence:
                        foreach (Expression item in sequence.Items)
                        {
                            Add(item);
                            if (!Nullable(item))
                                break;
                        }
                        break;
                    case ChoiceExpression choice:
                        foreach (Expression alternative in choice.Alternatives)
                            Add(alternative);
                        break;
                    case RepeatExpression repeat:
                        Add(repeat.Item);
                        break;
                    case LookaheadExpression lookahead:
                        Add(lookahead.Item);
                        break;
                    case LabeledExpression labeled:
                        Add(labeled.Item);
                        break;
                    case ReferenceExpression reference when _rules.ContainsKey(reference.Name):
                        result.Add(reference.Name);
                        break;
                }
            }
        }

        /// <summary>Whether an expression can match without consuming a token, with the rules that can (a fixpoint).</summary>
        private bool Nullable(Expression expression)
        {
            if (_nullableRules is null)
            {
                // A rule is nullable when its body is, given the rules already known to be: grow the set until it stops.
                HashSet<string> nullable = new(StringComparer.Ordinal);
                bool grew = true;
                while (grew)
                {
                    grew = false;
                    foreach (RuleDeclaration rule in _rules.Values)
                    {
                        if (!nullable.Contains(rule.Name) && NullableGiven(rule.Body, nullable))
                            grew |= nullable.Add(rule.Name);
                    }
                }
                _nullableRules = nullable;
            }
            return NullableGiven(expression, _nullableRules);
        }

        private static bool NullableGiven(Expression expression, HashSet<string> nullableRules) => expression switch
        {
            SequenceExpression sequence => sequence.Items.All(item => NullableGiven(item, nullableRules)),
            ChoiceExpression choice => choice.Alternatives.Any(item => NullableGiven(item, nullableRules)),
            RepeatExpression repeat => repeat.Minimum == 0 || NullableGiven(repeat.Item, nullableRules),
            LookaheadExpression => true,
            LabeledExpression labeled => NullableGiven(labeled.Item, nullableRules),
            ReferenceExpression reference => nullableRules.Contains(reference.Name),
            _ => false,
        };

        private static IEnumerable<Expression> Walk(Expression expression)
        {
            yield return expression;
            IEnumerable<Expression> children = expression switch
            {
                SequenceExpression sequence => sequence.Items,
                ChoiceExpression choice => choice.Alternatives,
                RepeatExpression repeat => [repeat.Item],
                LookaheadExpression lookahead => [lookahead.Item],
                LabeledExpression labeled => [labeled.Item],
                _ => [],
            };
            foreach (Expression child in children)
            {
                foreach (Expression nested in Walk(child))
                    yield return nested;
            }
        }

        private static HashSet<string> Labels(Expression expression) =>
            new(Walk(expression).OfType<LabeledExpression>().Select(labeled => labeled.Label), StringComparer.Ordinal);

        // ───────────────────────────── characters ─────────────────────────────

        private bool AtEnd => _position >= text.Length;

        private char Current => _position < text.Length ? text[_position] : '\0';

        private char Peek(int offset) => _position + offset < text.Length ? text[_position + offset] : '\0';

        private static bool IsIdentifierStart(char character) => char.IsAsciiLetter(character) || character == '_';

        private static bool IsIdentifierPart(char character) => char.IsAsciiLetterOrDigit(character) || character == '_';

        private void SkipInlineSpace()
        {
            while (Current is ' ' or '\t')
                _position++;
        }

        private void SkipSpace()
        {
            while (!AtEnd)
            {
                if (char.IsWhiteSpace(Current))
                {
                    _position++;
                }
                else if (Current == '/' && Peek(1) == '/')
                {
                    while (!AtEnd && Current != '\n')
                        _position++;
                }
                else
                {
                    break;
                }
            }
        }

        private bool TryChar(char character)
        {
            if (Current != character)
                return false;
            _position++;
            return true;
        }

        private void Expect(char character)
        {
            SkipSpace();
            if (!TryChar(character))
                Fail(_position, $"'{character}' is expected here");
        }

        private string Identifier(string what)
        {
            if (!IsIdentifierStart(Current))
                Fail(_position, $"{what} is expected here");
            int start = _position;
            while (IsIdentifierPart(Current))
                _position++;
            return text[start.._position];
        }

        private string QualifiedIdentifier(string what)
        {
            StringBuilder name = new(Identifier(what));
            while (Current == '.' && IsIdentifierStart(Peek(1)))
            {
                _position++;
                name.Append('.').Append(Identifier(what));
            }
            return name.ToString();
        }

        /// <summary>At an identifier: whether it starts a new rule (<c>Name =</c>) or a recover line.</summary>
        private bool StartsNewRule()
        {
            int saved = _position;
            while (IsIdentifierPart(Current))
                _position++;
            string word = text[saved.._position];
            bool result;
            if (word == "recover")
            {
                SkipInlineSpace();
                result = IsIdentifierStart(Current) || NextIsEquals();
            }
            else
            {
                result = NextIsEquals();
            }
            _position = saved;
            return result;
        }

        private bool NextIsEquals()
        {
            int saved = _position;
            SkipInlineSpace();
            bool result = Current == '=' && Peek(1) != '=';
            _position = saved;
            return result;
        }

        private string QuotedString()
        {
            if (Current != '"')
                Fail(_position, "a quoted text is expected here");
            if (Peek(1) == '"' && Peek(2) == '"')
                return TripleQuoted();
            int start = _position;
            _position++;
            StringBuilder value = new();
            while (true)
            {
                if (AtEnd || Current == '\n')
                    Fail(start, "the quoted text is not closed on its line");
                char character = Current;
                _position++;
                if (character == '"')
                    break;
                if (character == '\\')
                {
                    char escaped = Current;
                    _position++;
                    value.Append(escaped switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        'r' => '\r',
                        '"' => '"',
                        '\\' => '\\',
                        _ => throw Stop(start, $"unknown escape '\\{escaped}' (\\n, \\t, \\r, \\\", \\\\)"),
                    });
                    continue;
                }
                value.Append(character);
            }
            return value.ToString();
        }

        private string TripleQuoted()
        {
            int start = _position;
            _position += 3;
            int close = text.IndexOf("\"\"\"", _position, StringComparison.Ordinal);
            if (close < 0)
                Fail(start, "the \"\"\" text is not closed");
            string raw = text[_position..close];
            _position = close + 3;
            string[] lines = raw.ReplaceLineEndings("\n").Split('\n');
            List<string> kept = [.. lines];
            if (kept.Count > 0 && kept[0].Trim().Length == 0)
                kept.RemoveAt(0);
            if (kept.Count > 0 && kept[^1].Trim().Length == 0)
                kept.RemoveAt(kept.Count - 1);
            int indent = kept.Where(line => line.Trim().Length > 0)
                .Select(line => line.Length - line.TrimStart(' ', '\t').Length)
                .DefaultIfEmpty(0)
                .Min();
            return string.Join('\n', kept.Select(line => line.Length >= indent ? line[indent..] : line.TrimStart()));
        }

        private Regex RegularExpression(int at)
        {
            _position++;
            StringBuilder pattern = new();
            while (true)
            {
                if (AtEnd || Current == '\n')
                    Fail(at, "the /pattern/ is not closed on its line");
                char character = Current;
                _position++;
                if (character == '/')
                    break;
                if (character == '\\' && Current == '/')
                {
                    pattern.Append('/');
                    _position++;
                    continue;
                }
                if (character == '\\')
                {
                    pattern.Append('\\').Append(Current);
                    _position++;
                    continue;
                }
                pattern.Append(character);
            }
            if (pattern.Length > MaximumPatternLength)
                Fail(at, $"a pattern is at most {MaximumPatternLength} characters");
            try
            {
                return new Regex("^(?:" + pattern + ")",
                    RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            }
            catch (NotSupportedException exception)
            {
                Fail(at, $"the pattern /{pattern}/ needs backtracking, which a declaration may not ask for: {exception.Message}");
            }
            catch (ArgumentException exception)
            {
                Fail(at, $"the pattern /{pattern}/ is not a regular expression: {exception.Message}");
            }
            return null!;
        }

        private static string Unescape(string text) => text
            .Replace("\\n", "\n", StringComparison.Ordinal)
            .Replace("\\t", "\t", StringComparison.Ordinal)
            .Replace("\\\"", "\"", StringComparison.Ordinal)
            .Replace("\\\\", "\\", StringComparison.Ordinal);

        // ───────────────────────────── problems ─────────────────────────────

        /// <summary>The 1-based line of a position: a binary search in the line starts, found once.</summary>
        private int LineOf(int position)
        {
            if (_lineStarts is null)
            {
                List<int> starts = [0];
                for (int index = 0; index < text.Length; index++)
                {
                    if (text[index] == '\n')
                        starts.Add(index + 1);
                }
                _lineStarts = starts.ToArray();
            }
            int found = Array.BinarySearch(_lineStarts, Math.Clamp(position, 0, text.Length));
            return found >= 0 ? found + 1 : ~found;
        }

        private (int Line, int Column) Where(int position)
        {
            int line = LineOf(position);
            int lineStart = position <= 0 ? 0 : text.LastIndexOf('\n', Math.Min(position, text.Length) - 1) + 1;
            return (line, position - lineStart + 1);
        }

        private void Problem(int position, string message)
        {
            if (_problems.Count >= MaximumProblems)
                return;
            (int line, int column) = Where(position);
            _problems.Add(new FgramProblem(line, column, message));
        }

        private void Line(int line, string message)
        {
            if (_problems.Count < MaximumProblems)
                _problems.Add(new FgramProblem(line, 1, message));
        }

        private void Fail(int position, string message) => throw Stop(position, message);

        private SyntaxStop Stop(int position, string message)
        {
            Problem(position, message);
            return new SyntaxStop();
        }

        private sealed class SyntaxStop : Exception;
    }

}
