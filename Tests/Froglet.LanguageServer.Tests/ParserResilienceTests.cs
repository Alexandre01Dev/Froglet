using Froglet.Syntax;
using Xunit;

namespace Froglet.LanguageServer.Tests;

/// <summary>
/// Increment 4: the parser must survive code that is being typed.
/// </summary>
/// <remarks>
/// <para>
/// A batch compiler may give up on the first error. A language server may not: completion and
/// hover are wanted precisely at the moment the code is incomplete. The contract this file
/// enforces is deliberately narrow and absolute — for <b>any</b> input, parsing must
/// <b>terminate</b>, <b>never throw</b>, and <b>produce a tree</b>.
/// </para>
/// <para>
/// What the tree contains is a separate, softer question, checked only where a feature depends
/// on it — <c>x.</c> in particular, which is where completion lives.
/// </para>
/// </remarks>
public sealed class ParserResilienceTests
{
    /// <summary>How long a single parse is allowed to take before it counts as hung.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Fragments of the kind that exist for a few hundred milliseconds while someone types.
    /// </summary>
    /// <remarks>
    /// Every one of these is a state a real buffer passes through, not a hostile input. They
    /// are the reason the parser cannot be allowed to throw.
    /// </remarks>
    public static TheoryData<string, string> BrokenFragments() => new()
    {
        { "member access with nothing after the dot", "x." },
        { "member access inside a condition", "if (x." },
        { "chained member access, unfinished", "joueur.position." },
        { "call with no arguments and no closing", "print(" },
        { "call with a trailing comma", "print(a," },
        { "unclosed string", "print(\"bonjour" },
        { "unclosed string with accents", "print(\"héros 🐸" },
        { "unclosed block", "fun f() {" },
        { "unclosed block with a statement", "fun f() {\n  var x = 1" },
        { "parameter list interrupted", "fun f(" },
        { "parameter list with a brace instead", "fun f( {" },
        { "class with no body", "class Grenouille" },
        { "class body left open", "class Grenouille {" },
        { "binary operator with no right operand", "var x = 1 +" },
        { "assignment with no value", "var x =" },
        { "declaration with no name", "var" },
        { "if with no condition", "if (" },
        { "if with an empty condition", "if ()" },
        { "while with no body", "while (vrai)" },
        { "for with nothing in it", "for (" },
        { "index with no closing bracket", "liste[0" },
        { "empty index", "liste[]" },
        { "list literal left open", "var l = [1, 2," },
        { "import with nothing after it", "import" },
        { "import with a trailing dot", "import moteur." },
        { "stray closing brace", "}" },
        { "stray closing parenthesis", ")" },
        { "only an operator", "+" },
        { "only a dot", "." },
        { "nothing but separators", ";;;\n\n;;" },
        { "empty document", "" },
        { "lone accented identifier", "héros" },
        { "lone emoji", "🐸" },
        { "an emoji where an identifier belongs", "var 🐸 =" },
        { "deeply nested and unclosed", "((((((((((" },
        { "deeply nested braces, unclosed", "{{{{{{{{{{" },
        { "return with nothing", "return" },
        { "annotation with nothing", "@" },
        { "else with no if", "else {}" },
        { "an unfinished range", "for (i in 0.." },
    };

    /// <summary>Parses on a worker so that a hang is a test failure rather than a hung suite.</summary>
    // VSTHRD002: blocking is the point — an unbounded wait would hang the whole run instead of
    // reporting the fragment that hung. There is no synchronisation context to deadlock on.
#pragma warning disable VSTHRD002
    private static SyntaxTree ParseWithinBudget(string text, string label)
    {
        Task<SyntaxTree> parse = Task.Run(() => SyntaxTree.Parse(text, "<corpus>"));

        if (!parse.Wait(Budget))
            Assert.Fail($"Parsing did not terminate within {Budget.TotalSeconds:F0} s: {label}");

        return parse.Result;
    }
#pragma warning restore VSTHRD002

    [Theory]
    [MemberData(nameof(BrokenFragments))]
    public void Broken_fragments_parse_without_throwing_or_hanging(string label, string source)
    {
        SyntaxTree tree = ParseWithinBudget(source, label);

        Assert.NotNull(tree.Root);
        // Diagnostics are expected and welcome; a crash is not.
        Assert.NotNull(tree.Diagnostics);
    }

    [Fact]
    public void Typing_a_real_example_character_by_character_never_breaks_the_parser()
    {
        // Every prefix of a real file is a state that buffer genuinely passes through.
        string source = File.ReadAllText(
            Path.Combine(Harness.RepositoryLayout.Root, "Examples", "Froglet", "hello.flet"));

        for (int length = 0; length <= source.Length; length++)
        {
            // Do not cut a surrogate pair in half: no editor would ever send that.
            if (length > 0 && length < source.Length
                && char.IsHighSurrogate(source[length - 1]) && char.IsLowSurrogate(source[length]))
            {
                continue;
            }

            SyntaxTree tree = ParseWithinBudget(source[..length], $"prefix of length {length}");
            Assert.NotNull(tree.Root);
        }
    }

    [Fact]
    public void Typing_a_class_heavy_example_character_by_character_never_breaks_the_parser()
    {
        string source = File.ReadAllText(
            Path.Combine(Harness.RepositoryLayout.Root, "Examples", "Froglet", "classes.flet"));

        for (int length = 0; length <= source.Length; length++)
        {
            SyntaxTree tree = ParseWithinBudget(source[..length], $"prefix of length {length}");
            Assert.NotNull(tree.Root);
        }
    }

