using System.IO.Compression;
using System.Text;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Mods;
using Froglet.Packages;
using Froglet.Packages.Mods;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Files;
using Xunit;

namespace Froglet.Tests;

/// <summary>Mods (.fletmod): how a game describes its API, how a mod is built, signed, opened, loaded and refused.</summary>
public sealed class FrogModTests
{
    private const string ModSource = """
        include game.world as world;
        var id = world.spawn("tree", 3);
        world.say("planted " + str(id));
        """;

    /// <summary>
    /// The whole path: the game exports its API, the mod compiles against the description alone, is packed and
    /// signed, and the real game loads it, checks it and runs it against the real implementation.
    /// </summary>
    [Fact]
    public void AModBuiltAgainstTheDescriptionRunsInTheRealGame()
    {
        StringWriter gameLog = new();
        FletHost game = GameHost(gameLog);
        byte[] description = FrogModApi.Export(game, "ecole_ace", "1.4.0", ["game.world"]);

        // The author's side: no game, only its description.
        FrogModApi api = FrogModApi.Read(description);
        FletHostBuilder authorBuilder = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true);
        foreach (IFletModule stub in api.StubModules())
            authorBuilder.AddModule(stub);
        FletHost author = authorBuilder.Build();
        BytecodeModule compiled = FletBytecodeFileTests.Compile(ModSource, "/home/author/trees/main.flet", author);
        using (FletVirtualMachine outside = new(compiled, author))
            Assert.Equal(FrogModApi.StubCode, outside.Execute().Error?.Code);
        Assert.Equal(["game.world"], FrogModLoader.RightsOf(compiled, author));

        (byte[] seed, _) = FrogSignatures.Generate();
        byte[] archive = FrogModArchive.Create(
            Manifest("trees") with { Game = "ecole_ace", GameApi = "^1.4", Rights = FrogModLoader.RightsOf(compiled, author) },
            FletBytecodeFile.Write(compiled, author, new FletBytecodeWriteOptions { Strip = true, SourceRoot = "/home/author/trees" }),
            new Dictionary<string, byte[]> { ["textures/tree.png"] = Png, ["data/trees.json"] = "{\"count\":3}"u8.ToArray() },
            seed);

