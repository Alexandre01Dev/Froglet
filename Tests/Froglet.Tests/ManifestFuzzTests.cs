using System.Diagnostics;
using System.Text;
using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Seeded fuzzing of project.pad's readers (Docs/MANIFEST.md): mutations of real manifests in both formats and
/// hostile inputs. Whatever the text, reading it never throws, never takes long, and every diagnostic points inside
/// it; a migration that succeeds is stable. The seeds are fixed, so a failure reproduces.
/// </summary>
public sealed class ManifestFuzzTests
{
    private const int Iterations = 3000;

    private static readonly string[] Seeds =
    [
        """
        // project.pad
        project ecs {
            version     = "0.1.0"
            froglet     = "0.1"
            description = "An entity-component-system"
            authors     = ["Ada", "Grace"]
            include std, core
            features { core.ecs = [runtime, native] }
            startup { file = "main.flet", function = main }
            dependencies { json = "^1.2.0", text = ">=0.3.0 <0.5.0" }
            native m, kernel32
            native fnv { source = "c", files = ["fnv.c"], defines = ["X=1"] }
            native lib { osx-arm64 = "native/lib.dylib"; win-x64 { url = "https://example.org/lib.dll", sha256 = "00" } }
            upstream { url = "https://example.org/x", version = "1.0.0" }
            blackbox { enabled = true, hitch = 50 }
            platforms desktop, mobile
            capability camera "Scans receipts."
            app { id = "dev.frog.ecs", orientation = [portrait], scheme = ["ecs", "frog"] }
            ios { min-os = "26.0", devices = [phone, tablet] }
            web route "/" index
        }
        """,
        """
        # The line format
        name ecs   # its name
        version 0.1.0
        description An entity-component-system
        author Ada
        include std
        feature core.ecs runtime native
        startup main.flet function main
        dependency json ^1.2.0
        native m
        native fnv source c fnv.c -DX=1
        upstream https://example.org/x 1.0.0
        blackbox on hitch 50
        platforms desktop mobile
        capability camera "Scans receipts."
        app id dev.frog.ecs
        ios min-os 26.0
        """,
    ];

    private static readonly string[] Fragments =
    [
        "{", "}", "[", "]", "=", ",", ";", "\"", "\\", "\n", "\r\n", " ", "\t", "//", "/*", "*/", "#", "${", "project",
        "dependencies", "native", "app", "ios", "startup", "features", "blackbox", "-", ".", "0", "1.2", "true", "x",
        "é", "🐸", "\0", ((char)0x2028).ToString(), ((char)0xFEFF).ToString(), "30ms", "@", "$", "`",
    ];

    [Fact]
    public void MutatedManifestsNeverThrowAndKeepTheirDiagnosticsInside()
    {
        Random random = new(20261205);
        Stopwatch slowest = new();
        TimeSpan worst = TimeSpan.Zero;
        for (int iteration = 0; iteration < Iterations; iteration++)
        {
            string text = Mutate(random, Seeds[iteration % Seeds.Length]);
            slowest.Restart();
            Check(text);
            if (slowest.Elapsed > worst)
                worst = slowest.Elapsed;
        }
        Assert.True(worst < TimeSpan.FromSeconds(2), $"the slowest input took {worst}");
    }

    [Theory]
    [InlineData(200_000, "{")]
    [InlineData(200_000, "[")]
    [InlineData(100_000, "x = ")]
    [InlineData(100_000, "native a, ")]
    [InlineData(50_000, "\"")]
    [InlineData(50_000, "/*")]
    public void HostileRepetitionsStayFastAndBounded(int count, string fragment)
    {
        foreach (string prefix in new[] { "project p {\n", "" })
        {
            string text = prefix + string.Concat(Enumerable.Repeat(fragment, count));
            Stopwatch watch = Stopwatch.StartNew();
            Check(text);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{count} × '{fragment}' took {watch.Elapsed}");
        }
    }

