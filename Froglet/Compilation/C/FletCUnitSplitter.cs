using System.Security.Cryptography;
using System.Text;

namespace Froglet.Compilation.C;

/// <summary>
/// One emitted C unit cut into several translation units that a C compiler can build at the same time and that
/// link into the same program. <see cref="Parts"/>[0] holds every definition of data; each part holds some of
/// the functions.
/// </summary>
/// <param name="Parts">The translation units' full texts, in order.</param>
/// <param name="FunctionsPerPart">How many function definitions each part holds.</param>
public sealed record FletCSplitUnit(IReadOnlyList<string> Parts, IReadOnlyList<int> FunctionsPerPart);

/// <summary>
/// Cuts the C the backend emits for a whole program into translation units compiled in parallel. A C compiler
/// spends its time on function bodies, one after another in one process: a medium program of 2.8 MB of C takes
/// gcc -O2 about 20 s in one unit and about 3 s in sixteen units built side by side.
/// </summary>
/// <remarks>
/// <para>
/// The cut works on the text, so the emitter stays one unit and every test of it still holds. The unit is read
/// as a sequence of top-level items: preprocessor lines, typedefs, declarations, data definitions and function
/// definitions. Every part repeats the typedefs and the directives, sees every datum through an
/// <c>extern</c> declaration and every function of another part through a prototype; part 0 keeps the
/// unit's own declarations and definitions of data, in their order, which is why only it defines data (a
/// record's definition is compared by address, so it must exist once).
/// </para>
/// <para>
/// A function stays <c>static</c> when only its own part names it, so the C compiler still inlines it and
/// drops it when unused as it did in one unit; a function another part or a datum names loses <c>static</c>
/// (and <c>inline</c>, which without <c>static</c> would not define a symbol). Calls across parts are not
/// inlined, so parts are runs of consecutive functions, which the emitter writes in declaration order: a
/// function and its helpers usually land together.
/// </para>
/// <para>
/// Where a part ends depends on the functions' names and sizes, not on their number, so a local edit leaves the
/// other parts' texts unchanged and their objects can come from a cache.
/// </para>
/// <para>
/// Anything the reader does not recognise makes <see cref="TrySplit"/> answer null: the caller then compiles the
/// unit whole, which is always correct.
/// </para>
/// </remarks>
public static class FletCUnitSplitter
{
    /// <summary>The smallest part worth its own compiler process: the runtime header alone costs about 0.15 s.</summary>
    public const int DefaultMinimumPartBytes = 64 * 1024;

    /// <summary>
    /// The largest part worth making: after an edit, the parts that changed are compiled again, and gcc -O2 takes
    /// about 2 s for this much of the emitted C.
    /// </summary>
    public const int DefaultMaximumPartBytes = 256 * 1024;

    private enum ItemKind
    {
        Directive,
        Typedef,
        Function,
        Prototype,
        Data,
        DataDeclaration,
        Other
    }

    private sealed class Item
    {
        public required ItemKind Kind;
        /// <summary>The item's text, comments before it included.</summary>
        public required string Text;
        /// <summary>Where the item proper starts in <see cref="Text"/>, after the comments and blank lines before it.</summary>
        public required int Start;
        public string? Name;
        /// <summary>For a function: the text from its first word to the end of its parameter list.</summary>
        public string? Head;
        public int Part;
        public HashSet<string>? Mentions;
        /// <summary>
        /// For a function: the conditional directives (<c>#if…</c>) around it in the unit, outermost first, which its
        /// part repeats around its body. An include guard (<c>#ifndef X</c> then <c>#define X</c>) is not one of them.
        /// </summary>
        public List<string>? Conditions;
    }

