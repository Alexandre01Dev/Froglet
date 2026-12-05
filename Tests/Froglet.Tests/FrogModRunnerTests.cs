using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.Packages.Mods;
using Froglet.Packages.Native;
using Froglet.Packages.Native.Mods;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// How a game runs its mods (Docs/MODS.md, "Runners"): on the VM, natively from its own C build, with a fallback
/// to the VM or a refusal, and the same results either way. The native tests pass without running on a machine
/// with no C compiler.
/// </summary>
public sealed class FrogModRunnerTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "frog-mod-runner-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    [Fact]
    public async Task TheVmIsTheDefaultOnBothSides()
    {
        StringWriter output = new();
        (FrogLoadedMod mod, FletHost game) = Load("print(\"hello \" + str(6 * 7));", output);
        foreach (FrogModSide side in new[] { FrogModSide.Server, FrogModSide.Client })
        {
            FrogModRunResult run = await FrogModRunners.RunAsync(mod, game, FrogModPolicy.Default, side, Options(output));
            Assert.True(run.IsSuccess, run.ErrorMessage);
            Assert.Equal((FrogModRunner.Vm, FrogModRunner.Vm, null), (run.Asked, run.Ran, run.FallbackReason));
        }
        Assert.Equal("hello 42\nhello 42\n", Text(output));
    }

    [Fact]
    public async Task TheVmStopsAModPastItsBudget()
    {
        (FrogLoadedMod mod, FletHost game) = Load("var i = 0;\nwhile (true) { i = i + 1; }", TextWriter.Null);
        FrogModPolicy policy = Policy("mods limit instructions=10000");
        FrogModRunResult run = await FrogModRunners.RunAsync(mod, game, policy, FrogModSide.Server, Options(TextWriter.Null));
        Assert.Equal("FLET5001", run.ErrorCode);
    }

    /// <summary>A game function given a list cannot be called from native code: the VM runs the mod, or it is refused.</summary>
    [Fact]
    public async Task AModTheNativeRunnerCannotTakeFallsBackToTheVmOrIsRefused()
    {
        StringWriter log = new();
        FletHost game = FrogModTests.GameHost(log);
        FrogLoadedMod mod = LoadOn(game, "include game.world as world;\nworld.keep([1, 2]);", ["game.world"]);

        FrogModRunResult run = await FrogModRunners.RunAsync(mod, game, Policy("mods allow game.world\nmods run all=native"),
            FrogModSide.Client, Options(log));
        Assert.True(run.IsSuccess, run.ErrorMessage);
        Assert.Equal((FrogModRunner.Native, FrogModRunner.Vm), (run.Asked, run.Ran));
        Assert.Contains("FLETC1502", run.FallbackReason);
        Assert.Contains("'game.world.keep' cannot be called from native code: argument 1", run.FallbackReason);
        Assert.Equal("kept List\n", Text(log));

        FrogModException refused = await Assert.ThrowsAsync<FrogModException>(() => FrogModRunners.RunAsync(mod, game,
            Policy("mods allow game.world\nmods run all=native fallback=none"), FrogModSide.Server, Options(log)));
        Assert.Equal(FrogModRunners.UnavailableCode, refused.Code);
        Assert.Contains("cannot run as native code: the C backend does not compile it (FLETC1502", refused.Message);
        Assert.Equal("kept List\n", Text(log));
    }

    /// <summary>
    /// A native mod calls the game's functions over its pipe: the game's log, the mod's output, the values both ways
    /// (Int, Float, Bool, a String with characters outside Latin-1 and a surrogate pair) are the VM's. The calls that
    /// return nothing go in batches: 600 of them with batch=256 take 3 round trips, with batch=1 one each.
    /// </summary>
    [Fact]
    public async Task ANativeModCallsTheGameAsOnTheVm()
    {
        if (!HasCompiler())
            return;
        const string source = """
            include game.world as world;
            var id = world.spawn("tree", 3);
            world.say("planted " + str(id));
            var label = world.scale(2.5, true);
            print(label + " " + str(label.length));
            for (i in 0..600) { world.say("line " + str(i)); }
            print("done");
            """;
        (string Log, string Output, FrogModRunResult Run) vm = await RunWithGame(source, "mods allow game.world");
        Assert.True(vm.Run.IsSuccess, vm.Run.ErrorMessage);
        (string Log, string Output, FrogModRunResult Run) native =
            await RunWithGame(source, "mods allow game.world\nmods run all=native fallback=none");
        Assert.True(native.Run.IsSuccess, native.Run.ErrorMessage);
        Assert.Equal(FrogModRunner.Native, native.Run.Ran);
        Assert.Equal(vm.Log, native.Log);
        Assert.Equal(vm.Output, native.Output);
        Assert.StartsWith("spawned tree at 3\nplanted 1\nscaled to 3.75\nline 0\n", native.Log);
        Assert.StartsWith("é\U0001F438 3.75 8\n", native.Output);
        Assert.Equal(603, native.Run.GameCalls);
        Assert.Equal(2 + 3, native.Run.RoundTrips); // spawn, scale (with "planted" before it); says in batches of 256, 256 and 88.

        (_, _, FrogModRunResult single) =
            await RunWithGame(source, "mods allow game.world\nmods run all=native fallback=none\nmods limit batch=1");
        Assert.Equal(603, single.RoundTrips);
    }

    /// <summary>
    /// A game function's error stops a native mod where it stops it on the VM, with the game's own code: the calls
    /// queued before it ran, those after it did not, whatever the batch.
    /// </summary>
    [Fact]
    public async Task AGameFunctionsErrorEndsANativeModAsOnTheVm()
    {
        if (!HasCompiler())
            return;
        const string source = """
            include game.world as world;
            world.say("before");
            world.fail("no");
            world.say("after");
            print("printed after");
            """;
        (string Log, string Output, FrogModRunResult Run) vm = await RunWithGame(source, "mods allow game.world");
        Assert.Equal(("GAME042", "the game refused: no"), (vm.Run.ErrorCode, vm.Run.ErrorMessage));
        foreach (string batch in new[] { "256", "1" })
        {
            (string Log, string Output, FrogModRunResult Run) native = await RunWithGame(source,
                $"mods allow game.world\nmods run all=native fallback=none\nmods limit batch={batch}");
            Assert.Equal(FrogModRunner.Native, native.Run.Ran);
            Assert.Equal((vm.Run.ErrorCode, vm.Run.ErrorMessage), (native.Run.ErrorCode, native.Run.ErrorMessage));
            Assert.Equal("before\n", native.Log);
            Assert.Equal(vm.Output, native.Output);
        }
    }

    [Fact]
    public async Task WebAssemblyIsNotAvailableYetAndFallsBack()
    {
        StringWriter output = new();
        (FrogLoadedMod mod, FletHost game) = Load("print(\"vm\");", output);
        FrogModRunResult run = await FrogModRunners.RunAsync(mod, game, Policy("mods run server=native client=wasm"),
            FrogModSide.Client, Options(output));
        Assert.Equal((FrogModRunner.Wasm, FrogModRunner.Vm, FrogModRunners.WasmUnavailableReason),
            (run.Asked, run.Ran, run.FallbackReason));
        await Assert.ThrowsAsync<FrogModException>(() => FrogModRunners.RunAsync(mod, game,
            Policy("mods run client=wasm fallback=none"), FrogModSide.Client, Options(output)));
    }

    [Fact]
    public async Task ANativeModRunsFromItsCachedBuildTheSecondTime()
    {
        if (!HasCompiler())
            return;
        StringWriter output = new();
        (FrogLoadedMod mod, FletHost game) = Load("var total = 0;\nfor (i in 0..10) { total = total + i * i; }\nprint(total);", output);
        FrogModPolicy policy = Policy("mods run all=native fallback=none");
        FrogModRunResult first = await FrogModRunners.RunAsync(mod, game, policy, FrogModSide.Server, Options(output));
        Assert.True(first.IsSuccess, first.ErrorMessage);
        Assert.Equal((FrogModRunner.Native, false), (first.Ran, first.FromCache));
        FrogModRunResult second = await FrogModRunners.RunAsync(mod, game, policy, FrogModSide.Server, Options(output));
        Assert.True(second.FromCache);
        Assert.Equal("285\n285\n", Text(output));
        Assert.Single(Directory.GetDirectories(_cache));
    }

    [Fact]
    public async Task ANativeModPastTheTimeLimitIsEnded()
    {
        if (!HasCompiler())
            return;
        (FrogLoadedMod mod, FletHost game) = Load("var i = 0;\nwhile (i >= 0) { i = i + 1; if (i > 1000000) { i = 0; } }", TextWriter.Null);
        FrogModRunResult run = await FrogModRunners.RunAsync(mod, game, Policy("mods run all=native fallback=none\nmods limit time=500ms"),
            FrogModSide.Server, Options(TextWriter.Null));
        Assert.Equal(FrogModRunners.TimeLimitCode, run.ErrorCode);
        Assert.Contains("time limit (0.5 s)", run.ErrorMessage);
    }

    /// <summary>
    /// Every corpus program the C backend compiles, run as a mod on the VM and natively: the same output and the same
    /// error code. The floats include a multiply-add that a fused instruction would round differently.
    /// </summary>
    [Fact]
    public async Task NativeAndVmGiveTheSameResults()
    {
        if (!HasCompiler())
            return;
        List<(string Id, string Source)> programs =
        [
            ("multiply-add", "var a = 0.1;\nvar b = 3.0;\nvar c = -0.3;\nprint(a * b + c);\nprint(1.0 / 3.0 * 3.0 - 1.0);\nprint(2.0 / 3.0);"),
            ("error", "var xs = [1, 2];\nprint(xs[0]);\nprint(xs[5]);")
        ];
        foreach ((string id, string path, _, _) in CorpusTests.Programs())
        {
            string source = File.ReadAllText(path);
            if (!source.Contains("include", StringComparison.Ordinal) && !source.Contains("import", StringComparison.Ordinal))
                programs.Add((id, source));
        }

        int compared = 0;
        List<string> differences = [];
        foreach ((string id, string source) in programs)
        {
            StringWriter vmOutput = new();
            FletHost vmHost = FletBytecodeFileTests.Host(vmOutput);
            BytecodeModule module;
            try
            {
                module = FletBytecodeFileTests.Compile(source, "main.flet", vmHost);
            }
            catch (Xunit.Sdk.XunitException)
            {
                continue;
            }
            if (!new FletCCompiler(module, vmHost).CompileProgram().IsSuccess)
                continue;
            if (compared++ >= 12)
                break;
            FrogLoadedMod mod = Mod(module, vmHost);
            FrogModRunResult onVm = await FrogModRunners.RunAsync(mod, vmHost, FrogModPolicy.Default, FrogModSide.Server, Options(vmOutput));
            StringWriter nativeOutput = new();
            FrogModRunResult natively = await FrogModRunners.RunAsync(mod, vmHost, Policy("mods run all=native fallback=none"),
                FrogModSide.Server, Options(nativeOutput));
            Assert.Equal(FrogModRunner.Native, natively.Ran);
            if (Text(vmOutput) != Text(nativeOutput) || onVm.ErrorCode != natively.ErrorCode)
            {
                differences.Add($"{id}: VM [{onVm.ErrorCode}] {Text(vmOutput)} / native [{natively.ErrorCode}] {Text(nativeOutput)}");
            }
        }
        Assert.True(compared >= 2, "the C backend compiled fewer than two programs");
        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    /// <summary>
    /// The prologue every native mod runs first, tried by a C program of its own: once confined, it can still print
    /// and allocate within its limit, and can no longer open a file, a socket or a process, or map past the limit.
    /// </summary>
    [Fact]
    public async Task ANativeModsProcessCannotOpenFilesSocketsOrProcesses()
    {
        if (!OperatingSystem.IsLinux() || FrogNativeTools.FindCCompiler() is not { } compiler)
            return;
        Directory.CreateDirectory(_cache);
        string source = FrogModRunners.ConfinementSource(64L << 20) + """
            #include <stdio.h>
            #include <stdlib.h>
            #include <fcntl.h>
            #include <sys/socket.h>
            #include <unistd.h>
            /* Kept, so that the compiler cannot drop an allocation it would otherwise assume succeeds. */
            static void *volatile sink;
            int main(void) {
                FILE *before = fopen("/etc/hostname", "r");
                printf("before: %s\n", before != NULL ? "opened" : "refused");
                if (froglet_mod_confine() != 0) { puts("not confined"); return 1; }
                printf("file: %s\n", fopen("/etc/hostname", "r") != NULL ? "opened" : "refused");
                printf("create: %s\n", open("escape.txt", O_CREAT | O_WRONLY, 0600) >= 0 ? "opened" : "refused");
                printf("socket: %s\n", socket(AF_INET, SOCK_STREAM, 0) >= 0 ? "opened" : "refused");
                printf("fork: %s\n", fork() >= 0 ? "forked" : "refused");
                sink = malloc(1 << 20);
                printf("small: %s\n", sink != NULL ? "allocated" : "refused");
                sink = malloc((size_t)256 << 20);
                printf("large: %s\n", sink != NULL ? "allocated" : "refused");
                return 0;
            }
            """;
        await File.WriteAllTextAsync(Path.Combine(_cache, "confine.c"), source);
        FrogProcessResult built = await FrogProcess.RunAsync(compiler.Path,
            ["-std=c11", "-O2", "confine.c", "-o", "confine"], _cache, TimeSpan.FromMinutes(2), null, CancellationToken.None);
        Assert.True(built.ExitCode == 0, built.Error);
        FrogProcessResult run = await FrogProcess.RunAsync(Path.Combine(_cache, "confine"), [], _cache,
            TimeSpan.FromMinutes(1), null, CancellationToken.None);
        Assert.Equal("before: opened\nfile: refused\ncreate: refused\nsocket: refused\nfork: refused\n" +
            "small: allocated\nlarge: refused\n", run.Output.ReplaceLineEndings("\n"));
        Assert.False(File.Exists(Path.Combine(_cache, "escape.txt")));
    }

    /// <summary>
    /// Windows: the same program, run once as a plain process (the witness: every probe succeeds) and once in the
    /// mod sandbox, where its confinement check passes and it can no longer read the user's files, create one,
    /// reach a listening socket on loopback, start a process, or allocate past the limit.
    /// </summary>
    [Fact]
    public async Task OnWindowsANativeModsProcessCannotOpenFilesSocketsOrProcesses()
    {
        if (!OperatingSystem.IsWindows() || FrogNativeTools.FindCCompiler() is not { } compiler)
            return;
        Directory.CreateDirectory(_cache);
        string secret = Path.Combine(_cache, "secret.txt");
        await File.WriteAllTextAsync(secret, "the user's file");
        string source = FrogModRunners.ConfinementSource(64L << 20) + """
            #include <winsock2.h>
            #include <stdio.h>
            #include <stdlib.h>
            /* Kept, so that the compiler cannot drop an allocation it would otherwise assume succeeds. */
            static void *volatile sink;
            int main(int argc, char **argv) {
                if (argc != 4) return 3;
                printf("confined: %s\n", froglet_mod_confine() == 0 ? "yes" : "no");
                HANDLE file = CreateFileA(argv[1], GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);
                printf("file: %s\n", file != INVALID_HANDLE_VALUE ? "opened" : "refused");
                HANDLE created = CreateFileA(argv[2], GENERIC_WRITE, 0, NULL, CREATE_NEW, 0, NULL);
                printf("create: %s\n", created != INVALID_HANDLE_VALUE ? "opened" : "refused");
                if (created != INVALID_HANDLE_VALUE) CloseHandle(created);
                WSADATA wsa;
                int connected = 0;
                if (WSAStartup(MAKEWORD(2, 2), &wsa) == 0) {
                    SOCKET s = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
                    struct sockaddr_in address = {0};
                    address.sin_family = AF_INET;
                    address.sin_port = htons((u_short)atoi(argv[3]));
                    address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
                    connected = s != INVALID_SOCKET && connect(s, (struct sockaddr *)&address, sizeof address) == 0;
                }
                printf("connect: %s\n", connected ? "connected" : "refused");
                STARTUPINFOA startup = { sizeof startup };
                PROCESS_INFORMATION process;
                char command[] = "cmd.exe /c exit 0";
                BOOL started = CreateProcessA(NULL, command, NULL, NULL, FALSE, CREATE_NO_WINDOW, NULL, NULL, &startup, &process);
                printf("process: %s\n", started ? "started" : "refused");
                if (started) { WaitForSingleObject(process.hProcess, 10000); CloseHandle(process.hProcess); CloseHandle(process.hThread); }
                sink = malloc(1 << 20);
                printf("small: %s\n", sink != NULL ? "allocated" : "refused");
                sink = malloc((size_t)256 << 20);
                printf("large: %s\n", sink != NULL ? "allocated" : "refused");
                return 0;
            }
            """;
        await File.WriteAllTextAsync(Path.Combine(_cache, "confine.c"), source);
        string? target = await FrogNativeTools.TargetAsync(compiler.Path, CancellationToken.None);
        FrogProcessResult built = await FrogProcess.RunAsync(compiler.Path,
            ["-std=c11", "-O2", "confine.c", "-o", "confine.exe", .. FrogNativeTools.LinkArguments(target, ["-lws2_32"])],
            _cache, TimeSpan.FromMinutes(2), null, CancellationToken.None);
        Assert.True(built.ExitCode == 0, built.Error);
        string binary = Path.Combine(_cache, "confine.exe");

        using System.Net.Sockets.TcpListener listener = new(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

        string plainEscape = Path.Combine(_cache, "plain-escape.txt");
        FrogProcessResult plain = await FrogProcess.RunAsync(binary, [secret, plainEscape, port.ToString()], _cache,
            TimeSpan.FromMinutes(1), null, CancellationToken.None);
        Assert.Equal("confined: no\nfile: opened\ncreate: opened\nconnect: connected\nprocess: started\n" +
            "small: allocated\nlarge: allocated\n", plain.Output.ReplaceLineEndings("\n"));
        Assert.True(File.Exists(plainEscape));
        listener.AcceptTcpClient().Dispose();

        string folder = Path.Combine(_cache, "run");
        Directory.CreateDirectory(folder);
        string escape = Path.Combine(_cache, "escape.txt");
        using FrogModWindowsSandbox sandbox = FrogModWindowsSandbox.Start(binary, folder, 64L << 20,
            $"\"{secret}\" \"{escape}\" {port}");
        Task<string> output = sandbox.StandardOutput.ReadToEndAsync();
        await sandbox.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromMinutes(1)).Token);
        Assert.Equal("confined: yes\nfile: refused\ncreate: refused\nconnect: refused\nprocess: refused\n" +
            "small: allocated\nlarge: refused\n", (await output).ReplaceLineEndings("\n"));
        Assert.Equal(0, sandbox.ExitCode);
        Assert.False(File.Exists(escape));
        Assert.False(listener.Pending());
    }

    /// <summary>
    /// Windows, with no compiler needed: the system's own cmd.exe, started in the mod sandbox, cannot read a file
    /// of the user's that it reads as a plain process, nor start whoami.exe.
    /// </summary>
    [Fact]
    public async Task OnWindowsTheSandboxKeepsAProgramFromTheUsersFilesAndFromChildProcesses()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Directory.CreateDirectory(_cache);
        string secret = Path.Combine(_cache, "secret.txt");
        await File.WriteAllTextAsync(secret, "the user's file");
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        string folder = Path.Combine(_cache, "run");
        Directory.CreateDirectory(folder);

        FrogProcessResult plain = await FrogProcess.RunAsync(cmd, ["/c", "type", secret, "&", "whoami"], folder,
            TimeSpan.FromMinutes(1), null, CancellationToken.None);
        Assert.Contains("the user's file", plain.Output);
        Assert.Contains(Environment.UserName.ToLowerInvariant(), plain.Output.ToLowerInvariant());

        using FrogModWindowsSandbox sandbox = FrogModWindowsSandbox.Start(cmd, folder, 64L << 20,
            $"/c echo started & type \"{secret}\" & whoami");
        Task<string> output = sandbox.StandardOutput.ReadToEndAsync();
        Task<string> error = sandbox.StandardError.ReadToEndAsync();
        await sandbox.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromMinutes(1)).Token);
        string seen = await output + await error;
        Assert.StartsWith("started", seen);
        Assert.DoesNotContain("the user's file", seen);
        Assert.DoesNotContain(Environment.UserName.ToLowerInvariant(), seen.ToLowerInvariant());
        Assert.StartsWith("S-1-15-2-", FrogModWindowsSandbox.ContainerSid());
    }

    [Fact]
    public void TheCacheKeyChangesWithTheModTheCompilerAndTheTarget()
    {
        string key = FrogModRunners.CacheKey("sha256-a", "clang", "clang 19", "x86_64-linux-gnu", [], "int x;");
        Assert.Equal(32, key.Length);
        Assert.Equal(key, FrogModRunners.CacheKey("sha256-a", "clang", "clang 19", "x86_64-linux-gnu", [], "int x;"));
        Assert.NotEqual(key, FrogModRunners.CacheKey("sha256-b", "clang", "clang 19", "x86_64-linux-gnu", [], "int x;"));
        Assert.NotEqual(key, FrogModRunners.CacheKey("sha256-a", "gcc", "clang 19", "x86_64-linux-gnu", [], "int x;"));
        Assert.NotEqual(key, FrogModRunners.CacheKey("sha256-a", "clang", "clang 20", "x86_64-linux-gnu", [], "int x;"));
        Assert.NotEqual(key, FrogModRunners.CacheKey("sha256-a", "clang", "clang 19", "aarch64-linux-gnu", [], "int x;"));
        Assert.NotEqual(key, FrogModRunners.CacheKey("sha256-a", "clang", "clang 19", "x86_64-linux-gnu", ["-lx"], "int x;"));
        Assert.NotEqual(key, FrogModRunners.CacheKey("sha256-a", "clang", "clang 19", "x86_64-linux-gnu", [], "int y;"));
        Assert.Contains("-ffp-contract=off", FrogModRunners.NativeFlags);
    }

    [Fact]
    public void TheTimeLimitReadsAsDocumented()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), FrogModPolicy.Default.TimeLimit);
        Assert.Equal(TimeSpan.FromMilliseconds(500), Policy("mods limit time=500ms").TimeLimit);
        Assert.Equal(TimeSpan.FromSeconds(5), Policy("mods limit time=5s").TimeLimit);
        Assert.Equal(TimeSpan.FromMinutes(2), Policy("mods limit time=2min").TimeLimit);
        Assert.Equal(1L << 30, FrogModPolicy.Default.MaxMemoryBytes);
        Assert.Equal(256L << 20, Policy("mods limit memory=256MiB").MaxMemoryBytes);
        Assert.Equal(256, FrogModPolicy.Default.HostCallBatch);
        Assert.Equal(1, Policy("mods limit batch=1").HostCallBatch);
        Assert.Equal(65536, Policy("mods limit batch=65536").HostCallBatch);
        foreach (string bad in new[] { "time=0s", "time=5", "time=-1s", "time=2h", "time=100000min", "time", "memory=1MiB",
                     "batch=0", "batch=65537", "batch" })
        {
            FrogModPolicy.Parse("mods limit " + bad, out IReadOnlyList<string> errors);
            Assert.True(errors.Count == 1, bad);
        }
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private FrogModRunOptions Options(TextWriter output) => new() { CacheDirectory = _cache, Output = output };

    private static bool HasCompiler() => FrogNativeTools.FindCCompiler() is not null;

    private static string Text(StringWriter writer) => writer.ToString().ReplaceLineEndings("\n");

    private static FrogModPolicy Policy(string lines)
    {
        FrogModPolicy policy = FrogModPolicy.Parse(lines, out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        return policy;
    }

    private static (FrogLoadedMod Mod, FletHost Game) Load(string source, TextWriter output)
    {
        FletHost game = FletBytecodeFileTests.Host(output);
        return (LoadOn(game, source, []), game);
    }

    /// <summary>A game.world mod run under <paramref name="policyLines"/>: the game's log, what it printed, the result.</summary>
    private async Task<(string Log, string Output, FrogModRunResult Run)> RunWithGame(string source, string policyLines)
    {
        StringWriter output = new(), log = new();
        FletHost game = FrogModTests.GameHost(output, log);
        FrogLoadedMod mod = LoadOn(game, source, ["game.world"]);
        FrogModRunResult run = await FrogModRunners.RunAsync(mod, game, Policy(policyLines), FrogModSide.Server, Options(output));
        return (Text(log), Text(output), run);
    }

    private static FrogLoadedMod LoadOn(FletHost game, string source, IReadOnlyList<string> rights)
    {
        BytecodeModule module = FletBytecodeFileTests.Compile(source, "main.flet", game);
        byte[] archive = FrogModArchive.Create(new FrogModManifest
        {
            Name = "runner",
            Version = "1.0.0",
            Rights = rights,
            Code = new FrogModFile(FrogModArchive.CodeEntry, 0, "")
        }, FletBytecodeFile.Write(module, game), new Dictionary<string, byte[]>());
        FrogModPolicy policy = FrogModPolicy.Parse(rights.Count == 0 ? "" : "mods allow " + string.Join(' ', rights), out _);
        return FrogModLoader.Load(archive, policy, game);
    }

    private static FrogLoadedMod Mod(BytecodeModule module, FletHost game)
    {
        byte[] archive = FrogModArchive.Create(new FrogModManifest
        {
            Name = "corpus",
            Version = "1.0.0",
            Code = new FrogModFile(FrogModArchive.CodeEntry, 0, "")
        }, FletBytecodeFile.Write(module, game), new Dictionary<string, byte[]>());
        return FrogModLoader.Load(archive, FrogModPolicy.Default, game);
    }
}
