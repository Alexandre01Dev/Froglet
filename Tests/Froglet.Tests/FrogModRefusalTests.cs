using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Froglet.Hosting;
using Froglet.Packages.Mods;
using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Every refusal of the mod archive and of the mod policy, one by one, with its message and at its exact boundary:
/// what the mutation pass of the mods found unchecked.
/// </summary>
public sealed class FrogModRefusalTests
{
    private static readonly (FletHost Host, byte[] Code) Program = Compile("print(\"hi\");");

    private static readonly IReadOnlyDictionary<string, byte[]> NoAssets = new Dictionary<string, byte[]>();

    // ───────────────────────────── programs and libraries ─────────────────────────────

    [Theory]
    [InlineData(".dll")] [InlineData(".so")] [InlineData(".dylib")] [InlineData(".exe")] [InlineData(".com")]
    [InlineData(".bat")] [InlineData(".cmd")] [InlineData(".ps1")] [InlineData(".sh")] [InlineData(".msi")]
    [InlineData(".scr")] [InlineData(".wasm")] [InlineData(".node")] [InlineData(".jar")] [InlineData(".class")]
    [InlineData(".a")] [InlineData(".lib")] [InlineData(".o")] [InlineData(".obj")] [InlineData(".bundle")]
    [InlineData(".app")] [InlineData(".py")] [InlineData(".js")] [InlineData(".vbs")] [InlineData(".fletbc")]
    [InlineData(".DLL")]
    public void EveryProgramExtensionIsRefusedWhateverTheContents(string extension)
    {
        FrogModException refused = Assert.Throws<FrogModException>(() => Create(new() { ["tools/x" + extension] = "plain text"u8.ToArray() }));
        Assert.Equal(FrogModArchive.NativeCode, refused.Code);
        Assert.Equal(
            $"'assets/tools/x{extension}' is a program or a library ('{extension}'): a mod carries only verified bytecode and data.",
            refused.Reason);
    }

