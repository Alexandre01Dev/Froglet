using Froglet.ProjectSystem;
using System.IO.Compression;
using System.Net;
using System.Text;
using Froglet.Packages;
using Froglet.Registry.Security;
using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// Seeded random input for every reader of untrusted data (CONSIGNES §5): the .frogpkg archive (listing, extraction,
/// reading, describing, documenting), the package JSON, the signature header, Markdown, and the server's publish
/// route. Each run is reproducible from its seed; a failure names the seed and the iteration.
/// Iterations: FROGPKG_FUZZ_ITERATIONS (default 300 per reader, so the suite stays quick; the night run sets more).
/// </summary>
public sealed class FuzzTests
{
    private static readonly int Iterations = int.TryParse(Environment.GetEnvironmentVariable("FROGPKG_FUZZ_ITERATIONS"), out int n) ? n : 300;

    private static byte[] ValidArchive()
    {
        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, $"{FletProjectManifest.DefaultFileName}", "name fuzz\nversion 1.0.0\nlicense MIT\ndescription Fuzzed\nkeywords a b\n");
            Write(zip, "fuzz.flet", "/// Doc.\nexport fun f(a: Int): Int { return a; }\nexport record R { x: Int }\n");
            Write(zip, "fuzz/sub.flet", "export enum E { A, B }\n");
            Write(zip, "README.md", "# Fuzz\n\n[x](https://ok.example)\n");
        }
        return stream.ToArray();

        static void Write(ZipArchive zip, string name, string text)
        {
            using Stream output = zip.CreateEntry(name).Open();
            output.Write(Encoding.UTF8.GetBytes(text));
        }
    }

    /// <summary>Flips, inserts, deletes and splices bytes, favouring the zip structures' magic numbers and lengths.</summary>
    internal static byte[] Mutate(byte[] valid, Random random)
    {
        List<byte> bytes = [.. valid];
        int edits = 1 + random.Next(8);
        byte[][] fragments = ["PK\u0001\u0002"u8.ToArray(), "PK\u0003\u0004"u8.ToArray(), "PK\u0005\u0006"u8.ToArray(), "../"u8.ToArray(),
            [0xff, 0xff, 0xff, 0xff], [0, 0, 0, 0], [0xff, 0xff], "\\"u8.ToArray(), ":"u8.ToArray()];
        for (int edit = 0; edit < edits && bytes.Count > 0; edit++)
        {
            int at = random.Next(bytes.Count);
            switch (random.Next(5))
            {
                case 0: bytes[at] ^= (byte)(1 << random.Next(8)); break;
                case 1: bytes[at] = (byte)random.Next(256); break;
                case 2: bytes.RemoveRange(at, Math.Min(bytes.Count - at, 1 + random.Next(16))); break;
                case 3: bytes.InsertRange(at, fragments[random.Next(fragments.Length)]); break;
                default:
                    byte[] chunk = new byte[1 + random.Next(32)];
                    random.NextBytes(chunk);
                    bytes.InsertRange(at, chunk);
                    break;
            }
        }
        return [.. bytes];
    }

    private static void Expect(Action action, int seed, int iteration, params Type[] allowed)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (allowed.Any(type => type.IsInstanceOfType(exception)))
        {
            // A refusal with a message: what untrusted input deserves.
        }
        catch (Exception exception)
        {
            Assert.Fail($"seed {seed}, iteration {iteration}: {exception.GetType().Name}: {exception.Message}");
        }
    }

    [Fact]
    public void ArchiveReadersOnlyEverRefuseWithAMessage()
    {
        const int Seed = 20261202;
        Random random = new(Seed);
        byte[] valid = ValidArchive();
        string root = Path.Combine(Path.GetTempPath(), "fuzz-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            for (int iteration = 0; iteration < Iterations; iteration++)
            {
                byte[] input = Mutate(valid, random);
                Expect(() => FrogArchive.ListEntries(input), Seed, iteration, typeof(FrogPackageException));
                Expect(() => FrogArchive.ReadManifestText(input), Seed, iteration, typeof(FrogPackageException));
                Expect(() => FrogArchive.ReadTextEntries(input, _ => true, _ => 1 << 20, 1 << 22), Seed, iteration, typeof(FrogPackageException));
                Expect(() => FrogFolderRegistry.Describe(input, out _), Seed, iteration, typeof(FrogPackageException));
                Expect(() => FrogDocModel.FromArchive(input).ToJson(), Seed, iteration, typeof(FrogPackageException));
                string target = Path.Combine(root, "out", "pkg");
                Expect(() => FrogArchive.ExtractTo(input, target), Seed, iteration, typeof(FrogPackageException));
                // Whatever happened, nothing was written outside the target.
                Assert.Equal(["out"], Directory.GetFileSystemEntries(root).Select(Path.GetFileName));
                foreach (string entry in Directory.GetFileSystemEntries(Path.Combine(root, "out")))
                    Assert.True(Path.GetFileName(entry) == "pkg", $"seed {Seed}, iteration {iteration}: {entry} left behind");
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void PackageJsonReadersOnlyEverRefuseWithAMessage()
    {
        const int Seed = 1202;
        Random random = new(Seed);
        FrogPublishedVersion version = new("1.0.0", "sha256:" + new string('a', 64), new Dictionary<string, string> { ["text"] = "^0.1.0" },
            "0.1", "d", "MIT", ["k"], null, 10, DateTimeOffset.UnixEpoch, false, ["net"], "alice",
            [new FrogUpstream("https://x.example/a.zip", "1.0")],
            new FrogSignature("ed25519", "ed25519:" + new string('b', 40), Convert.ToBase64String(new byte[32]), Convert.ToBase64String(new byte[64])));
        byte[] index = FrogJson.Serialize(new FrogPackageIndex("json", [version], ["alice"]));
        byte[] entry = FrogJson.Serialize(version);
        for (int iteration = 0; iteration < Iterations * 3; iteration++)
        {
            byte[] mutatedIndex = MutateText(index, random);
            Expect(() => FrogJson.ReadIndex(mutatedIndex), Seed, iteration, typeof(FrogPackageException), typeof(System.Text.Json.JsonException));
            byte[] mutatedEntry = MutateText(entry, random);
            Expect(() => FrogJson.ReadVersion(mutatedEntry), Seed, iteration, typeof(FrogPackageException), typeof(System.Text.Json.JsonException));
            Expect(() => FrogJson.ReadError(mutatedEntry), Seed, iteration);
            Expect(() => FrogRegistryTokens.Parse(mutatedIndex), Seed, iteration, typeof(FrogPackageException));
            Expect(() => Froglet.ProjectSystem.FletDependencyLock.Read(mutatedIndex, out _), Seed, iteration);
        }
    }

    /// <summary>JSON-aware mutations: structural characters, long strings, deep nesting, wrong types.</summary>
    private static byte[] MutateText(byte[] valid, Random random)
    {
        string text = Encoding.UTF8.GetString(valid);
        string[] inserts = ["{", "}", "[", "]", ",", ":", "\"", "null", "true", "1e400", "-0", "\"\\u0000\"", new string('[', 200),
            "\"" + new string('x', 5000) + "\"", "\"../../etc\"", "\"sha256:zz\"", "\"ed25519:\""];
        for (int edit = 0; edit < 1 + random.Next(4); edit++)
        {
            int at = random.Next(text.Length + 1);
            text = random.Next(3) switch
            {
                0 => text.Insert(at, inserts[random.Next(inserts.Length)]),
                1 => at < text.Length ? text.Remove(at, Math.Min(text.Length - at, 1 + random.Next(12))) : text,
                _ => at < text.Length ? text[..at] + (char)random.Next(32, 127) + text[(at + 1)..] : text,
            };
        }
        return Encoding.UTF8.GetBytes(text);
    }

    [Fact]
    public void SignatureHeadersAndKeysNeverThrow()
    {
        const int Seed = 25519;
        Random random = new(Seed);
        const string Alphabet = "keyidpubsig=, ;+/0123456789abcdefABCDEF:ed25519\"\u0000\u00e9";
        for (int iteration = 0; iteration < Iterations * 10; iteration++)
        {
            string header = new(Enumerable.Range(0, random.Next(300)).Select(_ => Alphabet[random.Next(Alphabet.Length)]).ToArray());
            FrogSignature? parsed = FrogSignatures.FromHeader(header);
            if (parsed is not null)
                Assert.False(FrogSignatures.Verify(parsed, "a", "1.0.0", "sha256:" + new string('0', 64)), $"seed {Seed}, iteration {iteration}");
            Assert.False(FrogSignatures.TryParsePublicKey(header, out _) && header.Length < 40, $"seed {Seed}, iteration {iteration}");
        }
    }

    [Fact]
    public void MarkdownNeverYieldsActiveContent()
    {
        const int Seed = 4242;
        Random random = new(Seed);
        string[] pieces = ["<", ">", "script", "img", "onerror=", "javascript:", "[", "]", "(", ")", "!", "`", "```", "\n", "\n\n", "\"", "'",
            "&#106;", "&lt;", "data:", "//", "\\", "|", "-", "*", "_", "#", "http://x", "mailto:", "<a href=", "style=", "\t", " "];
        for (int iteration = 0; iteration < Iterations * 10; iteration++)
        {
            string markdown = string.Concat(Enumerable.Range(0, random.Next(60)).Select(_ => pieces[random.Next(pieces.Length)]));
            string html = Markup.Markdown(markdown);
            Assert.True(Markup.IsInert(html), $"seed {Seed}, iteration {iteration}: {markdown}\n{html}");
            Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch("<[^>]* href=\"javascript:", html); // in a tag: the text may say it
            Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Markdown nested as deep as the input allows (quotes, lists, emphasis, links) neither overflows the stack (which
    /// would end the process) nor makes a model past its bounds.
    /// </summary>
    [Theory]
    [InlineData(">", 0)]
    [InlineData("- ", 0)]
    [InlineData("1. ", 0)]
    [InlineData("*a ", 0)]
    [InlineData("[", 0)]
    [InlineData("~~", 0)]
    [InlineData("> - ", 0)]
    [InlineData(">", 60)]
    [InlineData("- ", 60)]
    [InlineData("*a ", 60)]
    [InlineData("[", 60)]
    public void DeeplyNestedMarkdownStaysBounded(string level, int levels)
    {
        // 0: as deep as the input allows (past Markdig's own limit); else that many levels, under it.
        string markdown = string.Concat(Enumerable.Repeat(level, levels > 0 ? levels : SafeMarkdown.MaxInputChars / level.Length)) + "x";
        Web.SiteModels.Md? model = SafeMarkdown.Model(markdown, null);
        Assert.NotNull(model);
        // A list counts once, its items a level of the tree more.
        Assert.True(Depth(model) <= 2 * SafeMarkdown.MaxModelDepth + 4, $"{level}: depth {Depth(model)}");
        Assert.True(Markup.IsInert(Markup.Article(Markup.Doc(model))));
    }

    /// <summary>A document as long as the input allows makes a model of at most <see cref="SafeMarkdown.MaxModelNodes"/> nodes.</summary>
    [Fact]
    public void ALongDocumentsModelIsBounded()
    {
        string markdown = string.Concat(Enumerable.Repeat("a *b* c\n\n", SafeMarkdown.MaxInputChars / 9));
        Web.SiteModels.Md model = SafeMarkdown.Model(markdown, null)!;
        int nodes = 0;
        Stack<Web.SiteModels.Md> pending = new([model]);
        while (pending.TryPop(out Web.SiteModels.Md? node))
        {
            nodes++;
            foreach (Web.SiteModels.Md child in node.Children ?? [])
                pending.Push(child);
        }
        Assert.InRange(nodes, SafeMarkdown.MaxModelNodes / 2, SafeMarkdown.MaxModelNodes + 10);
    }

    private static int Depth(Web.SiteModels.Md node)
    {
        int deepest = 0;
        Stack<(Web.SiteModels.Md Node, int Depth)> pending = new([(node, 1)]);
        while (pending.TryPop(out var next))
        {
            deepest = Math.Max(deepest, next.Depth);
            foreach (Web.SiteModels.Md child in next.Node.Children ?? [])
                pending.Push((child, next.Depth + 1));
        }
        return deepest;
    }

    [Fact]
    public async Task ThePublishRouteAnswersEveryMutatedArchiveWithoutAServerError()
    {
        const int Seed = 8790;
        Random random = new(Seed);
        await using RegistryFixture registry = await RegistryFixture.StartAsync(options => options.PublishPerMinute = 100_000);
        string token = await registry.TokenAsync(await registry.UserAsync("fuzzer"));
        byte[] valid = ValidArchive();
        int accepted = 0;
        for (int iteration = 0; iteration < Math.Max(50, Iterations / 3); iteration++)
        {
            HttpResponseMessage response = await registry.PublishAsync(token, Mutate(valid, random));
            Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.Forbidden,
                $"seed {Seed}, iteration {iteration}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
            if (response.StatusCode == HttpStatusCode.Created)
                accepted++;
        }
        await registry.RunJobsAsync(); // the docs job reads every accepted archive too
        Assert.Equal(HttpStatusCode.OK, (await registry.Http.GetAsync("/")).StatusCode);
        _ = accepted;
    }
}