    /// <summary>
    /// The unit cut into parts for <paramref name="jobs"/> compilers running at once: about one part per job, each
    /// within a quarter of a target between <paramref name="minimumPartBytes"/> and
    /// <paramref name="maximumPartBytes"/> (so a large program makes more parts than jobs). Null when one part is
    /// all it makes or the text holds something the splitter does not understand.
    /// </summary>
    public static FletCSplitUnit? TrySplit(string source, int jobs, int minimumPartBytes = DefaultMinimumPartBytes,
        int maximumPartBytes = DefaultMaximumPartBytes)
    {
        if (jobs < 2 || minimumPartBytes <= 0 || maximumPartBytes < minimumPartBytes)
            return null;
        List<Item>? items = Read(source);
        if (items is null)
            return null;

        List<Item> functions = items.Where(item => item.Kind == ItemKind.Function).ToList();
        HashSet<string> functionNames = new(StringComparer.Ordinal);
        foreach (Item function in functions)
        {
            // Two definitions of one name would be a compiler error anyway; leave that to the compiler.
            if (!functionNames.Add(function.Name!))
                return null;
        }
        if (!Assign(functions, jobs, minimumPartBytes, maximumPartBytes, out int partCount))
            return null;
        if (!ReadConditions(items))
            return null;

        // Who names whom: a function another part names, or a datum names, is shared through the program.
        Dictionary<string, Item> byName = functions.ToDictionary(function => function.Name!, StringComparer.Ordinal);
        HashSet<string> shared = new(StringComparer.Ordinal);
        foreach (Item item in items)
        {
            if (item.Kind is ItemKind.Prototype or ItemKind.Directive or ItemKind.Typedef)
                continue;
            int part = item.Kind == ItemKind.Function ? item.Part : 0;
            item.Mentions = Identifiers(item.Text, item.Start, functionNames);
            foreach (string name in item.Mentions)
            {
                if (byName[name].Part != part)
                    shared.Add(name);
            }
        }
        foreach (Item function in functions)
        {
            if (!HasWord(function.Head!, "static"))
                shared.Add(function.Name!);
        }
        // A macro may expand in any part: the functions it names are shared (FLET_LIB_PAGE_ENTER names
        // froglet_json_reset, which the exported functions' part does not define).
        foreach (Item directive in items.Where(item => item.Kind == ItemKind.Directive))
        {
            string text = directive.Text[directive.Start..];
            if (text.TrimStart('#', ' ', '\t').StartsWith("define", StringComparison.Ordinal))
                shared.UnionWith(Identifiers(directive.Text, directive.Start, functionNames));
        }

        StringBuilder[] parts = new StringBuilder[partCount];
        // The runtime header's own state is static in a whole unit; in parts it is external, defined by part 0
        // (FROGLET_UNIT_STATE in froglet-rt.h).
        for (int index = 0; index < partCount; index++)
        {
            parts[index] = new StringBuilder(source.Length / partCount + 4096)
                .Append("#define FROGLET_SPLIT_UNIT 1\n");
            if (index == 0)
                parts[index].Append("#define FROGLET_SPLIT_OWNER 1\n");
        }
        int[] functionsPerPart = new int[partCount];

        // Every part: the directives and typedefs in their order; the data as declarations, except in part 0, which
        // keeps the unit's own text for them; the functions' prototypes where the unit declared them (a table of
        // methods names functions after their prototypes and before their bodies), rewritten for their linkage.
        HashSet<string> declared = new(StringComparer.Ordinal);
        HashSet<string> prototyped = new(StringComparer.Ordinal);
        void Prototype(Item function)
        {
            if (!prototyped.Add(function.Name!))
                return;
            if (shared.Contains(function.Name!))
            {
                string prototype = "\n" + Unstatic(function.Head!, dropInline: true) + ";";
                for (int index = 0; index < partCount; index++)
                    parts[index].Append(prototype);
            }
            else
            {
                parts[function.Part].Append('\n').Append(function.Head).Append(';');
            }
        }
        foreach (Item item in items)
        {
            switch (item.Kind)
            {
                case ItemKind.Directive:
                case ItemKind.Typedef:
                case ItemKind.Other:
                    for (int index = 0; index < partCount; index++)
                        parts[index].Append(item.Text);
                    break;
                case ItemKind.Prototype:
                    // A function the unit defines is declared from its definition; any other (an extern function
                    // from a C library) is declared as written, in every part.
                    if (byName.TryGetValue(item.Name!, out Item? defined))
                    {
                        Prototype(defined);
                    }
                    else
                    {
                        for (int index = 0; index < partCount; index++)
                            parts[index].Append(item.Text);
                    }
                    break;
                case ItemKind.Function:
                    // Declared where the unit defined it, for the data after it that names it (a class's hash and
                    // equality functions come between its tables); the body goes to its part below.
                    Prototype(item);
                    break;
                case ItemKind.Data:
                case ItemKind.DataDeclaration:
                    parts[0].Append(item.Text, 0, item.Start).Append(Unstatic(item.Text[item.Start..], dropInline: false));
                    if (declared.Add(item.Name!))
                    {
                        string declaration = ExternDeclaration(item);
                        for (int index = 1; index < partCount; index++)
                            parts[index].Append('\n').Append(declaration);
                    }
                    break;
            }
        }
        for (int index = 0; index < partCount; index++)
            parts[index].Append('\n');

        foreach (Item function in functions)
        {
            StringBuilder part = parts[function.Part];
            functionsPerPart[function.Part]++;
            foreach (string condition in function.Conditions ?? [])
                part.Append('\n').Append(condition).Append('\n');
            if (shared.Contains(function.Name!))
            {
                part.Append(function.Text, 0, function.Start)
                    .Append(Unstatic(function.Text[function.Start..(function.Start + function.Head!.Length)], dropInline: true))
                    .Append(function.Text, function.Start + function.Head.Length, function.Text.Length - function.Start - function.Head.Length);
            }
            else
            {
                part.Append(function.Text);
            }
            foreach (string _ in function.Conditions ?? [])
                part.Append("\n#endif");
        }
        return new FletCSplitUnit(parts.Select(part => part.Append('\n').ToString()).ToArray(), functionsPerPart);
    }