    [Theory]
    [InlineData(new byte[] { (byte)'M', (byte)'Z', 1 }, "a Windows executable")]
    [InlineData(new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 2 }, "an ELF executable")]
    [InlineData(new byte[] { 0xFE, 0xED, 0xFA, 0xCE, 0 }, "a Mach-O executable or Java class")]
    [InlineData(new byte[] { 0xFE, 0xED, 0xFA, 0xCF, 0 }, "a Mach-O executable or Java class")]
    [InlineData(new byte[] { 0xCE, 0xFA, 0xED, 0xFE, 0 }, "a Mach-O executable or Java class")]
    [InlineData(new byte[] { 0xCF, 0xFA, 0xED, 0xFE, 0 }, "a Mach-O executable or Java class")]
    [InlineData(new byte[] { 0xCA, 0xFE, 0xBA, 0xBE, 0 }, "a Mach-O executable or Java class")]
    [InlineData(new byte[] { 0, (byte)'a', (byte)'s', (byte)'m', 1 }, "a WebAssembly module")]
    [InlineData(new byte[] { (byte)'#', (byte)'!', (byte)'/' }, "a script")]
    public void EveryProgramSignatureIsRefusedWhateverTheName(byte[] content, string kind)
    {
        FrogModException refused = Assert.Throws<FrogModException>(() => Create(new() { ["data/x.dat"] = content }));
        Assert.Equal(FrogModArchive.NativeCode, refused.Code);
        Assert.Equal($"'assets/data/x.dat' is {kind}: a mod carries only verified bytecode and data.", refused.Reason);
    }

    [Theory]
    [InlineData("M")]
    [InlineData("#")]
    [InlineData("\u007FEL")]
    [InlineData("MAZ")]
    [InlineData("# not a script")]
    public void DataThatOnlyStartsLikeAProgramIsKept(string content) =>
        Assert.NotNull(Create(new() { ["data/x.txt"] = Encoding.Latin1.GetBytes(content), ["data/x"] = [1] }));

    // ───────────────────────────── entry names ─────────────────────────────

    [Theory]
    [InlineData("", "an empty or overlong path")]
    [InlineData("a\\b", "not a relative file path with '/' separators")]
    [InlineData("a:b", "not a relative file path with '/' separators")]
    [InlineData("/a", "not a relative file path with '/' separators")]
    [InlineData("a/", "not a relative file path with '/' separators")]
    [InlineData("a//b", "an empty, '.' or '..' path segment")]
    [InlineData("./a", "an empty, '.' or '..' path segment")]
    [InlineData("a/../b", "an empty, '.' or '..' path segment")]
    [InlineData("a/b.", "an empty, '.' or '..' path segment")]
    [InlineData("a /b", "an empty, '.' or '..' path segment")]
    [InlineData("a<b", "a character no file name may hold")]
    [InlineData("a>b", "a character no file name may hold")]
    [InlineData("a\"b", "a character no file name may hold")]
    [InlineData("a|b", "a character no file name may hold")]
    [InlineData("a?b", "a character no file name may hold")]
    [InlineData("a*b", "a character no file name may hold")]
    [InlineData("a\u0001b", "a character no file name may hold")]
    [InlineData("a/\u007Fb", "a character no file name may hold")]
    [InlineData("CON", "a device name")]
    [InlineData("a/prn.txt", "a device name")]
    [InlineData("aux", "a device name")]
    [InlineData("nul.tar.gz", "a device name")]
    [InlineData("COM1", "a device name")]
    [InlineData("a/lpt9.log", "a device name")]
    public void EachKindOfBadEntryNameSaysWhy(string name, string why) => Assert.Equal(why, FrogModArchive.CheckPath(name));

    [Theory]
    [InlineData("COMX")]
    [InlineData("COM10")]
    [InlineData("LPT")]
    [InlineData("console.txt")]
    [InlineData("a.b/c.d")]
    [InlineData("assets/textures/tree.png")]
    public void NamesThatOnlyLookLikeBadOnesAreKept(string name) => Assert.Null(FrogModArchive.CheckPath(name));

    [Fact]
    public void AnEntryNameMayHave240CharactersAndNoMore()
    {
        Assert.Null(FrogModArchive.CheckPath(new string('a', 240)));
        Assert.Equal("an empty or overlong path", FrogModArchive.CheckPath(new string('a', 241)));
    }

    [Fact]
    public void ABadAssetNameIsRefusedWhenPacking()
    {
        FrogModException refused = Assert.Throws<FrogModException>(() => Create(new() { ["a|b.txt"] = [1] }));
        Assert.Equal(FrogModArchive.ArchiveCode, refused.Code);
        Assert.Equal("asset 'a|b.txt': a character no file name may hold", refused.Reason);
        // Windows separators are turned into '/' first.
        Assert.Contains("a/b.txt", FrogModArchive.Open(Create(new() { ["a\\b.txt"] = [1] })).Assets.Keys);
    }

    // ───────────────────────────── sizes and counts ─────────────────────────────

    [Fact]
    public void TheArchivesSizeIsBoundedToTheByte()
    {
        byte[] archive = Create(new() { ["a.txt"] = [1] });
        Assert.NotNull(FrogModArchive.Open(archive, Policy($"mods limit archive={archive.Length}")));
        FrogModException refused = Assert.Throws<FrogModException>(() =>
            FrogModArchive.Open(archive, Policy($"mods limit archive={archive.Length - 1}")));
        Assert.Equal(FrogModArchive.ArchiveCode, refused.Code);
        Assert.Equal($"the archive is {archive.Length} bytes, over this game's {archive.Length - 1}.", refused.Reason);
    }

    [Fact]
    public void TheNumberOfFilesIsBoundedToTheFile()
    {
        // Three assets, the manifest and the code: five entries, which 'files=3' allows (the two are not counted).
        byte[] archive = Create(new() { ["a.txt"] = [1], ["b.txt"] = [2], ["c.txt"] = [3] });
        Assert.Equal(3, FrogModArchive.Open(archive, Policy("mods limit files=3")).Assets.Count);
        FrogModException refused = Assert.Throws<FrogModException>(() => FrogModArchive.Open(archive, Policy("mods limit files=2")));
        Assert.Equal(FrogModArchive.ArchiveCode, refused.Code);
        Assert.Equal("the archive holds 5 files, over this game's 2.", refused.Reason);
    }

    [Fact]
    public void TheUnpackedTotalIsBoundedAcrossAllFiles()
    {
        byte[] archive = Create(new() { ["a.bin"] = new byte[3000], ["b.bin"] = new byte[3000] });
        long total = Unpacked(archive);
        Assert.NotNull(FrogModArchive.Open(archive, Policy($"mods limit unpacked={total}")));
        // One byte less: the last file read no longer fits in what the others left.
        FrogModException refused = Assert.Throws<FrogModException>(() =>
            FrogModArchive.Open(archive, Policy($"mods limit unpacked={total - 1}")));
        Assert.Equal(FrogModArchive.ArchiveCode, refused.Code);
        Assert.Matches(@"^'[^']+' unpacks to \d+ bytes, over what this game allows\.$", refused.Reason);
    }

    [Fact]
    public void TheCodesSizeIsBoundedOnItsOwn()
    {
        byte[] archive = Create(new() { ["big.bin"] = new byte[100_000] });
        int code = Program.Code.Length;
        Assert.NotNull(FrogModArchive.Open(archive, Policy($"mods limit code={code}")));
        FrogModException refused = Assert.Throws<FrogModException>(() => FrogModArchive.Open(archive, Policy($"mods limit code={code - 1}")));
        Assert.Equal($"'code.fletbc' unpacks to {code} bytes, over what this game allows.", refused.Reason);
    }

    [Fact]
    public void AnEntryThatDeclaresMoreThanItHoldsIsRefused()
    {
        byte[] archive = DeclareSize(Create(new() { ["a.bin"] = new byte[1000] }), "assets/a.bin", 1010);
        FrogModException refused = Assert.Throws<FrogModException>(() => FrogModArchive.Open(archive));
        Assert.Equal(FrogModArchive.ArchiveCode, refused.Code);
        Assert.Equal("'assets/a.bin' does not unpack to the size it declares.", refused.Reason);
    }

    [Fact]
    public void AnEntryThatDeclaresLessThanItHoldsIsRefused()
    {
        // .NET's reader stops at the declared size: the file comes out short, and its digest no longer matches.
        // ReadBounded's own count past the limit stays as a second guard should another reader not stop.
        byte[] archive = DeclareSize(Create(new() { ["a.bin"] = new byte[200_000] }), "assets/a.bin", 10);
        foreach (FrogModPolicy policy in new[] { FrogModPolicy.Default, Policy("mods limit unpacked=100KiB") })
        {
            FrogModException refused = Assert.Throws<FrogModException>(() => FrogModArchive.Open(archive, policy));
            Assert.Equal(FrogModArchive.DigestCode, refused.Code);
            Assert.Equal("'assets/a.bin' is not the file the manifest describes (size or SHA-256 differ).", refused.Reason);
        }
    }

    // ───────────────────────────── the archive itself ─────────────────────────────

    [Fact]
    public void BytesThatAreNoZipAreRefused()
    {
        FrogModException refused = Assert.Throws<FrogModException>(() => FrogModArchive.Open("not a zip at all"u8.ToArray()));
        Assert.Equal(FrogModArchive.ArchiveCode, refused.Code);
        Assert.StartsWith("the archive is not a valid zip: ", refused.Reason);
    }

    [Fact]
    public void TwoEntriesThatDifferOnlyInLetterCaseAreRefused()
    {
        byte[] archive = FrogModTests.WithEntry(Create(new() { ["a.txt"] = [1] }), "assets/A.txt", [1]);
        FrogModException refused = Assert.Throws<FrogModException>(() => FrogModArchive.Open(archive));
        Assert.Equal(FrogModArchive.ArchiveCode, refused.Code);
        Assert.Equal("'assets/A.txt' appears twice (letter case aside).", refused.Reason);
    }

    [Fact]
    public void AnEntryOutsideTheLayoutIsRefusedByName()
    {
        FrogModException refused = Assert.Throws<FrogModException>(() =>
            FrogModArchive.Open(FrogModTests.WithEntry(Create(), "readme.txt", [1])));
        Assert.Equal("'readme.txt' is neither the manifest, the code, the signature nor an asset under 'assets/'.", refused.Reason);
    }

    [Theory]
    [InlineData(FrogModArchive.ManifestEntry)]
    [InlineData(FrogModArchive.CodeEntry)]
    public void AnArchiveWithoutItsManifestOrItsCodeIsRefused(string missing)
    {
        FrogModException refused = Assert.Throws<FrogModException>(() =>
            FrogModArchive.Open(FrogModTests.WithoutEntry(Create(), missing)));
        Assert.Equal(FrogModArchive.ArchiveCode, refused.Code);
        Assert.Equal($"the archive has no '{missing}'.", refused.Reason);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[1, 2]")]
    public void ASignatureEntryThatIsNoSignatureIsRefused(string content)
    {
        FrogModException refused = Assert.Throws<FrogModException>(() =>
            FrogModArchive.Open(FrogModTests.WithEntry(Create(), FrogModArchive.SignatureEntry, Encoding.UTF8.GetBytes(content))));
        Assert.Equal(FrogModArchive.SignatureCode, refused.Code);
        Assert.Equal("'signature.json' is not a signature.", refused.Reason);
    }

    // ───────────────────────────── the manifest ─────────────────────────────

    public static TheoryData<string, string, string> ManifestChanges() => new()
    {
        { "\"format\": 1", "\"format\": 2", "manifest format 2; this Froglet reads format 1." },
        { "\"format\": 1", "\"colour\": \"blue\",\n  \"format\": 1", "the manifest has an unknown field 'colour'." },
        { "\"path\": \"code.fletbc\"", "\"path\": \"code2.fletbc\"", "the code is 'code.fletbc', not 'code2.fletbc'." },
        { "\"path\": \"assets/a.txt\"", "\"path\": \"other/a.txt\"", "the asset 'other/a.txt' is not a path under 'assets/'." },
        { "\"path\": \"assets/a.txt\"", "\"path\": \"assets/x/../a.txt\"", "the asset 'assets/x/../a.txt' is not a path under 'assets/'." },
        { "\"path\": \"assets/b.txt\"", "\"path\": \"assets/A.txt\"", "the manifest lists an asset twice." },
        { "\"name\": \"checked\"", "\"name\": \"Checked\"", "'Checked' is not a mod name (lowercase letters, digits, '_')." }
    };

    [Theory]
    [MemberData(nameof(ManifestChanges))]
    public void AManifestThatBreaksARuleIsRefusedWithThatRule(string from, string to, string reason)
    {
        byte[] archive = Create(new() { ["a.txt"] = [1], ["b.txt"] = [2] });
        string manifest = Encoding.UTF8.GetString(FrogModTests.Entry(archive, FrogModArchive.ManifestEntry));
        Assert.Contains(from, manifest);
        byte[] changed = FrogModTests.WithEntry(archive, FrogModArchive.ManifestEntry, Encoding.UTF8.GetBytes(manifest.Replace(from, to)));
        FrogModException refused = Assert.Throws<FrogModException>(() => FrogModArchive.Open(changed));
        Assert.Equal(FrogModArchive.ManifestCode, refused.Code);
        Assert.Equal(reason, refused.Reason);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"format\": 1}")]
    [InlineData("{\"format\": \"one\"}")]
    public void AManifestThatIsNoManifestIsRefused(string content)
    {
        FrogModException refused = Assert.Throws<FrogModException>(() =>
            FrogModArchive.Open(FrogModTests.WithEntry(Create(), FrogModArchive.ManifestEntry, Encoding.UTF8.GetBytes(content))));
        Assert.Equal(FrogModArchive.ManifestCode, refused.Code);
        Assert.StartsWith("the manifest is not a mod manifest: ", refused.Reason);
    }

    [Fact]
    public void AManifestNestedTooDeeplyIsRefusedBeforeItIsRead()
    {
        // Eight levels are what a manifest needs at most; twenty would be read by a default JSON reader (64).
        string manifest = Encoding.UTF8.GetString(FrogModTests.Entry(Create(), FrogModArchive.ManifestEntry));
        string deep = manifest.Replace("\"author\": \"\"", "\"author\": " + new string('[', 20) + new string(']', 20));
        FrogModException refused = Assert.Throws<FrogModException>(() =>
            FrogModArchive.Open(FrogModTests.WithEntry(Create(), FrogModArchive.ManifestEntry, Encoding.UTF8.GetBytes(deep))));
        Assert.Equal(FrogModArchive.ManifestCode, refused.Code);
        Assert.Contains("depth", refused.Reason);
    }

    public static TheoryData<string, string> BadManifestFields() => new()
    {
        { "version", "'1.x' is not a version (1.2.0)." },
        { "game", "'Ecole' is not a game name." },
        { "gameApi", "'^^' is not a version range: " },
        { "right with a space", "'game world' is not a module name." },
        { "blank right", "' ' is not a module name." },
        { "long right", $"'{new string('r', 129)}' is not a module name." }
    };

    [Theory]
    [MemberData(nameof(BadManifestFields))]
    public void AManifestFieldOutOfItsRulesIsRefusedWhenPacking(string field, string reason)
    {
        FrogModManifest manifest = Manifest() with { };
        manifest = field switch
        {
            "version" => manifest with { Version = "1.x" },
            "game" => manifest with { Game = "Ecole" },
            "gameApi" => manifest with { GameApi = "^^" },
            "right with a space" => manifest with { Rights = ["game world"] },
            "blank right" => manifest with { Rights = [" "] },
            _ => manifest with { Rights = [new string('r', 129)] }
        };
        FrogModException refused = Assert.Throws<FrogModException>(() => FrogModArchive.Create(manifest, Program.Code, NoAssets));
        Assert.Equal(FrogModArchive.ManifestCode, refused.Code);
        Assert.StartsWith(reason, refused.Reason);
    }

    [Fact]
    public void ARightOf128CharactersIsKept()
    {
        string right = new('r', 128);
        byte[] archive = FrogModArchive.Create(Manifest() with { Rights = [right, right] }, Program.Code, NoAssets);
        Assert.Equal([right], FrogModArchive.Open(archive).Manifest.Rights);
    }

    // ───────────────────────────── the policy ─────────────────────────────

    [Theory]
    [InlineData("mods signatures off", FrogModSignatureRule.Off)]
    [InlineData("mods signatures optional", FrogModSignatureRule.Optional)]
    [InlineData("mods signatures required", FrogModSignatureRule.Required)]
    public void EachSignatureRuleReads(string line, FrogModSignatureRule rule)
    {
        FrogModPolicy policy = FrogModPolicy.Parse("mods signatures required\n" + line, out IReadOnlyList<string> errors);
        // The second line is refused as a repeat: what it says is read alone below.
        Assert.Single(errors);
        Assert.Equal(FrogModSignatureRule.Required, policy.Signatures);
        Assert.Equal(rule, Policy(line).Signatures);
    }

    [Theory]
    [InlineData("ed25519:0123456789abcdef0123456789abcdef0123456")]
    [InlineData("ed25519:0123456789abcdef0123456789abcdef012345678")]
    [InlineData("ed25519:0123456789ABCDEF0123456789abcdef01234567")]
    [InlineData("ed25519:0123456789abcdef0123456789abcdef0123456g")]
    [InlineData("ed25518:0123456789abcdef0123456789abcdef01234567")]
    [InlineData("0123456789abcdef0123456789abcdef01234567ed25519:")]
    public void AKeyIdIsTheEd25519PrefixAnd40LowercaseHexDigits(string key)
    {
        FrogModPolicy.Parse("mods trust " + key, out IReadOnlyList<string> errors);
        Assert.Equal(
            [$"line 1: '{key}' is not a key id (ed25519: and 40 hex digits, as 'frog key show' prints it)."], errors);
    }

    [Fact]
    public void TrustedKeysAddUpAcrossLinesOnce()
    {
        const string a = "ed25519:0123456789abcdef0123456789abcdef01234567";
        const string b = "ed25519:fedcba9876543210fedcba9876543210fedcba98";
        FrogModPolicy policy = FrogModPolicy.Parse($"mods trust {a} {a}\nmods trust {b}", out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        Assert.Equal([a, b], policy.TrustedKeys);
        FrogModPolicy.Parse("mods trust", out IReadOnlyList<string> none);
        Assert.Equal(["line 1: 'mods trust <key-id>...' names at least one key."], none);
    }

    [Theory]
    [InlineData("files=2147483647", true)]
    [InlineData("files=2147483648", false)]
    [InlineData("memory=16MiB", true)]
    [InlineData("memory=16777215", false)]
    [InlineData("batch=65536", true)]
    [InlineData("batch=65537", false)]
    [InlineData("batch=1", true)]
    [InlineData("archive=8589934591GiB", true)]
    [InlineData("archive=8589934592GiB", false)]
    [InlineData("archive=9223372036854775807", true)]
    [InlineData("archive=9223372036854775808", false)]
    [InlineData("unpacked=1KiB", true)]
    [InlineData("unpacked=-1", false)]
    [InlineData("unpacked=+1", false)]
    [InlineData("unpacked=0", false)]
    [InlineData("time=86400s", true)]
    [InlineData("time=86401s", false)]
    [InlineData("time=1440min", true)]
    [InlineData("time=1441min", false)]
    [InlineData("time=86400000ms", true)]
    [InlineData("time=86400001ms", false)]
    [InlineData("time=0s", false)]
    [InlineData("time=5", false)]
    [InlineData("time", false)]
    [InlineData("files", false)]
    public void EachLimitIsReadUpToItsBoundary(string limit, bool accepted)
    {
        FrogModPolicy.Parse("mods limit " + limit, out IReadOnlyList<string> errors);
        Assert.Equal(accepted, errors.Count == 0);
    }

    [Fact]
    public void EachLimitSetsItsOwnValue()
    {
        FrogModPolicy policy = Policy("mods limit archive=3KiB unpacked=5MiB files=7 code=11 instructions=13 time=2min memory=1GiB batch=17");
        Assert.Equal((3L << 10, 5L << 20, 7, 11L, 13L), (policy.MaxArchiveBytes, policy.MaxUnpackedBytes, policy.MaxFiles, policy.MaxCodeBytes, policy.InstructionBudget));
        Assert.Equal((TimeSpan.FromMinutes(2), 1L << 30, 17), (policy.TimeLimit, policy.MaxMemoryBytes, policy.HostCallBatch));
        Assert.Equal(16L << 20, Policy("mods limit memory=16MiB").MaxMemoryBytes);
        Assert.Equal(TimeSpan.FromMilliseconds(500), Policy("mods limit time=500ms").TimeLimit);
        Assert.Equal(TimeSpan.FromSeconds(30), Policy("mods limit time=30s").TimeLimit);
    }

    public static TheoryData<string, string> PolicyMessages() => new()
    {
        { "mods", "line 1: 'mods' needs a setting: game, allow, signatures, trust, run or limit." },
        { "include std\n# a comment\nmods colour blue", "line 3: unknown setting 'colour': game, api, allow, signatures, trust, run (server, client, fallback) or limit (archive, unpacked, files, code, instructions, time, memory, batch)." },
        { "mods api", "line 1: 'mods api <version>' (1.4.0)." },
        { "mods api 1.x", "line 1: 'mods api <version>' (1.4.0)." },
        { "mods game a 1.0.0\nmods api 1.0.0", "line 2: 'mods api' appears twice: one line says it." },
        { "mods api 1.0.0\nmods game a 1.0.0", "line 2: the API version appears twice: 'mods game' and 'mods api' both give it." },
        { "mods server", "line 1: 'server = vm|wasm|native'." },
        { "mods fallback vm none", "line 1: 'fallback = vm|none'." },
        { "mods client jit", "line 1: 'jit' is not a runner: vm, wasm or native." },
        { "mods fallback wasm", "line 1: fallback is 'vm' or 'none', not 'wasm'." },
        { "mods run server=vm server=wasm", "line 1: 'server' is set twice: one setting says it." },
        { "mods run all=vm client=wasm", "line 1: 'client' is set twice: one setting says it." },
        { "mods server native\nmods run server=vm", "line 2: 'server' is set twice: one setting says it." },
        { "mods run fallback=vm\nmods fallback none", "line 2: 'mods fallback' appears twice: one line says it." },
        { "mods archive", "line 1: 'archive = <value>' takes one value." },
        { "mods archive lots", "line 1: 'archive = lots' is not name = size (64MiB, 4096)." },
        { "mods time forever", "line 1: 'time = forever' is not time = <duration> (30s, 500ms, 2min)." },
        { "mods memory 1MiB", "line 1: 'memory = 1MiB': a mod's process needs at least 16MiB." },
        { "mods limit files=1 files=2", "line 1: 'files' is set twice: one setting says it." },
        { "mods limit files=2147483648", "line 1: 'files=2147483648': a mod holds at most 2147483647 files." },
        { "mods files 3\nmods limit files=4", "line 2: 'files' is set twice: one setting says it." },
        { "mods game a\nmods game b", "line 2: 'mods game' appears twice: one line says it." },
        { "mods game a 1.0.0 extra", "line 1: 'mods game <name> [api-version]'." },
        { "mods game a 1.x", "line 1: '1.x' is not a version (1.4.0)." },
        { "mods allow", "line 1: 'mods allow <module>...' names at least one module." },
        { "mods signatures", "line 1: 'mods signatures off|optional|required'." },
        { "mods signatures off required", "line 1: 'mods signatures off|optional|required'." },
        { "mods run", "line 1: 'mods run server=vm|wasm|native client=vm|wasm|native fallback=vm|none'." },
        { "mods run vm", "line 1: 'vm' is not key=value." },
        { "mods run fallback=wasm", "line 1: fallback is 'vm' or 'none', not 'wasm'." },
        { "mods run server=jit", "line 1: 'jit' is not a runner: vm, wasm or native." },
        { "mods run side=vm", "line 1: 'side' is not a side: server, client or all." },
        { "mods limit", "line 1: 'mods limit archive=64MiB unpacked=256MiB files=4096 code=16MiB instructions=10000000'." },
        { "mods limit time=forever", "line 1: 'time=forever' is not time=<duration> (30s, 500ms, 2min)." },
        { "mods limit archive=lots", "line 1: 'archive=lots' is not name=size (64MiB, 4096)." },
        { "mods limit memory=1MiB", "line 1: 'memory=1MiB': a mod's process needs at least 16MiB." },
        { "mods limit batch=100000", "line 1: 'batch=100000': a batch holds at most 65536 calls." },
        { "mods limit colour=3", "line 1: unknown limit 'colour': archive, unpacked, files, code, instructions, time, memory or batch." },
        { "mods signatures off\nmods trust ed25519:" + new string('a', 40), "'mods trust' lists keys and 'mods signatures off' reads none: remove one of the two." }
    };

    [Theory]
    [MemberData(nameof(PolicyMessages))]
    public void EachPolicyErrorSaysWhatToWrite(string text, string message)
    {
        FrogModPolicy.Parse(text, out IReadOnlyList<string> errors);
        Assert.Equal([message], errors);
    }

    [Fact]
    public void PolicyLinesAreReadWithTheirCommentsSemicolonsAndRepeats()
    {
        FrogModPolicy policy = FrogModPolicy.Parse(
            "  mods allow game.world   # the world\r\nmods allow game.world game.ui;\nmods run all=native fallback=none\nmodsx allow game.x",
            out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        Assert.Equal(["std", "game.world", "game.ui"], policy.AllowedModules);
        Assert.Equal((FrogModRunner.Native, FrogModRunner.Native, false), (policy.Server, policy.Client, policy.FallbackToVm));
        Assert.Equal(["std", "game.world", "game.ui"], policy.ModulesForVerifier());
        Assert.Equal(["game.x", "std"], (FrogModPolicy.Default with { AllowedModules = ["game.x"] }).ModulesForVerifier());
        Assert.True(Policy("mods run client=wasm fallback=vm").FallbackToVm);
        Assert.Equal(FrogModRunner.Wasm, Policy("mods run client=wasm").Client);
        Assert.Equal(FrogModRunner.Vm, Policy("mods run client=wasm").Server);
    }

    private const string Key = "ed25519:0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void ThePolicyBlockOfProjectPadReadsAsTheLinesDo()
    {
        FrogModPolicy block = Policy($$"""
            // The game's manifest.
            project ecole_ace {
                include std
                mods {
                    game = ecole_ace
                    api = "1.4.0"
                    allow = [game.world, "game.ui"]
                    signatures = required
                    trust = ["{{Key}}"]          // a key id holds ':', so it is quoted
                    server = native
                    client = wasm
                    fallback = none
                    archive = "3KiB"
                    unpacked = "5MiB"
                    files = 7
                    code = 11
                    instructions = 13
                    time = "2min"
                    memory = "1GiB"
                    batch = 17
                }
            }
            """);
        FrogModPolicy lines = Policy($"""
            mods game ecole_ace 1.4.0
            mods allow game.world game.ui
            mods signatures required
            mods trust {Key}
            mods run server=native client=wasm fallback=none
            mods limit archive=3KiB unpacked=5MiB files=7 code=11 instructions=13 time=2min memory=1GiB batch=17
            """);
        // The record prints every value but the two lists, compared next.
        Assert.Equal(lines.ToString(), block.ToString());
        Assert.Equal(lines.AllowedModules, block.AllowedModules);
        Assert.Equal(lines.TrustedKeys, block.TrustedKeys);
        Assert.Equal(("ecole_ace", "1.4.0"), (block.Game, block.ApiVersion?.ToString()));

        // A line is a statement in the block too (a word holding '=' quoted), and a block without 'mods' keeps the safe defaults.
        FrogModPolicy statements = Policy("project g {\n    mods server native\n    mods run \"client=wasm\"\n}\n");
        Assert.Equal((FrogModRunner.Native, FrogModRunner.Wasm), (statements.Server, statements.Client));
        FrogModPolicy none = Policy("project g {\n    include std\n}\n");
        Assert.Equal(FrogModPolicy.Default.ToString(), none.ToString());
        Assert.Equal(["std"], none.AllowedModules);
        Assert.Empty(none.TrustedKeys);
    }

    [Theory]
    [InlineData("mods { colour = blue }", "line 2: unknown setting 'colour'")]
    [InlineData("mods { server = jit }", "line 2: 'jit' is not a runner: vm, wasm or native.")]
    [InlineData("mods { api = \"1.x\" }", "line 2: 'mods api <version>' (1.4.0).")]
    [InlineData("mods { archive = \"0\" }", "line 2: 'archive = 0' is not name = size (64MiB, 4096).")]
    [InlineData("mods { batch = 100000 }", "line 2: 'batch = 100000': a batch holds at most 65536 calls.")]
    [InlineData("mods { server = vm }\n    mods run \"server=wasm\"", "line 3: 'server' is set twice: one setting says it.")]
    [InlineData("mods { game = a, api = \"1.0.0\" }\n    mods game a 2.0.0", "line 3: 'mods game' appears twice: one line says it.")]
    [InlineData("mods { signatures = off, trust = [\"" + Key + "\"] }", "'mods trust' lists keys and 'mods signatures off' reads none")]
    public void ABadPolicyBlockIsRefusedAndTheDefaultsKept(string mods, string message)
    {
        FrogModPolicy policy = FrogModPolicy.Parse($"project g {{\n    {mods}\n}}\n", out IReadOnlyList<string> errors);
        Assert.True(errors.Any(error => error.StartsWith(message, StringComparison.Ordinal)), string.Join('\n', errors));
        Assert.Equal(FrogModPolicy.Default, policy);
    }

    [Fact]
    public void AManifestErrorOutsideTheModsBlockKeepsTheDefaultsAndIsReported()
    {
        FrogModPolicy policy = FrogModPolicy.Parse("project g {\n    mods { server = native }\n    version = 3\n}\n",
            out IReadOnlyList<string> errors);
        Assert.NotEmpty(errors);
        Assert.Equal(FrogModPolicy.Default, policy);
        Assert.Throws<ArgumentNullException>(() => FrogModPolicy.Parse(null!, out _));
    }

    [Theory]
    [InlineData("archive=1KiB")]
    [InlineData("unpacked=1KiB")]
    [InlineData("files=1")]
    [InlineData("code=1")]
    [InlineData("instructions=1")]
    [InlineData("time=1s")]
    [InlineData("memory=16MiB")]
    [InlineData("batch=1")]
    public void EachLimitIsSetOnce(string limit)
    {
        string name = limit[..limit.IndexOf('=')];
        FrogModPolicy.Parse($"mods limit {limit} {limit}", out IReadOnlyList<string> errors);
        Assert.Equal([$"line 1: '{name}' is set twice: one setting says it."], errors);
    }

    [Fact]
    public void TheFirstOfTwoSettingsIsKeptAndTheSecondNamed()
    {
        Assert.Equal(10, FrogModPolicy.Parse("mods limit files=10 files=20", out _).MaxFiles);
        FrogModPolicy policy = FrogModPolicy.Parse("mods run all=wasm server=native", out IReadOnlyList<string> errors);
        Assert.Equal(["line 1: 'server' is set twice: one setting says it."], errors);
        Assert.Equal((FrogModRunner.Wasm, FrogModRunner.Wasm), (policy.Server, policy.Client));
        Assert.Equal(1L << 30, FrogModPolicy.Default.MaxMemoryBytes);
    }

    [Theory]
    [InlineData("mods limit files", "line 1: 'files' is not name=size (64MiB, 4096).")]
    [InlineData("mods limit archive=9223372036854775807GiB", "line 1: 'archive=9223372036854775807GiB' is not name=size (64MiB, 4096).")]
    [InlineData("mods limit archive=8589934592GiB", "line 1: 'archive=8589934592GiB' is not name=size (64MiB, 4096).")]
    [InlineData("mods limit time=30", "line 1: 'time=30' is not time=<duration> (30s, 500ms, 2min).")]
    [InlineData("mods trust ed25519:g123456789abcdef0123456789abcdef01234567",
        "line 1: 'ed25519:g123456789abcdef0123456789abcdef01234567' is not a key id (ed25519: and 40 hex digits, as 'frog key show' prints it).")]
    public void ASettingJustOutsideWhatIsReadSaysWhy(string text, string message)
    {
        FrogModPolicy.Parse(text, out IReadOnlyList<string> errors);
        Assert.Equal([message], errors);
        Assert.Equal(8589934591L << 30, Policy("mods limit archive=8589934591GiB").MaxArchiveBytes);
    }

    [Theory]
    [InlineData("mods { api = \"1.x\" }", "\"1.x\"")]
    [InlineData("mods { server = jit }", "jit")]
    [InlineData("mods { trust = [\"ed25519:00\"] }", "\"ed25519:00\"")]
    [InlineData("mods api", "api")]
    [InlineData("mod { versions = \"nonsense\" }", "\"nonsense\"")]
    [InlineData("mod { assets = a, assets = b }", "assets")]
    public void AnErrorOfTheBlockPointsAtWhatIsWrong(string statement, string pointed)
    {
        string text = $"project g {{\n    {statement}\n}}\n";
        IFletManifestDirectiveProvider provider = statement.StartsWith("mods", StringComparison.Ordinal)
            ? new FrogModPolicyDirective()
            : new FrogModProjectDirective(check: true);
        FletProjectManifestResult result = FletProjectManifest.Parse(text, FletProjectManifest.DefaultFileName, [provider]);
        Froglet.Diagnostics.Diagnostic error = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == FrogModPolicy.LineCode);
        Assert.Equal(pointed, text.Substring(error.Span.Start, error.Span.Length));
    }

    // ───────────────────────────── a mod's own manifest ─────────────────────────────

    [Theory]
    [InlineData("mod game a\nmod game b", "line 2 of froglet.fletproj: 'mod game' appears twice: one setting says it.")]
    [InlineData("mod versions ^1.0.0\nmod versions ^2.0.0", "line 2 of froglet.fletproj: 'mod versions' appears twice: one setting says it.")]
    [InlineData("mod assets a\nmod assets b", "line 2 of froglet.fletproj: 'mod assets' appears twice: one setting says it.")]
    [InlineData("mod versions nonsense", "line 1 of froglet.fletproj: 'nonsense' is not a version range: ")]
    public void EachModProjectSettingIsSaidOnceAndChecked(string text, string message)
    {
        FrogModProject.Parse(text, out IReadOnlyList<string> errors);
        Assert.StartsWith(message, Assert.Single(errors), StringComparison.Ordinal);
    }

    [Fact]
    public void AModProjectReadsItsBlockAsItsLines()
    {
        FrogModProject block = ModProject("""
            project my_mod {
                version = "1.0.0"
                mod {
                    game = ecole_ace
                    versions = ">=1.4.0 <2.0.0"
                    api = "game-api.json"
                    assets = "data"
                }
            }
            """);
        Assert.Equal(new FrogModProject("ecole_ace", ">=1.4.0 <2.0.0", "game-api.json", "data"), block);
        Assert.Equal(block, ModProject("mod game ecole_ace >=1.4.0 <2.0.0\nmod api game-api.json\nmod assets data\n"));
        Assert.Equal(block, ModProject("mod game ecole_ace\nmod versions >=1.4.0 <2.0.0\nmod api game-api.json\nmod assets data\n"));
        Assert.Equal(FrogModProject.None, ModProject("project my_mod {\n    version = \"1.0.0\"\n}\n"));
        Assert.Equal(FrogModProject.None, ModProject("name my_mod\n"));
    }

    [Theory]
    [InlineData("mod game Bad", "line 1 of froglet.fletproj: 'Bad' is not a game name (lowercase letters, digits, '_').")]
    [InlineData("mod game a nonsense", "line 1 of froglet.fletproj: 'nonsense' is not a version range: ")]
    [InlineData("mod versions", "line 1 of froglet.fletproj: 'mod game <name> [api-range]', 'mod versions <api-range>'")]
    [InlineData("mod", "line 1 of froglet.fletproj: 'mod game <name> [api-range]'")]
    [InlineData("mod api a b", "line 1 of froglet.fletproj: 'mod game <name> [api-range]'")]
    [InlineData("mod api a\nmod api b", "line 2 of froglet.fletproj: 'mod api' appears twice: one setting says it.")]
    [InlineData("mod game a ^1.0.0\nmod versions ^2.0.0", "line 2 of froglet.fletproj: 'mod versions' appears twice")]
    [InlineData("mod versions ^2.0.0\nmod game a ^1.0.0", "line 2 of froglet.fletproj: the API versions appear twice")]
    [InlineData("project m {\n    mod { colour = blue }\n}\n", "line 2 of project.pad: 'mod game <name> [api-range]'")]
    [InlineData("project m {\n    mod { game = a, game = b }\n}\n", "line 2 of project.pad: 'mod game' appears twice")]
    public void EachModProjectErrorSaysWhereAndWhatToWrite(string text, string message)
    {
        FrogModProject.Parse(text, out IReadOnlyList<string> errors);
        Assert.True(errors.Any(error => error.StartsWith(message, StringComparison.Ordinal)), string.Join('\n', errors));
    }

    private static FrogModProject ModProject(string text)
    {
        FrogModProject project = FrogModProject.Parse(text, out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        return project;
    }

    // ───────────────────────────── the loader ─────────────────────────────

    [Fact]
    public void TheLoaderRefusesMissingArguments()
    {
        byte[] archive = Create();
        Assert.Equal("archiveBytes", Assert.Throws<ArgumentNullException>(() => FrogModLoader.Load(null!, FrogModPolicy.Default, Program.Host)).ParamName);
        Assert.Equal("policy", Assert.Throws<ArgumentNullException>(() => FrogModLoader.Load(archive, null!, Program.Host)).ParamName);
        Assert.Equal("host", Assert.Throws<ArgumentNullException>(() => FrogModLoader.Load(archive, FrogModPolicy.Default, null!)).ParamName);
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static (FletHost Host, byte[] Code) Compile(string source)
    {
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        return (host, Froglet.Bytecode.Serialization.FletBytecodeFile.Write(FletBytecodeFileTests.Compile(source, "main.flet", host), host));
    }

    private static FrogModManifest Manifest() => new()
    {
        Name = "checked",
        Version = "1.0.0",
        Code = new FrogModFile(FrogModArchive.CodeEntry, 0, "")
    };

    private static byte[] Create(Dictionary<string, byte[]>? assets = null) =>
        FrogModArchive.Create(Manifest(), Program.Code, assets ?? new Dictionary<string, byte[]>());

    private static FrogModPolicy Policy(string text)
    {
        FrogModPolicy policy = FrogModPolicy.Parse(text, out IReadOnlyList<string> errors);
        Assert.True(errors.Count == 0, string.Join('\n', errors));
        return policy;
    }

    private static long Unpacked(byte[] archive)
    {
        using ZipArchive zip = new(new MemoryStream(archive), ZipArchiveMode.Read);
        return zip.Entries.Sum(entry => entry.Length);
    }

    /// <summary>The archive with the uncompressed size <paramref name="name"/> declares set to <paramref name="size"/>.</summary>
    private static byte[] DeclareSize(byte[] archive, string name, uint size)
    {
        byte[] copy = archive.ToArray();
        byte[] wanted = Encoding.UTF8.GetBytes(name);
        int found = 0;
        for (int at = 0; at + 46 <= copy.Length; at++)
        {
            uint signature = BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(at));
            (int nameLengthAt, int nameAt, int sizeAt) = signature switch
            {
                0x04034B50 => (26, 30, 22), // local file header
                0x02014B50 => (28, 46, 24), // central directory header
                _ => (0, 0, 0)
            };
            if (nameAt == 0)
                continue;
            int length = BinaryPrimitives.ReadUInt16LittleEndian(copy.AsSpan(at + nameLengthAt));
            if (at + nameAt + length > copy.Length || !copy.AsSpan(at + nameAt, length).SequenceEqual(wanted))
                continue;
            BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(at + sizeAt), size);
            found++;
        }
        Assert.Equal(2, found);
        return copy;
    }
}
