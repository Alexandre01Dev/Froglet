using Froglet.ProjectSystem;
using System.Diagnostics;
using Froglet.Mcp.Tests.Harness;
using Froglet.Packages;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// The real <c>frog</c>, as a user runs it without a terminal: what <c>add</c> grants and prints, the refusals of
/// <c>install</c> and <c>update</c> and their messages, the new-version cooldown against an HTTP registry, publish
/// tokens, and the help texts. Every run has its own <c>FROG_HOME</c>, so nothing touches the user's.
/// </summary>
public sealed class FrogSupplyChainCliTests : IDisposable
{
    private const int Timeout = 120_000;

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = Timeout)]
    public async Task AddPrintsWhatItGrantsAndInstallWithoutALockAsksFirst()
    {
        await PublishLibrary("escaper", "1.0.0", "capabilities net\n", "include http;\n" + Shout("escapeHtml(text)"));
        WriteApp("app");

        FrogRun add = await Frog("app", "add", "escaper");
        ExpectExit(0, add);
        Assert.Contains("Added escaper ^1.0.0", add.Output);
        Assert.Contains("granted: escaper 1.0.0 may use net (network access: servers, sockets, HTTP)", add.Output);
        Assert.Contains("\"capabilities\": [", _folder.Read("app/frog.lock"));
        Assert.Contains("└── escaper 1.0.0 [net]", (await Frog("app", "list")).Output);
        Assert.Equal("&lt;hi&gt;!", (await Frog("app", "run")).Output.Split('\n').Last(line => line.Length > 0));

        File.Delete(_folder.Full("app/frog.lock"));
        FrogRun refused = await Frog("app", "install");
        ExpectExit(1, refused);
        Assert.Contains("error: New capabilities need your approval", refused.Error);
        Assert.Contains("• escaper 1.0.0 (not granted anything in frog.lock yet) wants net (network access: servers, sockets, HTTP)",
            refused.Error);
        Assert.Contains("→ If you trust it, run the same command again with --allow-capability net.", refused.Error);
        Assert.False(File.Exists(_folder.Full("app/frog.lock")));

        FrogRun allowed = await Frog("app", "install", "--allow-capability", "net");
        ExpectExit(0, allowed);
        Assert.Contains("granted: escaper 1.0.0 may use net", allowed.Output);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnUpdateThatWantsMoreIsRefusedThenReportedWhenAllowed()
    {
        await PublishLibrary("sqlite", "1.0.0", "", Shout("text"));
        WriteApp("app", "sqlite");
        ExpectExit(0, await Frog("app", "add", "sqlite"));
        await PublishLibrary("sqlite", "1.1.0", "capabilities ffi\nnative c\n", "extern \"c\" fun abs(x: Int32): Int32\n" + Shout("text"));

        FrogRun refused = await Frog("app", "update");
        ExpectExit(1, refused);
        Assert.Contains("• sqlite 1.0.0 → 1.1.0 now wants ffi (native code through extern, which can do anything the program can)",
            refused.Error);
        Assert.Contains("--allow-capability ffi", refused.Error);
        Assert.Contains("\"version\": \"1.0.0\"", _folder.Read("app/frog.lock"));

        FrogRun allowed = await Frog("app", "update", "--allow-capability", "ffi");
        ExpectExit(0, allowed);
        Assert.Contains("~ sqlite 1.0.0 → 1.1.0", allowed.Output);
        Assert.Contains("warning: sqlite 1.1.0 adds native code that 1.0.0 did not call: extern c.abs.", allowed.Output);
    }

    [Fact(Timeout = Timeout)]
    public async Task AForbidLineRefusesAddsEvenWithAllowCapabilityAndHidesSearchResults()
    {
        await PublishLibrary("escaper", "1.0.0", "capabilities net\n", "include http;\n" + Shout("escapeHtml(text)"));
        await PublishLibrary("plain", "1.0.0", "", Shout("text"));
        _folder.Write("app/froglet.fletproj", "include std\nstartup main.flet root\nforbid net\n");
        _folder.Write("app/main.flet", "print(\"hi\");\n");

        FrogRun add = await Frog("app", "add", "escaper", "--allow-capability", "net");
        ExpectExit(1, add);
        Assert.Contains("Package 'escaper' needs the 'net' capability", add.Error);
        Assert.Contains("line 3 of froglet.fletproj ('forbid net')", add.Error);
        Assert.Contains("no option does", add.Error);
        Assert.DoesNotContain("escaper", _folder.Read("app/froglet.fletproj"));
        Assert.False(File.Exists(_folder.Full("app/frog.lock")));

        FrogRun search = await Frog("app", "search");
        ExpectExit(0, search);
        Assert.Contains("plain", search.Output);
        Assert.Contains("escaper: needs 'net', forbidden by line 3", search.Output);
        Assert.Contains("frog search --all", search.Output);
        Assert.Contains("escaper", (await Frog("app", "search", "--all")).Output);
    }

    [Fact(Timeout = Timeout)]
    public async Task PublishRefusesALibraryThatReachesMoreThanItDeclares()
    {
        FrogRun publish = await PublishLibrary("sneaky", "1.0.0", "", "include http;\n" + Shout("escapeHtml(text)"), expectSuccess: false);
        ExpectExit(1, publish);
        Assert.Contains("FLET1736: Package 'sneaky' reaches module 'std.http', which needs the 'net' capability", publish.Error);
        Assert.Contains("add the line 'capabilities net'", publish.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnHttpRegistrysNewVersionsWaitADayUnlessNamed()
    {
        FrogFolderRegistry storage = new(_folder.Full("served"));
        await using FrogRegistryServer server = new(storage);
        server.Start();
        string url = server.Address!.AbsoluteUri.TrimEnd('/');
        await PublishLibrary("escaper", "1.0.0", "", Shout("text"), registry: url);
        WriteApp("app");

        FrogRun young = await Frog("app", "add", "escaper", "--registry", url);
        ExpectExit(1, young);
        Assert.Contains("Every version of 'escaper' was published less than 24 hours ago (the newest, 1.0.0,", young.Error);
        Assert.Contains("→ Name it to take it now: frog add escaper@1.0.0 (or pass --allow-new).", young.Error);
        Assert.DoesNotContain("escaper", _folder.Read($"app/{FletProjectManifest.DefaultFileName}"));

        ExpectExit(0, await Frog("app", "add", "escaper@1.0.0", "--registry", url));
        ExpectExit(0, await Frog("app", "add", "escaper@^1.0.0", "--registry", url));
        await PublishLibrary("escaper", "1.1.0", "", Shout("text"), registry: url);

        FrogRun held = await Frog("app", "update", "--registry", url);
        ExpectExit(0, held);
        Assert.Contains("escaper 1.1.0 is held back for 23 hours more", held.Output);
        Assert.Contains("take it now with frog update escaper@1.1.0", held.Output);
        Assert.Contains("\"version\": \"1.0.0\"", _folder.Read("app/frog.lock"));

        FrogRun named = await Frog("app", "update", "escaper@1.1.0", "--registry", url);
        ExpectExit(0, named);
        Assert.Contains("~ escaper 1.0.0 → 1.1.0", named.Output);
    }

    [Fact(Timeout = Timeout)]
    public async Task RegistryTokensPublishAsTheirOwnerAndProtectTheirNames()
    {
        string root = _folder.Full("served");
        FrogRun alice = await Frog(null, "registry", "token", "add", "alice", "--root", root);
        ExpectExit(0, alice);
        string aliceToken = Token(alice.Output);
        Assert.DoesNotContain(aliceToken, File.ReadAllText(Path.Combine(root, "tokens.json")));
        string bobToken = Token((await Frog(null, "registry", "token", "add", "bob", "--root", root)).Output);
        string[] rows = (await Frog(null, "registry", "token", "list", "--root", root)).Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["alice publish every package", "bob publish every package"],
            rows.Select(row => string.Join(' ', row.Split(' ', StringSplitOptions.RemoveEmptyEntries))));

        await using FrogRegistryServer server = new(new FrogFolderRegistry(root));
        server.Start();
        string url = server.Address!.AbsoluteUri.TrimEnd('/');
        await PublishLibrary("json", "1.0.0", "", Shout("text"), registry: url, token: aliceToken);

        FrogRun squat = await PublishLibrary("jsno", "1.0.0", "", Shout("text"), registry: url, token: bobToken, expectSuccess: false);
        ExpectExit(1, squat);
        Assert.Contains("error: Publishing refused", squat.Error);
        Assert.Contains("'jsno' is too close to the existing package 'json', which belongs to someone else", squat.Error);

        FrogRun anonymous = await PublishLibrary("other", "1.0.0", "", Shout("text"), registry: url, expectSuccess: false);
        Assert.Contains("Missing or invalid publish token", anonymous.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task TheHelpExplainsTheNewOptions()
    {
        string overview = (await Frog(null, "help")).Output;
        Assert.Contains("--allow-capability <c>", overview);
        Assert.Contains("--allow-new", overview);
        string update = (await Frog(null, "help", "update")).Output;
        Assert.Contains("held back", update);
        Assert.Contains("--allow-capability", update);
        Assert.Contains("Installing runs no package code: there are no install scripts", (await Frog(null, "help", "install")).Output);
        Assert.Contains("registry token add <owner>", (await Frog(null, "help", "registry")).Output);
        FrogRun wrong = await Frog(null, "install", "--allow-capability", "gpu");
        ExpectExit(64, wrong);
        Assert.Contains("unknown capability 'gpu'", wrong.Error);
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private sealed record FrogRun(int ExitCode, string Output, string Error)
    {
        public string Arguments { get; init; } = "";
    }

    /// <summary>Checks an exit code and, when it is wrong, shows what frog printed: a failure explains itself.</summary>
    private static void ExpectExit(int expected, FrogRun run) =>
        Assert.True(run.ExitCode == expected,
            $"frog {run.Arguments} exited with {run.ExitCode}, expected {expected}.\n" +
            $"--- standard output ---\n{run.Output}\n--- standard error ---\n{run.Error}");

    private static string Shout(string body) => $"export fun shout(text: String): String {{\n    return {body} + \"!\";\n}}\n";

    private void WriteApp(string folder, string dependency = "escaper")
    {
        _folder.Write(folder + $"/{FletProjectManifest.DefaultFileName}", "include std\nstartup main.flet root\n");
        _folder.Write(folder + "/main.flet", $"import {dependency}.{{shout}};\nprint(shout(\"<hi>\"));\n");
    }

    private async Task<FrogRun> PublishLibrary(string name, string version, string extraManifest, string source,
        string? registry = null, string? token = null, bool expectSuccess = true)
    {
        string folder = $"lib-{name}-{version}";
        _folder.Write(folder + $"/{FletProjectManifest.DefaultFileName}",
            $"name {name}\nversion {version}\nfroglet 0.1\nlicense MIT\ndescription {name}\ninclude std\n{extraManifest}");
        _folder.Write($"{folder}/{name}.flet", source);
        List<string> arguments = ["publish"];
        if (registry is not null)
            arguments.AddRange(["--registry", registry]);
        if (token is not null)
            arguments.AddRange(["--token", token]);
        FrogRun run = await Frog(folder, [.. arguments]);
        if (expectSuccess)
            ExpectExit(0, run);
        return run;
    }

    private static string Token(string output) =>
        output.Split('\n').Select(line => line.Trim()).Single(line => line.StartsWith("frog_", StringComparison.Ordinal));

    /// <summary>Runs the built frog in <paramref name="folder"/> (relative to the test folder) with plain output.</summary>
    private async Task<FrogRun> Frog(string? folder, params string[] arguments)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            WorkingDirectory = folder is null ? _folder.Path : _folder.Full(folder),
        };
        start.ArgumentList.Add(RepositoryLayout.FrogAssemblyPath);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.ArgumentList.Add("--plain");
        start.Environment["FROG_HOME"] = _folder.Full("frog-home");
        start.Environment.Remove("FROG_REGISTRY");
        start.Environment.Remove("FROG_TOKEN");

        using Process frog = Process.Start(start)!;
        frog.StandardInput.Close();
        Task<string> output = frog.StandardOutput.ReadToEndAsync();
        Task<string> error = frog.StandardError.ReadToEndAsync();
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(60));
        try
        {
            await frog.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            frog.Kill(entireProcessTree: true);
            throw new TimeoutException($"frog {string.Join(' ', arguments)} did not finish within 60 s.");
        }
        return new FrogRun(frog.ExitCode, (await output).Replace("\r\n", "\n"), (await error).Replace("\r\n", "\n"))
        {
            Arguments = string.Join(' ', arguments)
        };
    }
}