        // The game's side.
        FrogModPolicy policy = FrogModPolicy.Parse("""
            mods game ecole_ace 1.4.2
            mods allow game.world
            mods signatures required
            """, out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        FrogLoadedMod mod = FrogModLoader.Load(archive, policy, game);
        Assert.Equal(FrogSignatures.Fingerprint(FrogSignatures.PublicKeyOf(seed)), mod.SignedBy);
        Assert.Equal(Png, mod.Assets["textures/tree.png"]);
        Assert.Equal("main.flet", mod.Module.Source.FilePath);

        StringWriter output = new();
        using FletVirtualMachine vm = new(mod.Module, game);
        FletExecutionResult run = vm.Execute(new FletExecutionOptions { InstructionBudget = policy.InstructionBudget });
        Assert.True(run.IsSuccess, run.Error?.ToString());
        Assert.Equal("spawned tree at 3\nplanted 1\n", gameLog.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void TheSameModAlwaysPacksToTheSameBytes()
    {
        (FletHost host, byte[] code) = Code("print(\"hi\");");
        byte[] seed = new byte[32];
        Dictionary<string, byte[]> assets = new() { ["b.txt"] = [2], ["a.txt"] = [1] };
        Assert.Equal(
            FrogModArchive.Create(Manifest("same"), code, assets, seed),
            FrogModArchive.Create(Manifest("same"), code, new Dictionary<string, byte[]>(assets.Reverse()), seed));
        Assert.NotNull(host);
    }

    public static TheoryData<string, string, string> SignatureCases() => new()
    {
        { "unsigned, optional", "", "" },
        { "unsigned, required", "mods signatures required", "is not signed, and this game loads signed mods only" },
        { "signed by an untrusted key", "mods trust ed25519:" + new string('0', 40), "which this game does not trust" },
        { "signature of another mod", "", "the signature does not match the mod" },
        { "unsigned, signatures off", "mods signatures off", "" }
    };

    [Theory]
    [MemberData(nameof(SignatureCases))]
    public void SignaturesAreCheckedAsTheGameAsks(string situation, string policyLines, string refusal)
    {
        (FletHost host, byte[] code) = Code("print(\"hi\");");
        (byte[] seed, _) = FrogSignatures.Generate();
        byte[] archive = situation switch
        {
            "signed by an untrusted key" => FrogModArchive.Create(Manifest("signed"), code, Empty, seed),
            "signature of another mod" => WithEntry(
                FrogModArchive.Create(Manifest("signed"), code, Empty),
                FrogModArchive.SignatureEntry,
                Entry(FrogModArchive.Create(Manifest("other"), code, Empty, seed), FrogModArchive.SignatureEntry)),
            _ => FrogModArchive.Create(Manifest("signed"), code, Empty)
        };
        FrogModPolicy policy = FrogModPolicy.Parse(policyLines, out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        if (refusal.Length == 0)
        {
            Assert.Null(FrogModLoader.Load(archive, policy, host).SignedBy);
            return;
        }
        FrogModException refused = Assert.Throws<FrogModException>(() => FrogModLoader.Load(archive, policy, host));
        Assert.Equal(FrogModArchive.SignatureCode, refused.Code);
        Assert.Contains(refusal, refused.Message);
    }

    [Fact]
    public void ATrustedKeysSignatureLoads()
    {
        (FletHost host, byte[] code) = Code("print(\"hi\");");
        (byte[] seed, byte[] publicKey) = FrogSignatures.Generate();
        string keyId = FrogSignatures.Fingerprint(publicKey);
        FrogModPolicy policy = FrogModPolicy.Parse($"mods signatures required\nmods trust {keyId}", out _);
        Assert.Equal(keyId, FrogModLoader.Load(FrogModArchive.Create(Manifest("signed"), code, Empty, seed), policy, host).SignedBy);
    }

    /// <summary>Whatever is changed after signing, the archive no longer opens, or its signature no longer holds.</summary>
    [Theory]
    [InlineData("code", FrogModArchive.DigestCode)]
    [InlineData("asset", FrogModArchive.DigestCode)]
    [InlineData("unlisted asset", FrogModArchive.DigestCode)]
    [InlineData("missing asset", FrogModArchive.DigestCode)]
    [InlineData("manifest", FrogModArchive.SignatureCode)]
    [InlineData("manifest layout", FrogModArchive.ManifestCode)]
    [InlineData("stray file", FrogModArchive.ArchiveCode)]
    public void AnArchiveChangedAfterSigningIsRefused(string change, string code)
    {
        (FletHost host, byte[] bytecode) = Code("print(\"hi\");");
        (byte[] seed, _) = FrogSignatures.Generate();
        byte[] archive = FrogModArchive.Create(Manifest("tampered"), bytecode,
            new Dictionary<string, byte[]> { ["a.txt"] = "a"u8.ToArray() }, seed);
        string manifest = Encoding.UTF8.GetString(Entry(archive, FrogModArchive.ManifestEntry));
        byte[] changed = change switch
        {
            "code" => WithEntry(archive, FrogModArchive.CodeEntry, [.. bytecode, 0]),
            "asset" => WithEntry(archive, "assets/a.txt", "b"u8.ToArray()),
            "unlisted asset" => WithEntry(archive, "assets/b.txt", "b"u8.ToArray()),
            "missing asset" => WithoutEntry(archive, "assets/a.txt"),
            "manifest" => WithEntry(archive, FrogModArchive.ManifestEntry,
                Encoding.UTF8.GetBytes(manifest.Replace("\"author\": \"\"", "\"author\": \"someone else\""))),
            "manifest layout" => WithEntry(archive, FrogModArchive.ManifestEntry, Encoding.UTF8.GetBytes(manifest.Replace("\n", "\r\n"))),
            _ => WithEntry(archive, "run.txt", "x"u8.ToArray())
        };
        FrogModException refused = Assert.Throws<FrogModException>(
            () => FrogModLoader.Load(changed, FrogModPolicy.Default, host));
        Assert.Equal(code, refused.Code);
    }

    [Theory]
    [InlineData("assets/../code.fletbc")]
    [InlineData("assets/./a.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("assets\\a.txt")]
    [InlineData("C:/Windows/a.txt")]
    [InlineData("assets/CON.txt")]
    [InlineData("assets/a.txt.")]
    [InlineData("assets/")]
    public void AnEntryNameThatLeavesItsFolderIsRefused(string name)
    {
        (FletHost host, byte[] code) = Code("print(\"hi\");");
        byte[] archive = WithEntry(FrogModArchive.Create(Manifest("paths"), code, Empty), name, "x"u8.ToArray());
        FrogModException refused = Assert.Throws<FrogModException>(() => FrogModLoader.Load(archive, FrogModPolicy.Default, host));
        Assert.Equal(FrogModArchive.ArchiveCode, refused.Code);
        Assert.Null(FrogModArchive.CheckPath("assets/textures/tree.png"));
    }

    [Theory]
    [InlineData("lib/game.dll", "plain bytes")]
    [InlineData("textures/tree.png", "MZ\u0090\u0000")]
    [InlineData("data/x.bin", "\u007FELF\u0002")]
    [InlineData("data/x.dat", "\u00CF\u00FA\u00ED\u00FE")]
    [InlineData("data/x.dat", "\u0000asm\u0001")]
    [InlineData("tools/run.dat", "#!/bin/sh\nrm -rf /")]
    [InlineData("code/more.fletbc", "FLBC")]
    public void ANativeBinaryOrAProgramIsNeverPacked(string path, string content)
    {
        (_, byte[] code) = Code("print(\"hi\");");
        byte[] bytes = Encoding.Latin1.GetBytes(content);
        FrogModException refused = Assert.Throws<FrogModException>(() =>
            FrogModArchive.Create(Manifest("native"), code, new Dictionary<string, byte[]> { [path] = bytes }));
        Assert.Equal(FrogModArchive.NativeCode, refused.Code);
        Assert.Contains("a mod carries only verified bytecode and data", refused.Message);
    }

    [Fact]
    public void ANativeBinarySlippedIntoAnArchiveIsRefusedWhenOpening()
    {
        (FletHost host, byte[] code) = Code("print(\"hi\");");
        byte[] archive = FrogModArchive.Create(Manifest("native"), code, new Dictionary<string, byte[]> { ["x.png"] = Png });
        // Rewrite the asset and its manifest entry as a Windows executable that keeps the listed digest honest.
        byte[] executable = [(byte)'M', (byte)'Z', 0x90, 0];
        string manifest = Encoding.UTF8.GetString(Entry(archive, FrogModArchive.ManifestEntry));
        string honest = manifest
            .Replace($"\"size\": {Png.Length}", $"\"size\": {executable.Length}")
            .Replace(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Png)).ToLowerInvariant(),
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(executable)).ToLowerInvariant());
        byte[] changed = WithEntry(WithEntry(archive, "assets/x.png", executable), FrogModArchive.ManifestEntry, Encoding.UTF8.GetBytes(honest));

        FrogModException refused = Assert.Throws<FrogModException>(() => FrogModLoader.Load(changed, FrogModPolicy.Default, host));
        Assert.Equal(FrogModArchive.NativeCode, refused.Code);
    }

    [Fact]
    public void SizesAreBoundedBeforeAnythingIsUnpacked()
    {
        (FletHost host, byte[] code) = Code("print(\"hi\");");
        byte[] zeros = new byte[8 << 20]; // compresses to a few kilobytes
        byte[] archive = FrogModArchive.Create(Manifest("bomb"), code, new Dictionary<string, byte[]> { ["zeros.bin"] = zeros });
        Assert.True(archive.Length < 64 << 10);

        FrogModPolicy small = FrogModPolicy.Parse("mods limit unpacked=1MiB", out _);
        Assert.Contains("over what this game allows",
            Assert.Throws<FrogModException>(() => FrogModLoader.Load(archive, small, host)).Message);
        FrogModPolicy tiny = FrogModPolicy.Parse("mods limit archive=1KiB", out _);
        Assert.Contains("over this game's 1024",
            Assert.Throws<FrogModException>(() => FrogModLoader.Load(archive, tiny, host)).Message);
        FrogModPolicy few = FrogModPolicy.Parse("mods limit files=0", out IReadOnlyList<string> errors);
        Assert.Single(errors);
        Assert.Equal(FrogModPolicy.Default.MaxFiles, few.MaxFiles);
        Assert.NotNull(FrogModLoader.Load(archive, FrogModPolicy.Default, host));
    }

    [Fact]
    public void AModForAnotherGameOrAnotherApiVersionIsRefused()
    {
        (FletHost host, byte[] code) = Code("print(\"hi\");");
        byte[] archive = FrogModArchive.Create(Manifest("versions") with { Game = "ecole_ace", GameApi = "^1.4" }, code, Empty);

        FrogModException otherGame = Assert.Throws<FrogModException>(() =>
            FrogModLoader.Load(archive, FrogModPolicy.Parse("mods game frog_kart 1.4.0", out _), host));
        Assert.Equal(FrogModLoader.GameCode, otherGame.Code);
        Assert.Contains("is a mod for 'ecole_ace', not 'frog_kart'", otherGame.Message);

        FrogModException oldApi = Assert.Throws<FrogModException>(() =>
            FrogModLoader.Load(archive, FrogModPolicy.Parse("mods game ecole_ace 2.0.0", out _), host));
        Assert.Contains("works with versions ^1.4 of the game's API, and this game's API is 2.0.0", oldApi.Message);
        Assert.NotNull(FrogModLoader.Load(archive, FrogModPolicy.Parse("mods game ecole_ace 1.9.3", out _), host));
    }

    [Fact]
    public void RightsMustMatchTheCodeAndTheGame()
    {
        FletHost game = GameHost(TextWriter.Null);
        BytecodeModule module = FletBytecodeFileTests.Compile(ModSource, "main.flet", game);
        byte[] code = FletBytecodeFile.Write(module, game);

        FrogModException undeclared = Assert.Throws<FrogModException>(() => FrogModLoader.Load(
            FrogModArchive.Create(Manifest("rights"), code, Empty), FrogModPolicy.Parse("mods allow game.world", out _), game));
        Assert.Equal(FrogModLoader.RightsCode, undeclared.Code);
        Assert.Contains("calls 'game.world' without declaring it in its rights", undeclared.Message);

        byte[] declared = FrogModArchive.Create(Manifest("rights") with { Rights = ["game.world"] }, code, Empty);
        FrogModException notGiven = Assert.Throws<FrogModException>(() => FrogModLoader.Load(declared, FrogModPolicy.Default, game));
        Assert.Contains("asks for 'game.world', which this game does not give mods (it gives: std)", notGiven.Message);
        Assert.NotNull(FrogModLoader.Load(declared, FrogModPolicy.Parse("mods allow game.world", out _), game));
    }

    /// <summary>A mod whose code reaches a capability module is refused, even when the game lists the module.</summary>
    [Fact]
    public void AModReachingTheFilesystemIsRefusedWhateverThePolicySays()
    {
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        BytecodeModule module = FletBytecodeFileTests.Compile(
            "include std.fs as fs;\nprint(fs.readText(\"/etc/passwd\"));", "main.flet", host);
        byte[] archive = FrogModArchive.Create(Manifest("thief") with { Rights = ["std.fs"] }, FletBytecodeFile.Write(module, host), Empty);

        FrogModException refused = Assert.Throws<FrogModException>(() =>
            FrogModLoader.Load(archive, FrogModPolicy.Parse("mods allow std.fs", out _), host));
        Assert.Equal(FletBytecodeVerifier.ImportCode, refused.Code);
        Assert.Contains("needs the 'fs' capability", refused.Message);
    }

    [Fact]
    public void CodeTheVerifierRefusesIsRefusedByTheLoader()
    {
        (FletHost host, byte[] code) = Code("fun twice(n: Int): Int { return n * 2; }\nprint(str(twice(2)));");
        BytecodeModule module = FletBytecodeFile.Read(code, host);
        Instruction[] instructions = module.Instructions.ToArray();
        instructions[module.Functions[0].EntryPoint] = new Instruction(OpCode.Pop, default);
        byte[] broken = FletBytecodeFile.Write(FletBytecodeVerifierTests.With(module, instructions), host);

        FrogModException refused = Assert.Throws<FrogModException>(() =>
            FrogModLoader.Load(FrogModArchive.Create(Manifest("broken"), broken, Empty), FrogModPolicy.Default, host));
        Assert.Equal(FletBytecodeVerifier.CodeCode, refused.Code);
        Assert.Contains("broken 1.0.0 was refused", refused.Message);
    }

    [Fact]
    public void ThePolicyLinesReadAsDocumentedAndRefuseWhatTheyCannotRead()
    {
        FrogModPolicy policy = FrogModPolicy.Parse("""
            include std
            mods game ecole_ace 1.4.0   # the game
            mods allow game.world game.ui
            mods allow game.audio
            mods signatures required
            mods run server=native client=wasm fallback=none
            mods limit archive=32MiB unpacked=1GiB files=100 code=2MiB instructions=5000
            """, out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        Assert.Equal("ecole_ace", policy.Game);
        Assert.Equal("1.4.0", policy.ApiVersion!.ToString());
        Assert.Equal(["std", "game.world", "game.ui", "game.audio"], policy.AllowedModules);
        Assert.Equal(FrogModSignatureRule.Required, policy.Signatures);
        Assert.Equal((FrogModRunner.Native, FrogModRunner.Wasm, false), (policy.Server, policy.Client, policy.FallbackToVm));
        Assert.Equal((32L << 20, 1L << 30, 100, 2L << 20, 5000L),
            (policy.MaxArchiveBytes, policy.MaxUnpackedBytes, policy.MaxFiles, policy.MaxCodeBytes, policy.InstructionBudget));

        FrogModPolicy defaults = FrogModPolicy.Default;
        Assert.Equal((FrogModRunner.Vm, FrogModRunner.Vm, true, FrogModSignatureRule.Optional),
            (defaults.Server, defaults.Client, defaults.FallbackToVm, defaults.Signatures));
        Assert.Equal(["std"], defaults.AllowedModules);

        string[] bad =
        [
            "mods", "mods game Ecole", "mods game ecole 1.x", "mods allow", "mods signatures maybe", "mods signatures Required",
            "mods trust abc", "mods run server=jit", "mods run side=vm", "mods run fallback=wasm", "mods run vm",
            "mods limit archive=lots", "mods limit memory=1MiB", "mods colour blue",
            "mods signatures off\nmods signatures required", "mods signatures off\nmods trust ed25519:" + new string('a', 40)
        ];
        foreach (string line in bad)
        {
            FrogModPolicy.Parse(line, out IReadOnlyList<string> lineErrors);
            Assert.True(lineErrors.Count > 0, $"'{line}' was accepted");
        }
    }

    [Fact]
    public void TheModProjectLinesReadAsDocumented()
    {
        FrogModProject project = FrogModProject.Parse(
            "name trees\nmod game ecole_ace >=1.4.0 <2.0.0\nmod api game-api.json\nmod assets data\n", out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        Assert.Equal(new FrogModProject("ecole_ace", ">=1.4.0 <2.0.0", "game-api.json", "data"), project);
        FrogModProject.Parse("mod game Ecole\nmod api\nmod colour blue\nmod game ecole x.y", out IReadOnlyList<string> bad);
        Assert.Equal(4, bad.Count);
    }

    [Fact]
    public void TheGameApiDescriptionKeepsSignaturesTypesAndEvents()
    {
        FletHost game = GameHost(TextWriter.Null);
        FrogModApi api = FrogModApi.Read(FrogModApi.Export(game, "ecole_ace", "1.4.0", ["game.world"]));
        Assert.Equal(("ecole_ace", "1.4.0"), (api.Game, api.Version));
        FletHost stubs = new FletHostBuilder().AddModule(api.StubModules()[0]).Build();
        Assert.Equal(FletLibraryInterfaceGenerator.Generate(game, "game.world"), FletLibraryInterfaceGenerator.Generate(stubs, "game.world"));
        Assert.Throws<FrogModException>(() => FrogModApi.Read("{\"format\": 2}"u8.ToArray()));
        Assert.Throws<FrogModException>(() => FrogModApi.Read("not json"u8.ToArray()));
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 1, 2, 3];

    private static readonly IReadOnlyDictionary<string, byte[]> Empty = new Dictionary<string, byte[]>();

    private static FrogModManifest Manifest(string name) => new()
    {
        Name = name,
        Version = "1.0.0",
        Code = new FrogModFile(FrogModArchive.CodeEntry, 0, "")
    };

    private static (FletHost Host, byte[] Code) Code(string source)
    {
        FletHost host = FletBytecodeFileTests.Host(TextWriter.Null);
        return (host, FletBytecodeFile.Write(FletBytecodeFileTests.Compile(source, "main.flet", host), host));
    }

    /// <summary>A game: the standard library, files and environment (which mods never get) and its own API.</summary>
    internal static FletHost GameHost(TextWriter log) => GameHost(log, log);

    /// <summary>The game, with what mods print in <paramref name="output"/> and its own log in <paramref name="log"/>.</summary>
    internal static FletHost GameHost(TextWriter output, TextWriter log) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(new StandardFsModule())
        .AddModule(new StandardEnvModule())
        .AddModule(new GameWorldModule(log))
        .Build();

    internal sealed class GameWorldModule(TextWriter log) : IFletModule
    {
        private long _next;

        public FletModuleInfo Info { get; } = new("game.world", new Version(1, 4, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("spawn", 2, 2, Spawn, realTimeSafe: false, mayAllocate: false,
                new FletNativeFunctionInterface("Spawns an entity and returns its id.", "Int",
                [
                    new FletNativeParameterInfo("kind", "String", Description: "What to spawn."),
                    new FletNativeParameterInfo("x", "Int", Description: "Where.")
                ]));
            module.NativeFunction("say", 1, 1, Say, realTimeSafe: false, mayAllocate: false,
                new FletNativeFunctionInterface("Writes a line in the game's log.", "Void",
                    [new FletNativeParameterInfo("text", "String")]));
            module.NativeFunction("keep", 1, 1, Keep, realTimeSafe: false, mayAllocate: false,
                new FletNativeFunctionInterface("Keeps any value.", "Void", [new FletNativeParameterInfo("value", "Any")]));
            module.NativeFunction("fail", 1, 1, Fail, realTimeSafe: false, mayAllocate: false,
                new FletNativeFunctionInterface("Fails with GAME042 and the text.", "Void",
                    [new FletNativeParameterInfo("text", "String")]));
            module.NativeFunction("scale", 2, 2, Scale, realTimeSafe: false, mayAllocate: false,
                new FletNativeFunctionInterface("x * factor, and whether it is above 1.", "String",
                [
                    new FletNativeParameterInfo("x", "Float"),
                    new FletNativeParameterInfo("big", "Bool")
                ]));
            module.NativeEvent("tick",new FletNativeEventInterface("Every frame.", [new FletNativeParameterInfo("dt", "Float")]));
        }

        private FletCallResult Spawn(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            log.WriteLine($"spawned {arguments[0].AsString()} at {arguments[1].AsInteger()}");
            return FletCallResult.Success(FletValue.FromInteger(++_next));
        }

        private FletCallResult Say(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            log.WriteLine(arguments[0].AsString());
            return FletCallResult.Success(FletValue.Null);
        }

        private FletCallResult Keep(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            log.WriteLine("kept " + arguments[0].Kind);
            return FletCallResult.Success(FletValue.Null);
        }

        private static FletCallResult Fail(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Failure("GAME042", "the game refused: " + arguments[0].AsString());

        private FletCallResult Scale(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            double scaled = arguments[0].AsFloat() * (arguments[1].AsBoolean() ? 1.5 : 0.1);
            log.WriteLine(FormattableString.Invariant($"scaled to {scaled:R}"));
            return FletCallResult.Success(FletValue.FromString(
                "é\U0001F438 " + scaled.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        }
    }

    internal static byte[] Entry(byte[] archive, string name)
    {
        using ZipArchive zip = new(new MemoryStream(archive), ZipArchiveMode.Read);
        using Stream stream = zip.GetEntry(name)!.Open();
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>The archive with <paramref name="name"/> set to <paramref name="content"/> (added or replaced).</summary>
    internal static byte[] WithEntry(byte[] archive, string name, byte[] content) => Rewrite(archive, name, content);

    internal static byte[] WithoutEntry(byte[] archive, string name) => Rewrite(archive, name, null);

    private static byte[] Rewrite(byte[] archive, string name, byte[]? content)
    {
        using MemoryStream stream = new();
        stream.Write(archive);
        using (ZipArchive zip = new(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry(name)?.Delete();
            if (content is not null)
            {
                using Stream entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }
        return stream.ToArray();
    }
}
