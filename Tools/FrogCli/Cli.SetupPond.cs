using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Froglet.Packages;
using Froglet.Packages.Native;

namespace Froglet.Cli;

/// <summary>
/// The pond part of <c>frog setup</c> and <c>frog doctor</c>: the tool <c>frogengine.pond</c>, which carries tadpole's
/// page (<c>view/</c>) and the Tadpole engine (<c>engine/</c>) beside pond itself, installed for the user, an older
/// pond put aside, then checked the way an editor uses it: <c>pond --version</c>, and a <c>pond view --serve --json</c>
/// that serves the page without any environment variable.
/// </summary>
internal sealed partial class Cli
{
    private const string PondPackage = "frogengine.pond";

    /// <summary>What <c>pond --version</c> says: the version, and the page and the engine it found.</summary>
    internal sealed record PondProbe(string Executable, string? Version, bool Reports, string? Page, string? Engine, string? EngineNote, string? Failure)
    {
        public bool Complete => Failure is null && Version is not null && Page is not null && Engine is not null;
    }

    /// <summary>What a started <c>pond view --serve --json</c> answered.</summary>
    internal sealed record PondSmoke(string? Failure, bool Embed, bool Page, bool Engine, string? EngineProblem, bool EngineAnswers, string? EngineError, string? Version);

    /// <summary>The pond a shell runs from <c>~/.frog/bin</c>, else the first on the PATH; null when there is none.</summary>
    private static string? FindPond() => Installed("pond") ?? FrogNativeTools.ResolveExecutable("pond");

    /// <summary>
    /// Runs <c>pond --version</c> and reads the lines pond 0.2 adds under its features (<c>page:</c>, <c>engine:</c>); a
    /// pond that does not print them is older than the page's delivery (<see cref="PondProbe.Reports"/> false).
    /// </summary>
    internal static async Task<PondProbe> ProbePond(string executable)
    {
        FrogProcessResult result;
        try
        {
            result = await FrogProcess.RunAsync(executable, ["--version"], FrogPaths.UserHome, TimeSpan.FromSeconds(60), null, CancellationToken.None);
        }
        catch (FrogPackageException exception)
        {
            return new PondProbe(executable, null, false, null, null, null, exception.Message);
        }
        return ParsePondVersion(executable, result.ExitCode, result.Output, result.Error);
    }