    /// <summary>
    /// Notes on each function the conditional directives around it, since its body moves to the end of its part,
    /// out of the unit's <c>#ifdef</c>: a function the unit defines only <c>#ifdef FROGLET_TRACK_ALLOCATIONS</c> was
    /// compiled without it. False for a function in an <c>#else</c> or <c>#elif</c> branch, which this does not repeat.
    /// </summary>
    private static bool ReadConditions(List<Item> items)
    {
        // Each open conditional: its text, or null for an include guard; Else once an #else or #elif was seen.
        List<(string? Text, bool Else)> open = [];
        for (int index = 0; index < items.Count; index++)
        {
            Item item = items[index];
            if (item.Kind == ItemKind.Function)
            {
                if (open.Any(condition => condition.Else && condition.Text is not null))
                    return false;
                item.Conditions = open.Where(condition => condition.Text is not null).Select(condition => condition.Text!).ToList();
                continue;
            }
            if (item.Kind != ItemKind.Directive)
                continue;
            string text = item.Text[item.Start..].Trim();
            string keyword = DirectiveKeyword(text);
            switch (keyword)
            {
                case "if" or "ifdef" or "ifndef":
                {
                    bool guard = false;
                    if (keyword == "ifndef" && index + 1 < items.Count && items[index + 1].Kind == ItemKind.Directive)
                    {
                        string next = items[index + 1].Text[items[index + 1].Start..].Trim();
                        string name = text[(text.IndexOf("ifndef", StringComparison.Ordinal) + 6)..].Trim();
                        guard = DirectiveKeyword(next) == "define" &&
                                next[(next.IndexOf("define", StringComparison.Ordinal) + 6)..].TrimStart().Split(' ', '\t')[0] == name;
                    }
                    if (text.Contains('\n'))
                        return false; // a condition continued over lines
                    open.Add((guard ? null : text, false));
                    break;
                }
                case "else" or "elif" or "elifdef" or "elifndef":
                    if (open.Count == 0)
                        return false;
                    open[^1] = (open[^1].Text, true);
                    break;
                case "endif":
                    if (open.Count == 0)
                        return false;
                    open.RemoveAt(open.Count - 1);
                    break;
            }
        }
        return open.Count == 0;
    }

    private static string DirectiveKeyword(string directive)
    {
        int at = 1;
        while (at < directive.Length && directive[at] is ' ' or '\t')
            at++;
        int end = at;
        while (end < directive.Length && char.IsAsciiLetter(directive[end]))
            end++;
        return directive[at..end];
    }

