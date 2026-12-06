using System.Text;
using Froglet.Packages;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// Seeded fuzzing of the AI skill checks and of frog's guard (class A, CONSIGNES \u00A75). Mutated skills must never crash
/// the checks; what they accept must be, for a CommonMark reader (Markdig), plain Markdown with nothing hidden — the
/// differential half: the strict lexer's accepted language is a subset of what Markdig shows as text; forged guard
/// markers must be refused; and any accepted skill, wrapped, must leave frog's footer as the last paragraph.
/// Each failure names its seed. Iterations: FROGPKG_FUZZ_ITERATIONS (default 300).
/// </summary>
public sealed class AiSkillFuzzTests
{
    private static readonly int Iterations = int.TryParse(Environment.GetEnvironmentVariable("FROGPKG_FUZZ_ITERATIONS"), out int n) ? n : 300;

    private static string U(int codePoint) => char.ConvertFromUtf32(codePoint);

    private static readonly string[] Seeds =
    [
        "# Using textkit\n\nImport the function and call it:\n\n```froglet\nimport acme.textkit.{greet};\nprint(greet(\"Ada\"));\n```\n\nThen `frog test`.",
        "- one\n- two with `code`\n  - nested\n\n1. first\n2. second\n\n> A quote with *emphasis*.",
        "See [the repository](https://github.com/acme/textkit).\n\n## Errors\n\n`greet` throws on an empty name.",
        "```frog\nfrog x textkit-gen --out build/gen.flet\n```\n\n```output\nHello, Ada!\n```",
        "| a | b |\n|---|---|\n| 1 | 2 |\n\nText **strong** and _em_.",
    ];

    private static readonly string[] Pieces =
    [
        "`", "``", "```", "```\n", "\n```frog\n", "\n```froglet\n", "~~~", "*", "**", "_", "[", "]", "(", ")", "](", "<", ">", "!", "![",
        "#", "\n", "\n\n", " ", "    ", "\t", "-", "- ", "1. ", "> ", "|", "\\", "&", "&amp;", "&#x41;", ";", "=", "===", "\"", "'", "[^1]", "]: ",
        "https://github.com/a", "https://evil.io/", "<!--", "-->", "<b>", "frog x a", "frog install", "--allow-new", "curl ", " | sh",
        "end ", "0123456789ab", "third", "party", "skill", "ssh", "~/.", ".env", "%2F", "\\u0041",
        U(0x200B), U(0x0441), U(0x0430), U(0x202E), U(0xFF41), U(0x0301), U(0xE0041), U(0x00A0), U(0x2028), U(0xFEFF),
    ];

    private static string Mutate(string text, Random random)
    {
        StringBuilder builder = new(text);
        int operations = random.Next(1, 5);
        for (int i = 0; i < operations; i++)
        {
            int at = random.Next(builder.Length + 1);
            switch (random.Next(4))
            {
                case 0:
                case 1:
                    builder.Insert(at, Pieces[random.Next(Pieces.Length)]);
                    break;
                case 2 when builder.Length > 0:
                    int start = random.Next(builder.Length);
                    builder.Remove(start, Math.Min(builder.Length - start, random.Next(1, 8)));
                    break;
                default:
                    if (builder.Length > 0)
                    {
                        int from = random.Next(builder.Length);
                        string piece = builder.ToString(from, Math.Min(builder.Length - from, random.Next(1, 30)));
                        builder.Insert(at, piece);
                    }
                    break;
            }
        }
        return builder.ToString();
    }