    [Fact]
    public void A_dot_with_nothing_after_it_still_yields_a_member_access()
    {
        // This is the single most important shape in the whole increment: it is what
        // completion attaches to. Without it, "x." offers nothing at the exact moment the
        // user asked for everything.
        SyntaxTree tree = ParseWithinBudget("joueur.", "member access");

        MemberAccessExpressionSyntax? access = FindFirst<MemberAccessExpressionSyntax>(tree.Root);

        Assert.NotNull(access);
        Assert.Equal(SyntaxKind.DotToken, access.DotToken.Kind);
        // The name is a synthetic, empty token: the place completion will fill in.
        Assert.Equal(SyntaxKind.IdentifierToken, access.NameToken.Kind);
        Assert.Equal(string.Empty, access.NameToken.Text);
    }

    [Fact]
    public void A_dot_inside_an_unfinished_condition_still_yields_a_member_access()
    {
        SyntaxTree tree = ParseWithinBudget("if (joueur.", "member access in a condition");

        MemberAccessExpressionSyntax? access = FindFirst<MemberAccessExpressionSyntax>(tree.Root);

        Assert.NotNull(access);
        Assert.Equal(string.Empty, access.NameToken.Text);
    }

    [Fact]
    public void Every_broken_fragment_reports_at_least_one_diagnostic_or_parses_cleanly()
    {
        // A silent wrong parse is worse than an error: it makes the editor confidently wrong.
        foreach ((string label, string source) in BrokenFragments()
            .Select(row => ((string)row[0], (string)row[1])))
        {
            SyntaxTree tree = ParseWithinBudget(source, label);

            if (tree.Diagnostics.Count == 0 && source.Trim().Length > 0 && source.Trim() != ";;;")
            {
                // Only genuinely valid fragments may be diagnostic-free; note which ones are.
                Assert.True(
                    IsPlausiblyValid(source),
                    $"'{label}' produced no diagnostic yet is not valid Froglet: {source}");
            }
        }
    }

    /// <summary>
    /// Fragments that are, in fact, syntactically valid Froglet.
    /// </summary>
    /// <remarks>
    /// The corpus was written as "broken things people type", and measurement corrected it:
    /// a bare <c>return</c> is legal syntax, and a lone identifier is a complete expression
    /// statement. Recording that here beats loosening the assertion until it proves nothing.
    /// </remarks>
    private static bool IsPlausiblyValid(string source) =>
        source.Trim() is "héros" or "🐸" or "return" or "" or ";;;\n\n;;";

    [Fact]
    public void Mutating_real_examples_at_random_never_breaks_the_parser()
    {
        // The hand-written corpus above covers the shapes we thought of. This covers the ones
        // we did not: take every Froglet example in the repository and damage it the way an
        // editor session does — truncate, delete a character, duplicate one, insert a stray
        // delimiter — then insist the parser still comes back with a tree.
        //
        // Seeded, so a failure is reproducible rather than a story about a bad afternoon.
        Random random = new(20260729);
        // Strings rather than chars: the frog is a surrogate pair, and inserting half of one
        // is not something an editor does.
        string[] intruders = [".", "(", ")", "{", "}", "[", "]", ",", ";", "\"", "'", "+", "=", "é", "🐸"];

        string[] examples = Directory.GetFiles(
            Path.Combine(Harness.RepositoryLayout.Root, "Examples", "Froglet"), "*.flet",
            SearchOption.AllDirectories);

        Assert.NotEmpty(examples);
        int cases = 0;

        foreach (string example in examples)
        {
            string source = File.ReadAllText(example);
            if (source.Length < 2)
                continue;

            for (int attempt = 0; attempt < 120; attempt++)
            {
                int position = random.Next(source.Length);
                string mutated = random.Next(4) switch
                {
                    0 => source[..position],
                    1 => source.Remove(position, 1),
                    2 => source.Insert(position, source[position].ToString()),
                    _ => source.Insert(position, intruders[random.Next(intruders.Length)]),
                };

                SyntaxTree tree = ParseWithinBudget(
                    mutated, $"{Path.GetFileName(example)} mutated at {position} (attempt {attempt})");
                Assert.NotNull(tree.Root);
                cases++;
            }
        }

        // Guard against the loop silently doing nothing.
        Assert.True(cases > 1000, $"only {cases} mutations were exercised");
    }

    [Fact]
    public void RecordsAndWithUpdatesAreContextualWithoutReservingExistingIdentifiers()
    {
        SyntaxTree tree = SyntaxTree.Parse("""
            fun record(value: Int): Int { return value; }
            var with = 1;
            record Person { name: String }
            var ada = Person(name: "Ada");
            var grace = ada with { name: "Grace" };
            """);

        Assert.Empty(tree.Diagnostics);
        Assert.IsType<FunctionDeclarationSyntax>(tree.Root.Statements[0]);
        Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[1]);
        Assert.IsType<RecordDeclarationSyntax>(tree.Root.Statements[2]);
        Assert.IsType<RecordWithExpressionSyntax>(
            Assert.IsType<VariableDeclarationSyntax>(tree.Root.Statements[4]).Initializer);
    }

    [Fact]
    public void Every_node_of_a_broken_tree_can_be_walked()
    {
        // A tree nothing can traverse is no better than no tree. Everything from increment 5
        // onward walks children, including through the synthetic nodes error recovery invents.
        foreach ((_, string source) in BrokenFragments()
            .Select(row => ((string)row[0], (string)row[1])))
        {
            SyntaxTree tree = ParseWithinBudget(source, source);

            int visited = tree.Root.DescendantsAndSelf().Count();
            Assert.True(visited >= 1);
        }
    }

    private static T? FindFirst<T>(SyntaxNode node) where T : SyntaxNode
    {
        if (node is T match)
            return match;

        foreach (SyntaxNode child in node.GetChildren())
        {
            T? found = FindFirst<T>(child);
            if (found is not null)
                return found;
        }

        return null;
    }
}