    /// <summary>
    /// Gives each function its part: runs of consecutive functions, cut after a function whose name's hash falls
    /// on a chosen remainder once the run is half the target size, or anyway at twice the target. Data and the
    /// functions before the first cut are part 0.
    /// </summary>
    private static bool Assign(List<Item> functions, int jobs, int minimumPartBytes, int maximumPartBytes, out int partCount)
    {
        partCount = 1;
        long total = functions.Sum(function => (long)function.Text.Length);
        if (functions.Count < 2 || total < 2L * minimumPartBytes)
            return false;
        // The target size: a job's share, rounded up to 16 KB so that a small edit, which barely changes the total,
        // leaves it where it was, and kept between the bounds. The part the build waits for is the largest, so
        // parts stay within a quarter of the target either way.
        const long Quantum = 16 * 1024;
        long target = Math.Clamp((total / jobs + Quantum - 1) / Quantum * Quantum, minimumPartBytes, maximumPartBytes);
        long mean = Math.Max(1, total / functions.Count);
        long stride = Math.Max(1, target / 4 / mean);
        long run = 0;
        int part = 0;
        for (int index = 0; index < functions.Count; index++)
        {
            Item function = functions[index];
            function.Part = part;
            run += function.Text.Length;
            bool last = index == functions.Count - 1;
            if (!last &&
                ((run >= target * 3 / 4 && Hash(function.Name!) % (ulong)stride == 0) || run >= target * 5 / 4))
            {
                part++;
                run = 0;
            }
        }
        // A last part too small to be worth a process joins the one before it.
        if (part > 0 && run < target / 4)
        {
            foreach (Item function in functions)
            {
                if (function.Part == part)
                    function.Part = part - 1;
            }
            part--;
        }
        partCount = part + 1;
        return partCount > 1;
    }