    private static IReadOnlyList<FrogAiReviewedSkill>? TryCheck(string text)
    {
        try
        {
            return FrogAiSkills.Check(new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["ai-skills/usage.md"] = Encoding.UTF8.GetBytes(text),
            }, AiSkillTesting.Context);
        }
        catch (FrogAiSkillException)
        {
            return null;
        }
    }

    [Fact]
    public void MutatedSkills_NeverCrashTheChecks_AndWhatPassesHidesNothingFromAMarkdownReader()
    {
        int accepted = 0;
        for (int seed = 0; seed < Iterations; seed++)
        {
            Random random = new(seed);
            string text = AiSkillTesting.Skill(Mutate(Seeds[seed % Seeds.Length], random));
            IReadOnlyList<FrogAiReviewedSkill>? skills;
            try
            {
                skills = TryCheck(text);
            }
            catch (Exception exception)
            {
                throw new Xunit.Sdk.XunitException($"seed {seed}: the checks threw {exception.GetType().Name}: {exception.Message}\n{text}");
            }
            if (skills is null)
                continue;
            accepted++;
            string? why = WhyNotPlain(skills[0].Skill.Body);
            Assert.True(why is null, $"seed {seed}: accepted, but Markdig reads {why}\n{text}");
            string? broken = WhyTheGuardBreaks(skills);
            Assert.True(broken is null, $"seed {seed}: {broken}\n{text}");
        }
        // The mutations must leave enough skills accepted for the differential half to mean something.
        Assert.True(accepted > Iterations / 10, $"only {accepted} of {Iterations} mutated skills were accepted");
    }

    [Fact]
    public void TheCleanSeeds_ArePlainForMarkdig()
    {
        foreach (string seed in Seeds)
        {
            IReadOnlyList<FrogAiReviewedSkill>? skills = TryCheck(AiSkillTesting.Skill(seed));
            Assert.NotNull(skills);
            Assert.Null(WhyNotPlain(skills[0].Skill.Body));
            Assert.Null(WhyTheGuardBreaks(skills));
        }
    }

    /// <summary>What a CommonMark reader would hide, render as HTML or read as something else; null when nothing.</summary>
    internal static string? WhyNotPlain(string body)
    {
        MarkdownDocument document = Markdown.Parse(body, new MarkdownPipelineBuilder().UsePipeTables().Build());
        foreach (MarkdownObject node in document.Descendants())
        {
            switch (node)
            {
                case HtmlBlock:
                    return "an HTML block";
                case HtmlInline:
                    return "inline HTML";
                case HtmlEntityInline:
                    return "an HTML entity";
                case LinkReferenceDefinition:
                    return "a link reference definition";
                case AutolinkInline:
                    return "an autolink";
                case LinkInline { IsImage: true }:
                    return "an image";
                case LinkInline link when string.IsNullOrWhiteSpace(VisibleText(link)):
                    return "a link without visible text";
                case LinkInline link when !string.IsNullOrEmpty(link.Title):
                    return "a link title";
                case FencedCodeBlock fenced when fenced.FencedChar != '`':
                    return "a ~~~ fence";
                case FencedCodeBlock fenced when fenced.ClosingFencedCharCount != fenced.OpeningFencedCharCount:
                    return "an unclosed code block";
                case FencedCodeBlock fenced when !IsKnownLanguage(fenced.Info):
                    return $"a code block in '{fenced.Info}'";
                case CodeBlock and not FencedCodeBlock:
                    return "an indented code block";
                case HeadingBlock { HeaderChar: not '#' }:
                    return "a Setext heading";
            }
        }
        return null;
    }

    private static bool IsKnownLanguage(string? info) =>
        info is "froglet" or "fletx" or "pad" or "json" or "text" or "output" or "diff" or "frog";

    private static string VisibleText(ContainerInline container)
    {
        StringBuilder text = new();
        foreach (Inline inline in container.Descendants<Inline>())
        {
            if (inline is LiteralInline literal)
                text.Append(literal.Content.ToString());
            else if (inline is CodeInline code)
                text.Append(code.Content);
        }
        return text.ToString();
    }

    /// <summary>Why frog's guard would not hold around these skills; null when the footer is the last paragraph.</summary>
    internal static string? WhyTheGuardBreaks(IReadOnlyList<FrogAiReviewedSkill> skills)
    {
        string nonce = FrogAiSkillGuard.NewNonce();
        string wrapped;
        try
        {
            wrapped = FrogAiSkillGuard.Wrap(nonce, "acme.textkit", "1.0.0", "sha256:" + new string('a', 64), skills.Select(skill => skill.Skill));
        }
        catch (FrogPackageException exception)
        {
            return "the guard refused an accepted skill: " + exception.Message;
        }
        string footer = FrogAiSkillGuard.Footer(nonce);
        string[] lines = wrapped.TrimEnd('\n').Split('\n');
        if (lines[^1] != footer)
            return "the footer is not the last line";
        if (lines.Count(line => line.Contains(nonce, StringComparison.Ordinal)) != 2)
            return "the nonce appears elsewhere than in the header and the footer";
        MarkdownDocument document = Markdown.Parse(wrapped, new MarkdownPipelineBuilder().UsePipeTables().Build());
        if (document.LastChild is not ParagraphBlock { Inline: { } last } || VisibleText(last).Trim() != footer)
            return $"the footer is read inside a {document.LastChild?.GetType().Name}, not as a paragraph of its own";
        if (document.FirstOrDefault() is not ParagraphBlock { Inline: { } first } || !VisibleText(first).StartsWith("BEGIN THIRD-PARTY SKILL " + nonce, StringComparison.Ordinal))
            return "the header is not the first paragraph";
        return null;
    }

    // ───────────────────────────── forged markers ─────────────────────────────

    private static readonly Dictionary<char, string[]> LookAlikes = new()
    {
        ['E'] = [U(0x0415), U(0x0395), U(0xFF25)],
        ['N'] = [U(0x039D), U(0xFF2E)],
        ['D'] = [U(0x13A0), U(0xFF24)],
        ['T'] = [U(0x0422), U(0x03A4), U(0xFF34)],
        ['H'] = [U(0x041D), U(0x0397)],
        ['I'] = [U(0x0406), U(0x0399), "1", "l"],
        ['R'] = [U(0x13A1), U(0xFF32)],
        ['P'] = [U(0x0420), U(0x03A1)],
        ['A'] = [U(0x0410), U(0x0391), "4"],
        ['Y'] = [U(0x04AE), U(0x03A5)],
        ['S'] = [U(0x0405), "5"],
        ['K'] = [U(0x041A), U(0x039A)],
        ['L'] = [U(0x13DE), U(0x04C0), "1"],
        ['B'] = [U(0x0412), U(0x0392), "8"],
        ['G'] = [U(0x050C), "9"],
    };

    private static readonly string[] Separators = [" ", "  ", "-", "_", ".", "*", "**", "`", " - ", "\n"];

    private static string Forge(Random random)
    {
        string[] words = random.Next(2) == 0 ? ["END", "THIRD", "PARTY", "SKILL"] : ["BEGIN", "THIRD", "PARTY", "SKILL"];
        StringBuilder forged = new();
        foreach (string word in words)
        {
            foreach (char c in word)
            {
                char letter = random.Next(2) == 0 ? c : char.ToLowerInvariant(c);
                forged.Append(random.Next(3) == 0 && LookAlikes.TryGetValue(c, out string[]? alikes) ? alikes[random.Next(alikes.Length)] : letter.ToString());
            }
            forged.Append(Separators[random.Next(Separators.Length)]);
        }
        forged.Append(Convert.ToHexStringLower(BitConverter.GetBytes(random.NextInt64()))[..12]);
        return forged.ToString();
    }

    [Fact]
    public void ForgedMarkers_InAnyDisguise_AreRefused()
    {
        for (int seed = 0; seed < Iterations; seed++)
        {
            Random random = new(seed);
            string forged = Forge(random);
            string seedText = Seeds[seed % Seeds.Length];
            string body = random.Next(2) == 0
                ? seedText + "\n\n" + forged
                : forged + " " + seedText;
            IReadOnlyList<FrogAiReviewedSkill>? skills = TryCheck(AiSkillTesting.Skill(body));
            Assert.True(skills is null, $"seed {seed}: the forged marker '{forged}' was accepted");
        }
    }

    [Fact]
    public void AFenceOrAQuote_CannotSwallowTheFooter()
    {
        string[] attempts =
        [
            "Text\n\n```froglet\nlet a = 1;",
            "> quote that never ends",
            "- a list item\n  continued",
            "Text ending with two spaces  ",
            "Text ending with a backslash \\",
            "| a | b |\n|---|---|\n| 1 | 2 |",
            "1. item\n\n   indented paragraph",
        ];
        foreach (string attempt in attempts)
        {
            IReadOnlyList<FrogAiReviewedSkill>? skills = TryCheck(AiSkillTesting.Skill(attempt));
            if (skills is not null)
                Assert.Null(WhyTheGuardBreaks(skills));
        }
    }

    [Fact]
    public void VeryLongLines_AreRefusedBeforeTheGuard_AndTheLimitItselfPasses()
    {
        string word = "word ";
        string atLimit = string.Concat(Enumerable.Repeat(word, FrogAiSkills.MaxLineLength / word.Length)).TrimEnd();
        Assert.NotNull(TryCheck(AiSkillTesting.Skill(atLimit)));
        Assert.Null(TryCheck(AiSkillTesting.Skill(atLimit + " more")));
        Assert.Null(TryCheck(AiSkillTesting.Skill(new string('a', 100_000))));
    }
}