    internal static PondProbe ParsePondVersion(string executable, int exitCode, string output, string error)
    {
        string? version = null;
        string? page = null, engine = null, note = null;
        bool reports = false;
        foreach (string raw in output.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("pond ", StringComparison.Ordinal) && version is null)
                version = line["pond ".Length..].Trim();
            else if (line.StartsWith("page:", StringComparison.Ordinal))
            {
                reports = true;
                string value = line["page:".Length..].Trim();
                page = value.StartsWith("none", StringComparison.Ordinal) ? null : value;
            }
            else if (line.StartsWith("engine:", StringComparison.Ordinal))
            {
                reports = true;
                string value = line["engine:".Length..].Trim();
                if (value.StartsWith("none", StringComparison.Ordinal))
                    note = value.Contains('(') ? value[(value.IndexOf('(') + 1)..].TrimEnd(')') : null;
                else
                    engine = value;
            }
        }
        if (exitCode != 0 || version is null)
            return new PondProbe(executable, null, false, null, null, null,
                $"`pond --version` answered with exit code {exitCode}: {Terminal.Truncate((error + output).Trim(), 300)}");
        return new PondProbe(executable, version, reports, page, engine, note, null);
    }

    // ───────────────────────────── frog doctor ─────────────────────────────

    private static async Task<HealthCheck> CheckPond()
    {
        string? found = FindPond();
        if (found is null)
            return new HealthCheck("pond", "pond", Health.Optional, "not installed (the graph in VS Code, JetBrains and the browser)",
                "frog setup --only pond");
        PondProbe probe = await ProbePond(found);
        string shown = DisplayPath(found);
        if (probe.Failure is not null)
            return new HealthCheck("pond", "pond", Health.Missing, $"{shown}: {probe.Failure}", "frog setup --only pond --force");
        if (!probe.Reports)
            return new HealthCheck("pond", "pond", Health.Missing,
                $"pond {probe.Version}, {shown}: too old, it has no page and no engine to report",
                "frog setup --only pond");
        string detail = $"pond {probe.Version} · page " + (probe.Page is null ? "✗ none" : "✓") +
                        " · engine " + (probe.Engine is null ? "✗ none" : "✓") + $" · {shown}";
        if (probe.Page is null)
            return new HealthCheck("pond", "pond", Health.Missing, detail, "frog setup --only pond --force");
        if (probe.Engine is null)
            return new HealthCheck("pond", "pond", Health.Optional, detail + (probe.EngineNote is null ? "" : $" ({probe.EngineNote})"),
                probe.EngineNote is { } why && why.Contains("dotnet", StringComparison.Ordinal) ? DotnetFix() : "frog setup --only pond --force");
        return new HealthCheck("pond", "pond", Health.Ok, detail);
    }

    private static string DotnetFix() => OperatingSystem.IsWindows()
        ? "install the .NET 10 runtime: winget install Microsoft.DotNet.Runtime.10 (then open a new terminal)"
        : "install the .NET 10 runtime: https://dotnet.microsoft.com/download (or set POND_DOTNET)";

    // ───────────────────────────── frog setup ─────────────────────────────

    /// <summary>
    /// Installs (or brings up to date) the tool frogengine.pond with its page and engine, puts an older pond aside, and
    /// checks the result. It asks nothing: <c>frog setup</c> is the request, <c>--no-pond</c> or <c>--only</c> the opt-out; the
    /// package's checksums and signature are checked as for every tool, and its native files are listed before they are
    /// accepted.
    /// </summary>
    private async Task<string?> SetupPond(bool force)
    {
        _out.Line();
        _out.Line("  " + _out.Bold("pond") + _out.Dim(" · the graph in VS Code, JetBrains and the browser"));
        FrogToolPaths paths = ToolPaths;
        FrogToolReceipt? receipt = FrogToolInstaller.ReadReceipt(paths, PondPackage);
        string? backup = null;
        string? done = null;

        if (receipt is not null && force)
        {
            Step($"{PondPackage} {receipt.Version} is installed; --force installs it again");
            FrogToolInstaller.Uninstall(paths, PondPackage, new FrogLaunchers());
            receipt = null;
        }

        if (receipt is null)
        {
            backup = PutOlderPondAside(paths);
            Step($"installing {PondPackage} from {DisplayRegistryForSetup()} (checksums and signature verified; none of its code runs before you accept it)");
            int code;
            try
            {
                code = await RunChild("tool", "install", PondPackage);
            }
            catch (FrogPackageException exception)
            {
                RestoreOlderPond(backup);
                throw new FrogPackageException(exception.Message, (exception.Hint is null ? "" : exception.Hint + " ") + PondInstallHint());
            }
            catch
            {
                RestoreOlderPond(backup);
                throw;
            }
            if (code != 0)
            {
                RestoreOlderPond(backup);
                throw new FrogPackageException($"{PondPackage} was not installed.", PondInstallHint());
            }
            done = "pond installed";
        }
        else
        {
            Step($"{PondPackage} {receipt.Version} is installed; looking for a newer one");
            int code;
            try
            {
                code = await RunChild("tool", "update", PondPackage);
            }
            catch (FrogPackageException exception)
            {
                // Out of reach of the registry: what is there still gets checked below.
                Warn($"could not look for an update: {exception.Message}");
                code = 0;
            }
            if (code != 0)
                throw new FrogPackageException($"{PondPackage} was not updated.", PondInstallHint());
            FrogToolReceipt? now = FrogToolInstaller.ReadReceipt(paths, PondPackage);
            if (now is not null && now.Version != receipt.Version)
                done = "pond updated";
        }

        string summary = await VerifyPond();
        _out.Line("  " + _out.Green(_out.Interactive ? "✓ " : "ok ") + _out.Bold(summary));
        return done is null ? null : summary + (backup is null ? "" : $" (the older pond is kept in {DisplayPath(backup)})");
    }

    private string DisplayRegistryForSetup()
    {
        string? environment = Environment.GetEnvironmentVariable("FROG_REGISTRY");
        string? registry = _args.Value("registry") ?? (string.IsNullOrWhiteSpace(environment) ? FrogUserConfig.Load().Registry : environment);
        return registry ?? DisplayPath(FrogPaths.DefaultRegistry);
    }

    private string PondInstallHint() =>
        "Read what frog said above. Is the package in the registry? " + Code("frog info " + PondPackage) +
        "; another registry for this: " + Code("frog setup --only pond --registry <url|folder>") +
        "; a new version waits a few days unless " + Code("--allow-new") + "; skip pond with " + Code("--no-pond") + ".";

    /// <summary>Runs <c>frog &lt;verb…&gt;</c> for the pond package with the consent <c>frog setup</c> stands for, in this terminal.</summary>
    private async Task<int> RunChild(params string[] verb)
    {
        List<string> arguments = [.. verb, "--allow-native-tool", PondPackage, "--allow-capability", "ffi"];
        if (_args.Value("registry") is { } registry)
            arguments.AddRange(["--registry", registry]);
        if (_args.Flag("allow-new"))
            arguments.Add("--allow-new");
        if (_args.Flag("allow-signer-change"))
            arguments.Add("--allow-signer-change");
        Cli child = new(_out, CliArguments.Parse([.. arguments]));
        return await child.Tool();
    }

    /// <summary>
    /// A <c>pond</c> in <c>~/.frog/bin</c> that is not a launcher of frog's (a program copied there by hand or by an
    /// older install) would be overwritten, or refused: moved to <c>~/.frog/bin/backup</c> first. Null when there was none.
    /// </summary>
    private string? PutOlderPondAside(FrogToolPaths paths)
    {
        string? existing = Installed("pond");
        if (existing is null || FrogToolIndex.Load(paths).Has("pond") || IsLauncherOfThisFrog(existing))
            return null;
        string? version = null;
        try
        {
            PondProbe old = ProbePond(existing).GetAwaiter().GetResult();
            version = old.Version;
            Step($"an older pond{(version is null ? "" : " " + version)} is at {DisplayPath(existing)}" +
                 (old.Reports ? "" : ": it has no page and no engine"));
        }
        catch (FrogPackageException)
        {
            Step($"a pond is at {DisplayPath(existing)}");
        }
        string folder = Path.Combine(FrogToolchain.Bin, "backup");
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, $"pond-{version ?? "unknown"}-{DateTime.UtcNow:yyyyMMddHHmmss}{Path.GetExtension(existing)}");
        File.Move(existing, target);
        Step($"kept as {DisplayPath(target)}");
        return target;
    }

    /// <summary>Whether <paramref name="file"/> is a launcher left by an earlier install: on Windows a link to, or a copy of, bin\frog.exe.</summary>
    private static bool IsLauncherOfThisFrog(string file)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        string frog = Path.Combine(FrogToolchain.Bin, "frog.exe");
        return File.Exists(frog) && new FileInfo(file).Length == new FileInfo(frog).Length;
    }

    private static void RestoreOlderPond(string? backup)
    {
        if (backup is null || !File.Exists(backup))
            return;
        string original = Path.Combine(FrogToolchain.Bin, FrogToolchain.ExecutableName("pond"));
        if (!File.Exists(original))
            File.Move(backup, original);
    }

    private void Step(string text) => _out.Line("    " + _out.Dim("→ ") + text);

    private void StepOk(string text) => _out.Line("    " + _out.Green(_out.Interactive ? "✓ " : "ok ") + text);

    private void StepBad(string text) => _out.Line("    " + _out.Red(_out.Interactive ? "✗ " : "FAILED ") + text);

    /// <summary>
    /// Checks the installed pond as an editor would: <c>pond --version</c>, then a server started without
    /// any variable that answers <c>/embed</c> with the token and the <c>info</c> op, and the engine's first answer. Returns the
    /// line for the summary; throws with the exact fix when the page is missing or pond does not run.
    /// </summary>
    private async Task<string> VerifyPond()
    {
        string pond = Installed("pond") ?? throw new FrogPackageException("pond was installed, but there is no pond in " + DisplayPath(FrogToolchain.Bin) + ".",
            "Rewrite the commands: " + Code("frog tool relink"));
        if (FirstOnPath("pond") is { } first && !SamePath(first, pond))
            Warn($"the PATH finds {DisplayPath(first)} before {DisplayPath(pond)}: an editor starts that one. Remove it, or put {DisplayPath(FrogToolchain.Bin)} first.");
        if (!IsOnPath(FrogToolchain.Bin))
            Warn($"{DisplayPath(FrogToolchain.Bin)} is not on the PATH: editors will not find pond until it is.");

        PondProbe probe = await ProbePond(pond);
        if (probe.Failure is not null)
        {
            StepBad("pond --version: " + probe.Failure);
            throw new FrogPackageException("The installed pond does not run.",
                "It runs native code: if frog refused it, accept it with " + Code("frog tool install " + PondPackage + " --allow-native-tool " + PondPackage) + ".");
        }
        StepOk($"pond --version: {probe.Version}" + (probe.Reports ? "" : " (no page and engine lines: an old pond)"));
        if (!probe.Reports)
            throw new FrogPackageException($"{DisplayPath(pond)} is pond {probe.Version}, which does not report its page and engine: it is not the package's.",
                "Something else is at that place. " + Code("frog setup --only pond --force") + " puts the package's there.");

        PondSmoke smoke = await SmokePond(pond);
        if (smoke.Failure is not null)
        {
            StepBad("pond view --serve --json: " + smoke.Failure);
            throw new FrogPackageException("pond started, but did not serve its page: " + smoke.Failure, PageFix(probe));
        }
        StepOk("pond view --serve --json: /embed answers 200 with the token" + (smoke.Page ? ", the page is served" : ""));
        if (!smoke.Page)
        {
            StepBad("the server has no page: " + (probe.Page is null ? "view/ was not found beside pond" : "it was found but not served"));
            throw new FrogPackageException("pond serves its API only: tadpole's page is not installed with it.", PageFix(probe));
        }
        string version = smoke.Version ?? probe.Version ?? "?";
        if (smoke.Engine && smoke.EngineAnswers)
        {
            StepOk("the Tadpole engine answers");
            return $"pond {version} with page and engine";
        }
        string why = smoke.Engine
            ? "the engine started but did not answer: " + (smoke.EngineError ?? "no reason given")
            : smoke.EngineProblem ?? "the engine was not found";
        Warn($"pond {version} has its page, but no graph engine: {why}");
        _out.Line("    " + _out.Dim("→ fix: ") + (why.Contains("dotnet", StringComparison.OrdinalIgnoreCase) || why.Contains(".NET", StringComparison.Ordinal)
            ? DotnetFix()
            : $"{Code("frog setup --only pond --force")} (and TADPOLE_ENGINE must not point to a missing file)"));
        _out.Line("    " + _out.Dim("  the page still shows a file's wires and the map; the graph's levels and edits wait for the engine."));
        return $"pond {version} with page, without the graph engine";
    }

    private string PageFix(PondProbe probe) =>
        probe.Page is null
            ? $"The package carries no view/ folder: update it ({Code("frog tool update " + PondPackage)}) or set POND_VIEW_DIST to a built page."
            : $"Run {Code("pond view --check")} to see what it found; unset POND_VIEW_DIST if it names a folder without tadpole.html or index.html.";

    /// <summary>
    /// <c>pond view --serve --json</c> in a project of its own (a temporary folder), the way an editor starts it: reads its
    /// one line, asks <c>/embed</c> and the <c>info</c> and <c>files</c> ops with the token, then closes its standard input, which stops it.
    /// </summary>
    internal static async Task<PondSmoke> SmokePond(string pond)
    {
        string work = Path.Combine(Path.GetTempPath(), "frog-pond-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "project.pad"), "project smoke {\n    include std\n}\n");
        File.WriteAllText(Path.Combine(work, "main.flet"), "fun run(): Int {\n    return 1\n}\n");
        ProcessStartInfo start = new(pond)
        {
            WorkingDirectory = work,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("view");
        start.ArgumentList.Add("--serve");
        start.ArgumentList.Add("--json");
        start.Environment["POND_CACHE"] = Path.Combine(work, ".cache");
        Process? process = null;
        try
        {
            try
            {
                process = Process.Start(start);
            }
            catch (System.ComponentModel.Win32Exception exception)
            {
                return Smoke($"cannot start {pond}: {exception.Message}");
            }
            if (process is null)
                return Smoke("cannot start pond");
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            Task<string?> first = process.StandardOutput.ReadLineAsync();
            if (await Task.WhenAny(first, Task.Delay(TimeSpan.FromSeconds(90))) != first)
                return Smoke("no line within 90 s");
            string line = await first ?? "";
            if (line.Length == 0)
            {
                await Task.WhenAny(stderr, Task.Delay(2000));
                return Smoke("pond exited without a line" + (stderr.IsCompleted ? ": " + Terminal.Truncate(stderr.Result.Trim(), 300) : ""));
            }
            JsonElement hello;
            try
            {
                hello = JsonDocument.Parse(line).RootElement.Clone();
            }
            catch (JsonException)
            {
                return Smoke("its first line is not JSON: " + Terminal.Truncate(line, 200));
            }
            if (hello.TryGetProperty("error", out JsonElement error))
                return Smoke($"{error.GetString()}: {(hello.TryGetProperty("message", out JsonElement message) ? message.GetString() : "")}");
            string? token = hello.TryGetProperty("token", out JsonElement t) ? t.GetString() : null;
            int served = hello.TryGetProperty("port", out JsonElement p) && p.TryGetInt32(out int number) ? number : 0;
            if (token is null || served == 0)
                return Smoke("its first line has no port and token: " + Terminal.Truncate(line, 200));

            using HttpClient http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(120) };
            string origin = $"http://127.0.0.1:{served}";
            string html;
            using (HttpRequestMessage embed = new(HttpMethod.Get, origin + "/embed?host=" + Uri.EscapeDataString("http://froglet-host.localhost")))
            {
                embed.Headers.Add("X-Pond-Token", token);
                using HttpResponseMessage response = await http.SendAsync(embed);
                if (response.StatusCode != System.Net.HttpStatusCode.OK)
                    return Smoke($"GET /embed answered {(int)response.StatusCode}");
                html = await response.Content.ReadAsStringAsync();
            }
            async Task<JsonElement?> Ask(string request)
            {
                using HttpRequestMessage post = new(HttpMethod.Post, origin + "/api/message");
                post.Headers.Add("X-Pond-Token", token);
                post.Content = new StringContent(JsonSerializer.Serialize(new { channel = "api", payload = request }), Encoding.UTF8, "application/json");
                using HttpResponseMessage response = await http.SendAsync(post);
                if (!response.IsSuccessStatusCode)
                    return null;
                JsonElement outer = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
                return outer.TryGetProperty("payload", out JsonElement payload) && payload.GetString() is { } text
                    ? JsonDocument.Parse(text).RootElement.Clone()
                    : null;
            }
            JsonElement? info = await Ask("{\"id\":1,\"op\":\"info\"}");
            bool pageServed = !html.Contains("not installed with this pond", StringComparison.Ordinal);
            if (info is not { } answered || !answered.TryGetProperty("ok", out JsonElement ok))
                return new PondSmoke(null, true, pageServed, false, "the info op gave no answer", false, null, null);
            if (ok.TryGetProperty("page", out JsonElement pageFlag) && pageFlag.ValueKind == JsonValueKind.False)
                pageServed = false;
            bool engine = ok.TryGetProperty("engine", out JsonElement e) && e.ValueKind == JsonValueKind.True;
            string? problem = ok.TryGetProperty("engine_problem", out JsonElement pr) && pr.ValueKind == JsonValueKind.String ? pr.GetString() : null;
            string? version = ok.TryGetProperty("version", out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            bool answers = false;
            string? engineError = null;
            if (engine)
            {
                try
                {
                    JsonElement? files = await Ask("{\"id\":2,\"op\":\"files\"}");
                    if (files is { } f && f.TryGetProperty("ok", out _))
                        answers = true;
                    else
                        engineError = files is { } g && g.TryGetProperty("error", out JsonElement why) ? why.GetString() : "no answer";
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
                {
                    engineError = exception.Message;
                }
            }
            return new PondSmoke(null, true, pageServed, engine, problem, answers, engineError, version);
        }
        finally
        {
            if (process is not null)
            {
                try
                {
                    process.StandardInput.Close();
                    if (!process.WaitForExit(5000))
                        process.Kill(entireProcessTree: true);
                }
                catch (Exception exception) when (exception is InvalidOperationException or IOException)
                {
                    // It was gone already.
                }
                process.Dispose();
            }
            try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        static PondSmoke Smoke(string failure) => new(failure, false, false, false, null, false, null, null);
    }
}