    private static ulong Hash(string name)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(name), digest);
        return BitConverter.ToUInt64(digest);
    }

    // ───────────────────────────── reading the unit ─────────────────────────────

    /// <summary>The unit's top-level items in order, or null at anything this reader was not written for.</summary>
    private static List<Item>? Read(string text)
    {
        List<Item> items = [];
        int position = 0;
        while (position < text.Length)
        {
            int itemStart = position;
            int start = SkipTrivia(text, position);
            if (start < 0)
                return null; // a comment that never ends
            if (start >= text.Length)
            {
                // Comments and blank lines after the last item.
                items.Add(new Item { Kind = ItemKind.Other, Text = text[itemStart..], Start = text.Length - itemStart });
                break;
            }
            if (text[start] == '#')
            {
                int end = EndOfDirective(text, start);
                items.Add(new Item { Kind = ItemKind.Directive, Text = text[itemStart..end], Start = start - itemStart });
                position = end;
                continue;
            }

            // An item ends at a ';' outside brackets, or at the '}' closing a function's body.
            int depth = 0;
            int cursor = start;
            int bodyOpen = -1;
            char lastSignificant = '\0';
            int itemEnd = -1;
            while (cursor < text.Length)
            {
                char c = text[cursor];
                if (c == '"' || c == '\'')
                {
                    cursor = SkipLiteral(text, cursor);
                    if (cursor < 0)
                        return null;
                    lastSignificant = c;
                    continue;
                }
                if (c == '/' && cursor + 1 < text.Length && (text[cursor + 1] == '*' || text[cursor + 1] == '/'))
                {
                    cursor = SkipComment(text, cursor);
                    if (cursor < 0)
                        return null;
                    continue;
                }
                if (c == '#' && depth == 0 && AtLineStart(text, cursor))
                    return null; // a directive in the middle of a top-level declaration
                if (c is '(' or '[' or '{')
                {
                    if (c == '{' && depth == 0 && lastSignificant == ')')
                        bodyOpen = cursor;
                    depth++;
                }
                else if (c is ')' or ']' or '}')
                {
                    depth--;
                    if (depth < 0)
                        return null;
                    if (depth == 0 && c == '}' && bodyOpen >= 0)
                    {
                        itemEnd = cursor + 1;
                        break;
                    }
                }
                else if (c == ';' && depth == 0)
                {
                    itemEnd = cursor + 1;
                    break;
                }
                if (!char.IsWhiteSpace(c))
                    lastSignificant = c;
                cursor++;
            }
            if (itemEnd < 0)
                return null;
            // A comment after the item on its line goes with the next one, so the item's text ends at its ';' or '}'.

            string itemText = text[itemStart..itemEnd];
            Item? item = bodyOpen >= 0
                ? Function(itemText, start - itemStart, bodyOpen - itemStart)
                : Declaration(itemText, start - itemStart);
            if (item is null)
                return null;
            items.Add(item);
            position = itemEnd;
        }
        return items;
    }

    private static Item? Function(string text, int start, int bodyOpen)
    {
        string head = text[start..bodyOpen].TrimEnd();
        string? name = DeclaredFunctionName(head);
        if (name is null || HasWord(head, "typedef"))
            return null;
        return new Item { Kind = ItemKind.Function, Text = text, Start = start, Name = name, Head = head };
    }

    private static Item? Declaration(string text, int start)
    {
        string body = text[start..];
        if (StartsWithWord(body, "typedef"))
            return new Item { Kind = ItemKind.Typedef, Text = text, Start = start };
        int equals = TopLevelIndexOf(body, '=');
        string declarator = equals >= 0 ? body[..equals] : body[..body.LastIndexOf(';')];
        // A tag declaration (`struct S { … };`, `enum E { … };`) declares no object: every part repeats it.
        if (equals < 0 && (StartsWithWord(body, "struct") || StartsWithWord(body, "enum") || StartsWithWord(body, "union")) &&
            declarator.TrimEnd().EndsWith('}'))
            return new Item { Kind = ItemKind.Typedef, Text = text, Start = start };

        if (equals < 0 && DeclaredFunctionName(declarator) is { } function)
            return new Item { Kind = ItemKind.Prototype, Text = text, Start = start, Name = function };
        // Objects: one declarator each, `T name`, `T name[N]` or `struct { … } name`. A list of declarators or a
        // function pointer is beyond this reader.
        if (TopLevelIndexOf(body, ',') >= 0 || TopLevelIndexOf(declarator, '(') >= 0 && !OnlyAttributeParentheses(declarator))
            return null;
        string? name = LastIdentifier(StripTrailingBrackets(declarator));
        if (name is null)
            return null;
        if (HasWord(declarator, "extern"))
        {
            // Declared elsewhere already: every part needs it as written.
            return equals >= 0 ? null : new Item { Kind = ItemKind.Typedef, Text = text, Start = start };
        }
        return new Item { Kind = equals >= 0 ? ItemKind.Data : ItemKind.DataDeclaration, Text = text, Start = start, Name = name };
    }

    /// <summary>
    /// The name a declarator gives a function — the identifier before the first parameter list outside an
    /// attribute — or null when the text declares no function.
    /// </summary>
    private static string? DeclaredFunctionName(string declarator)
    {
        int index = 0;
        string? previous = null;
        while (index < declarator.Length)
        {
            char c = declarator[index];
            if (IsIdentifierStart(c))
            {
                int end = index;
                while (end < declarator.Length && IsIdentifierPart(declarator[end]))
                    end++;
                string word = declarator[index..end];
                index = end;
                if (word == "__attribute__")
                {
                    index = SkipBalanced(declarator, SkipSpaces(declarator, index));
                    if (index < 0)
                        return null;
                    previous = null;
                    continue;
                }
                previous = word;
                continue;
            }
            if (c == '(')
                return previous is null || IsKeyword(previous) ? null : previous;
            if (c is '[' or '=' or '{')
                return null;
            index++;
        }
        return null;
    }

    private static bool OnlyAttributeParentheses(string declarator)
    {
        int index = 0;
        while (index < declarator.Length)
        {
            int at = declarator.IndexOf("__attribute__", index, StringComparison.Ordinal);
            int paren = declarator.IndexOf('(', index);
            if (paren < 0)
                return true;
            if (at < 0 || at > paren)
                return false;
            index = SkipBalanced(declarator, SkipSpaces(declarator, at + "__attribute__".Length));
            if (index < 0)
                return false;
        }
        return true;
    }

    /// <summary>The declaration another part needs for a datum: the text before its initialiser, made <c>extern</c>.</summary>
    private static string ExternDeclaration(Item item)
    {
        string body = item.Text[item.Start..];
        int equals = TopLevelIndexOf(body, '=');
        string declarator = (equals >= 0 ? body[..equals] : body[..body.LastIndexOf(';')]).TrimEnd();
        return "extern " + Unstatic(declarator, dropInline: false).TrimStart() + ";";
    }

    /// <summary>The text with the words <c>static</c> (and <c>inline</c> if asked) taken out of its specifiers.</summary>
    private static string Unstatic(string text, bool dropInline)
    {
        // Only in the specifiers: up to the first bracket outside an attribute, where the declarator's own text begins.
        bool specifiers = true;
        StringBuilder builder = new(text.Length);
        int index = 0;
        while (index < text.Length)
        {
            if (specifiers && IsIdentifierStart(text[index]) && (index == 0 || !IsIdentifierPart(text[index - 1])))
            {
                int end = index;
                while (end < text.Length && IsIdentifierPart(text[end]))
                    end++;
                string word = text[index..end];
                if (word == "__attribute__")
                {
                    // `__attribute__((unused)) static long x`: its brackets do not end the specifiers.
                    int group = SkipBalanced(text, SkipSpaces(text, end));
                    int stop = group < 0 ? end : group;
                    builder.Append(text, index, stop - index);
                    index = stop;
                    continue;
                }
                if (word == "static" || dropInline && word is "inline" or "__inline__" or "__inline")
                {
                    index = end;
                    while (index < text.Length && text[index] == ' ')
                        index++;
                    continue;
                }
                builder.Append(word);
                index = end;
                continue;
            }
            if (text[index] is '(' or '{' or '=')
                specifiers = false;
            builder.Append(text[index]);
            index++;
        }
        return builder.ToString();
    }

    /// <summary>The names from <paramref name="names"/> that the text mentions as identifiers, outside comments and literals.</summary>
    private static HashSet<string> Identifiers(string text, int start, HashSet<string> names)
    {
        HashSet<string> found = new(StringComparer.Ordinal);
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = names.GetAlternateLookup<ReadOnlySpan<char>>();
        int index = start;
        while (index < text.Length)
        {
            char c = text[index];
            if (c == '"' || c == '\'')
            {
                index = SkipLiteral(text, index);
                if (index < 0)
                    return found;
                continue;
            }
            if (c == '/' && index + 1 < text.Length && (text[index + 1] == '*' || text[index + 1] == '/'))
            {
                index = SkipComment(text, index);
                if (index < 0)
                    return found;
                continue;
            }
            if (IsIdentifierStart(c))
            {
                int end = index + 1;
                while (end < text.Length && IsIdentifierPart(text[end]))
                    end++;
                if (lookup.TryGetValue(text.AsSpan(index, end - index), out string? name))
                    found.Add(name);
                index = end;
                continue;
            }
            index++;
        }
        return found;
    }

    // ───────────────────────────── lexing helpers ─────────────────────────────

    private static int SkipTrivia(string text, int index)
    {
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
                continue;
            }
            if (text[index] == '/' && index + 1 < text.Length && (text[index + 1] == '*' || text[index + 1] == '/'))
            {
                int next = SkipComment(text, index);
                if (next < 0)
                    return -1;
                index = next;
                continue;
            }
            break;
        }
        return index;
    }

    /// <summary>Past a comment starting at <paramref name="index"/>, or -1 if it never ends.</summary>
    private static int SkipComment(string text, int index)
    {
        if (text[index + 1] == '/')
        {
            int newline = text.IndexOf('\n', index);
            return newline < 0 ? text.Length : newline;
        }
        int end = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
        return end < 0 ? -1 : end + 2;
    }

    /// <summary>Past a string or character literal starting at <paramref name="index"/>, or -1 if it never ends.</summary>
    private static int SkipLiteral(string text, int index)
    {
        char quote = text[index];
        index++;
        while (index < text.Length)
        {
            char c = text[index];
            if (c == '\\')
            {
                index += 2;
                continue;
            }
            if (c == quote)
                return index + 1;
            if (c == '\n')
                return -1;
            index++;
        }
        return -1;
    }

    private static int EndOfDirective(string text, int index)
    {
        while (index < text.Length)
        {
            int newline = text.IndexOf('\n', index);
            if (newline < 0)
                return text.Length;
            int last = newline - 1;
            if (last >= 0 && text[last] == '\r')
                last--;
            if (last >= 0 && text[last] == '\\')
            {
                index = newline + 1;
                continue;
            }
            return newline + 1;
        }
        return text.Length;
    }

    private static bool AtLineStart(string text, int index)
    {
        for (int cursor = index - 1; cursor >= 0; cursor--)
        {
            if (text[cursor] == '\n')
                return true;
            if (text[cursor] is not (' ' or '\t'))
                return false;
        }
        return true;
    }

    private static int SkipSpaces(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
            index++;
        return index;
    }

    /// <summary>Past the bracketed group starting at <paramref name="index"/>, or -1.</summary>
    private static int SkipBalanced(string text, int index)
    {
        if (index >= text.Length || text[index] != '(')
            return -1;
        int depth = 0;
        for (int cursor = index; cursor < text.Length; cursor++)
        {
            if (text[cursor] == '(')
                depth++;
            else if (text[cursor] == ')' && --depth == 0)
                return cursor + 1;
        }
        return -1;
    }

    /// <summary>Where <paramref name="wanted"/> first appears outside brackets and literals, or -1.</summary>
    private static int TopLevelIndexOf(string text, char wanted)
    {
        int depth = 0;
        int index = 0;
        while (index < text.Length)
        {
            char c = text[index];
            if (c == '"' || c == '\'')
            {
                index = SkipLiteral(text, index);
                if (index < 0)
                    return -1;
                continue;
            }
            if (c == wanted && depth == 0)
                return index;
            if (c is '(' or '[' or '{')
                depth++;
            else if (c is ')' or ']' or '}')
                depth--;
            index++;
        }
        return -1;
    }

    private static string StripTrailingBrackets(string declarator)
    {
        string trimmed = declarator.TrimEnd();
        while (trimmed.EndsWith(']'))
        {
            int open = trimmed.LastIndexOf('[');
            if (open < 0)
                return trimmed;
            trimmed = trimmed[..open].TrimEnd();
        }
        // Attributes after the name.
        while (trimmed.EndsWith(')'))
        {
            int at = trimmed.LastIndexOf("__attribute__", StringComparison.Ordinal);
            if (at < 0)
                return trimmed;
            trimmed = trimmed[..at].TrimEnd();
        }
        return trimmed;
    }

    private static string? LastIdentifier(string text)
    {
        int end = text.Length;
        while (end > 0 && char.IsWhiteSpace(text[end - 1]))
            end--;
        int start = end;
        while (start > 0 && IsIdentifierPart(text[start - 1]))
            start--;
        if (start == end || !IsIdentifierStart(text[start]))
            return null;
        string word = text[start..end];
        return IsKeyword(word) ? null : word;
    }

    private static bool StartsWithWord(string text, string word) =>
        text.StartsWith(word, StringComparison.Ordinal) && (text.Length == word.Length || !IsIdentifierPart(text[word.Length]));

    private static bool HasWord(string text, string word)
    {
        int index = 0;
        while ((index = text.IndexOf(word, index, StringComparison.Ordinal)) >= 0)
        {
            bool before = index == 0 || !IsIdentifierPart(text[index - 1]);
            int after = index + word.Length;
            if (before && (after == text.Length || !IsIdentifierPart(text[after])))
                return true;
            index = after;
        }
        return false;
    }

    private static bool IsIdentifierStart(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_';

    private static bool IsIdentifierPart(char c) => IsIdentifierStart(c) || c is >= '0' and <= '9';

    private static bool IsKeyword(string word) => word is "void" or "char" or "short" or "int" or "long" or "float"
        or "double" or "signed" or "unsigned" or "const" or "volatile" or "static" or "extern" or "inline" or "struct"
        or "union" or "enum" or "typedef" or "return" or "sizeof" or "_Bool" or "bool" or "restrict";
}