    [Fact]
    public void ALongStringIsRefusedNotStored()
    {
        string text = "project p {\n    description = \"" + new string('a', 200_000) + "\"\n}\n";
        DiagnosticBag diagnostics = new();
        FletManifestSyntax.Parse(SourceText.From(text, $"{FletProjectManifest.DefaultFileName}"), diagnostics);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == FletManifestSyntax.LimitCode);
    }

    private static void Check(string text)
    {
        bool block = FletManifestSyntax.IsBlock(text);
        bool empty = FletManifestSyntax.IsEmpty(text);
        // Blanks and comments only can never start with the 'project' keyword.
        Assert.False(block && empty);

        DiagnosticBag diagnostics = new();
        FletManifestSyntax.Parse(SourceText.From(text, $"{FletProjectManifest.DefaultFileName}"), diagnostics);
        AssertInside(text, diagnostics);

        // The legacy warning stays inside the text and, on a block, underlines its 'project' keyword.
        foreach (string path in new[] { FletProjectManifest.DefaultFileName, FletProjectManifest.LegacyFileName })
        {
            if (FletManifestMigration.LegacyWarning(text, path) is not { } warning)
            {
                Assert.True((block || empty) && path == FletProjectManifest.DefaultFileName);
                continue;
            }
            AssertInside(text, [warning]);
            if (block)
                Assert.Equal("project", text.Substring(warning.Span.Start, warning.Span.Length));
        }

        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text);
        AssertInside(text, result.Diagnostics);
        Assert.Equal(block || empty ? FletManifestFormat.Block : FletManifestFormat.Lines, result.Format);
        if (empty)
            Assert.True(result.IsSuccess);

        FletManifestMigrationResult migration = FletManifestMigration.Migrate(text, $"{FletProjectManifest.DefaultFileName}");
        if (block || empty)
        {
            Assert.True(migration.IsSuccess);
            Assert.False(migration.Changed);
            return;
        }
        if (!migration.IsSuccess || !migration.Changed)
            return;
        // A conversion that was written is a valid block giving the same manifest, and converting it again changes nothing.
        FletProjectManifestResult converted = FletProjectManifest.ParsePackageManifest(migration.Text!);
        Assert.True(converted.IsSuccess, migration.Text);
        Assert.Equal(FletManifestFormat.Block, converted.Format);
        Assert.Equal(FletManifestMigration.Fingerprint(result.Manifest!), FletManifestMigration.Fingerprint(converted.Manifest!));
        Assert.False(FletManifestMigration.Migrate(migration.Text!, $"{FletProjectManifest.DefaultFileName}").Changed);
    }

    private static void AssertInside(string text, IEnumerable<Diagnostic> diagnostics)
    {
        foreach (Diagnostic diagnostic in diagnostics)
        {
            Assert.InRange(diagnostic.Span.Start, 0, text.Length);
            Assert.InRange(diagnostic.Span.End, diagnostic.Span.Start, text.Length);
            Assert.False(string.IsNullOrWhiteSpace(diagnostic.Message));
        }
    }

    private static string Mutate(Random random, string seed)
    {
        StringBuilder text = new(seed);
        int edits = 1 + random.Next(6);
        for (int edit = 0; edit < edits; edit++)
        {
            int at = random.Next(text.Length + 1);
            switch (random.Next(5))
            {
                case 0:
                    text.Insert(at, Fragments[random.Next(Fragments.Length)]);
                    break;
                case 1:
                    if (text.Length > 0)
                        text.Remove(Math.Min(at, text.Length - 1), Math.Min(1 + random.Next(12), text.Length - Math.Min(at, text.Length - 1)));
                    break;
                case 2:
                    if (text.Length > 0)
                        text[Math.Min(at, text.Length - 1)] = (char)random.Next(0x20, 0x7F);
                    break;
                case 3:
                {
                    // A line copied elsewhere: repeated keys, blocks inside blocks.
                    string[] lines = text.ToString().Split('\n');
                    string line = lines[random.Next(lines.Length)];
                    text.Insert(at, line + "\n");
                    break;
                }
                default:
                    text.Insert(at, (char)random.Next(0, 0x3000));
                    break;
            }
        }
        return text.ToString();
    }
}
