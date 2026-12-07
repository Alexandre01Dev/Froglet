using System.Diagnostics;
using System.Text.Json;
using Froglet.Packages;
using Froglet.Packages.Native;
using Froglet.Packages.Projects;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

/// <summary>
/// Where the project window (Tools/ProjectWindow, built by its build.ps1) is found, and how FrogLight is asked to run
/// it. The window is a folder: <c>project.native.html</c> and its page library <c>.lily/froglet/project.dll</c> (.so,
/// .dylib), shipped as <c>project-window/</c> beside FrogLight in its release archive.
/// </summary>
internal static class FrogProjectWindow
{
    public const string FolderName = "project-window";
    public const string Page = "project.native.html";
    public const string AppName = "Froglet project";

    public static string LibraryName =>
        OperatingSystem.IsWindows() ? "project.dll" : OperatingSystem.IsMacOS() ? "project.dylib" : "project.so";

    /// <summary>Whether <paramref name="folder"/> holds a built project window.</summary>
    public static bool IsSite(string folder) =>
        File.Exists(Path.Combine(folder, Page)) && File.Exists(Path.Combine(folder, ".lily", "froglet", LibraryName));

    /// <summary>
    /// The folders looked at, in order: <c>FROG_PROJECT_WINDOW</c>, then <c>project-window/</c> beside frog, beside
    /// FrogLight, in <c>~/.frog/bin</c> and in <c>~/.frog/share</c>.
    /// </summary>
    public static IEnumerable<string> Candidates(string? fromEnvironment, string? frog, string? froglight)
    {
        // A developer's FROG_PROJECT_WINDOW (FROG_DEV=1) comes first; otherwise what is installed with frog does, and the
        // variable only fills in where nothing is.
        string? chosen = string.IsNullOrWhiteSpace(fromEnvironment) ? null : Path.GetFullPath(fromEnvironment);
        if (chosen is not null && IsDevelopment)
            yield return chosen;
        if (frog is not null && Path.GetDirectoryName(frog) is { } frogFolder)
            yield return Path.Combine(frogFolder, FolderName);
        if (froglight is not null && Path.GetDirectoryName(froglight) is { } froglightFolder)
            yield return Path.Combine(froglightFolder, FolderName);
        yield return Path.Combine(FrogPaths.Home, FolderName);
        yield return Path.Combine(FrogToolchain.Bin, FolderName);
        yield return Path.Combine(FrogToolchain.Share, FolderName);
        if (chosen is not null && !IsDevelopment)
            yield return chosen;
    }

    /// <summary>Whether this is a developer's run (<c>FROG_DEV=1</c>): the environment may then steer the project window.</summary>
    public static bool IsDevelopment => Environment.GetEnvironmentVariable("FROG_DEV") == "1";

    public static string? FindSite(string? frog, string? froglight) =>
        Candidates(Environment.GetEnvironmentVariable("FROG_PROJECT_WINDOW"), frog, froglight).FirstOrDefault(IsSite);

    /// <summary>FrogLight: <c>FROG_FROGLIGHT</c>, then <c>froglight</c> on the PATH, then the one frog setup installed.</summary>
    public static string? FindFrogLight()
    {
        // The one installed beside frog, unless a developer (FROG_DEV=1) points elsewhere.
        string? beside = FrogExecutable() is { } self && Path.GetDirectoryName(self) is { } folder &&
                         Path.Combine(folder, FrogToolchain.ExecutableName("froglight")) is { } sibling && File.Exists(sibling) ? sibling : null;
        if (Environment.GetEnvironmentVariable("FROG_FROGLIGHT") is { Length: > 0 } chosen && (IsDevelopment || beside is null))
            return File.Exists(chosen) ? Path.GetFullPath(chosen) : null;
        if (beside is not null)
            return beside;
        if (FrogNativeTools.ResolveExecutable("froglight") is { } onPath)
            return onPath;
        string installed = Path.Combine(FrogToolchain.Bin, FrogToolchain.ExecutableName("froglight"));
        return File.Exists(installed) ? installed : null;
    }

    /// <summary>
    /// This frog's executable, which the window's bridge runs: the running one, or the apphost beside frog.dll when
    /// frog runs through <c>dotnet frog.dll</c> (the bridge runs nothing but a file named frog).
    /// </summary>
    public static string? FrogExecutable()
    {
        string executable = FrogToolchain.ExecutableName("frog");
        if (Environment.ProcessPath is { } path &&
            Path.GetFileName(path).Equals(executable, StringComparison.OrdinalIgnoreCase))
            return path;
        string beside = Path.Combine(AppContext.BaseDirectory, executable);
        return File.Exists(beside) ? beside : null;
    }

    /// <summary>FrogLight's arguments: the window as a trusted app granted std.project for this one frog and folder.</summary>
    public static List<string> Arguments(string site, string frog, string directory, string mode, string folder, string name,
        string result, string? projectRoot, string? extra)
    {
        List<string> arguments =
        [
            "--site", site, "--page", Page, "--app", "--app-name", AppName,
            "--grant", "froglet-native,project",
            "--project-frog", frog, "--project-dir", directory, "--project-mode", mode,
            "--project-result", result, "--size", "1120x760",
        ];
        if (projectRoot is not null)
            arguments.AddRange(["--project-root", projectRoot]);
        if (folder.Length > 0)
            arguments.AddRange(["--project-folder", folder]);
        if (name.Length > 0)
            arguments.AddRange(["--project-name", name]);
        arguments.AddRange(SplitArguments(extra));
        return arguments;
    }

    /// <summary><c>FROG_PROJECT_WINDOW_ARGS</c>: words separated by spaces, double quotes keeping spaces in one.</summary>
    public static IEnumerable<string> SplitArguments(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            yield break;
        System.Text.StringBuilder word = new();
        bool quoted = false, any = false;
        foreach (char character in text)
        {
            if (character == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(character) && !quoted)
            {
                if (any || word.Length > 0)
                    yield return word.ToString();
                word.Clear();
                any = false;
            }
            else
            {
                word.Append(character);
            }
        }
        if (any || word.Length > 0)
            yield return word.ToString();
    }

    /// <summary>
    /// One line of the result file FrogLight writes for each run that succeeded: its verb, input and output. A record
    /// too large for the file is kept as <c>{"verb":…,"input":"","output":"","dropped":true}</c>: the run was made, what it
    /// said is not here (<paramref name="Dropped"/>).
    /// </summary>
    public sealed record Run(string Verb, string Input, string Output, bool Dropped = false);

    /// <summary>The most of the result file that is read: the host's own limit (8 MiB) and a margin.</summary>
    public const int MaxResultBytes = (8 << 20) + (64 << 10);

    public static List<Run> ReadResults(string path)
    {
        List<Run> runs = [];
        if (!File.Exists(path))
            return runs;
        byte[] bytes;
        bool cut;
        using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bytes = new byte[(int)Math.Min(stream.Length, MaxResultBytes)];
            int read = 0;
            while (read < bytes.Length)
            {
                int count = stream.Read(bytes, read, bytes.Length - read);
                if (count == 0)
                    break;
                read += count;
            }
            cut = stream.Length > bytes.Length;
            Array.Resize(ref bytes, read);
        }
        string[] lines = System.Text.Encoding.UTF8.GetString(bytes).Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            if (line.Trim().Length == 0 || (cut && index == lines.Length - 1))
                continue;
            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;
                bool dropped = root.TryGetProperty("dropped", out JsonElement flag) && flag.ValueKind == JsonValueKind.True;
                runs.Add(new Run(root.GetProperty("verb").GetString() ?? "", root.GetProperty("input").GetString() ?? "",
                    root.GetProperty("output").GetString() ?? "", dropped));
            }
            catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                // A line cut short (FrogLight stopped while writing): not a run.
            }
        }
        return runs;
    }
}
internal sealed partial class Cli
{
    /// <summary>
    /// The project window (Tools/ProjectWindow, .fletx and MOSS) in FrogLight: <c>frog new --gui</c> opens it on a new
    /// project's form, <c>frog config --gui</c> on the current project's settings. It changes nothing itself: it asks
    /// this frog (<c>frog new --from-json</c>, <c>frog config list|apply --json</c>) through std.project, so it agrees
    /// with the terminal; when it closes, frog prints what the terminal would have.
    /// </summary>
    private async Task<int> ProjectWindow(string mode)
    {
        bool creating = mode == "new";
        string command = mode switch { "new" => "frog new --gui", "config" => "frog config --gui", _ => "frog install --gui" };
        string terminal = mode switch
        {
            "new" => "frog new asks the same questions in the terminal",
            "config" => "frog config edits the same settings in the terminal",
            _ => "frog extension search, frog install <package> and frog search work in the terminal",
        };
        string? froglight = FrogProjectWindow.FindFrogLight();
        if (froglight is null)
        {
            Fail("FrogLight is not installed", $"{command} opens the project window in FrogLight, which was not found " +
                $"(FROG_FROGLIGHT, froglight on the PATH, {DisplayPath(FrogToolchain.Bin)}).",
                $"Install it with frog setup --only froglight; meanwhile, {terminal}.");
            return FailureExitCode;
        }
        string? frog = FrogProjectWindow.FrogExecutable();
        if (frog is null)
        {
            Fail("The project window needs frog's executable", $"This frog runs as {Environment.ProcessPath}, with no frog executable beside it.",
                $"Run an installed frog, or {terminal}.");
            return FailureExitCode;
        }
        string? site = FrogProjectWindow.FindSite(frog, froglight);
        if (site is null)
        {
            Fail("The project window is not installed", $"{command} opens it in FrogLight; it is the {FrogProjectWindow.FolderName} folder " +
                $"FrogLight's release archive carries, looked for beside frog, beside FrogLight, in {DisplayPath(Path.Combine(FrogPaths.Home, FrogProjectWindow.FolderName))} and in {DisplayPath(FrogToolchain.Bin)}.",
                $"Reinstall FrogLight from a release that carries it: frog setup --only froglight --force (or build it from the " +
                $"froglet repository: Tools/ProjectWindow/build.ps1, then FROG_PROJECT_WINDOW=<its site folder>); meanwhile, {terminal}.");
            return FailureExitCode;
        }

        string directory, folder = "", name = "";
        string? manifestPath = null, projectRoot = null;
        IReadOnlyDictionary<string, FrogProjectValue>? before = null;
        if (mode == "browse")
        {
            directory = Environment.CurrentDirectory;
            projectRoot = FrogProject.FindRoot(directory);
        }
        else if (creating)
        {
            directory = Environment.CurrentDirectory;
            if (_args.Positionals.FirstOrDefault() is { } given)
            {
                folder = FolderOf(given);
                name = NameOfFolder(given);
                CheckNewFolder(Path.GetFullPath(folder), folder);
            }
        }
        else
        {
            directory = ProjectRoot();
            manifestPath = FletProjectManifest.PathIn(directory);
            before = FrogProjectSettings.Read(ReadManifest(manifestPath), directory);
        }

        string resultFolder = Path.Combine(FrogPaths.Cache, "project-window");
        Directory.CreateDirectory(resultFolder);
        string result = Path.Combine(resultFolder, $"result-{Environment.ProcessId}-{Guid.NewGuid():N}.jsonl");
        ProcessStartInfo start = new(froglight)
        {
            UseShellExecute = false, WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true
        };
        // FROG_PROJECT_WINDOW_ARGS comes after the fixed arguments, so it could replace --project-frog or the grants: only a
        // developer (FROG_DEV=1) gets it.
        string? extraArguments = Environment.GetEnvironmentVariable("FROG_PROJECT_WINDOW_ARGS");
        if (!string.IsNullOrWhiteSpace(extraArguments) && !FrogProjectWindow.IsDevelopment)
        {
            Warn("FROG_PROJECT_WINDOW_ARGS is ignored unless FROG_DEV=1.");
            extraArguments = null;
        }
        foreach (string argument in FrogProjectWindow.Arguments(site, frog, directory, mode, folder, name, result, projectRoot, extraArguments))
            start.ArgumentList.Add(argument);
        start.Environment.Remove("FROG_PROJECT_WINDOW_ARGS");

        int exit;
        List<FrogProjectWindow.Run> runs;
        try
        {
            if (_out.Interactive)
                _out.Line(_out.Dim($"The project window is open ({DisplayPath(directory)}); close it to come back here."));
            using Process window = Process.Start(start) ?? throw new InvalidOperationException("FrogLight did not start.");
            // FrogLight's own log: kept (its end) for when it fails, not shown over the terminal's prompt otherwise.
            Queue<string> log = new();
            void Keep(string? line)
            {
                if (line is null)
                    return;
                lock (log)
                {
                    log.Enqueue(line);
                    if (log.Count > 20)
                        log.Dequeue();
                }
            }
            window.OutputDataReceived += (_, e) => Keep(e.Data);
            window.ErrorDataReceived += (_, e) => Keep(e.Data);
            window.BeginOutputReadLine();
            window.BeginErrorReadLine();
            await window.WaitForExitAsync();
            exit = window.ExitCode;
            runs = FrogProjectWindow.ReadResults(result);
            if (exit != 0 && runs.Count == 0)
            {
                lock (log)
                    Fail("The project window stopped", $"FrogLight exited with {exit}:\n" + string.Join('\n', log),
                        $"frog doctor checks FrogLight; meanwhile, {terminal}.");
                return FailureExitCode;
            }
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Fail("FrogLight did not start", $"{DisplayPath(froglight)}: {exception.Message}", $"frog doctor checks it; meanwhile, {terminal}.");
            return FailureExitCode;
        }
        finally
        {
            try
            {
                File.Delete(result);
            }
            catch (IOException)
            {
                // Left for the next run to ignore.
            }
        }

        if (mode == "browse")
            return ReportWindowBrowse(runs, exit);
        if (creating)
            return ReportWindowCreation(runs, directory, folder, exit);
        return ReportWindowSettings(runs, manifestPath!, directory, before!, exit);
    }

    private static string ExtensionIdOf(FrogProjectWindow.Run run)
    {
        try
        {
            using JsonDocument output = JsonDocument.Parse(run.Output);
            if (output.RootElement.TryGetProperty("extension", out JsonElement extension) && extension.TryGetProperty("id", out JsonElement id) && id.GetString() is { } text)
                return $"'{text}'";
        }
        catch (JsonException)
        {
            // frog's own output: always JSON.
        }
        return run.Input;
    }

    private int ReportWindowBrowse(List<FrogProjectWindow.Run> runs, int exit)
    {
        if (runs.Count == 0)
        {
            if (exit != 0)
            {
                Fail("The project window stopped", $"FrogLight exited with {exit}.", "frog extension search and frog search list the same packages in the terminal.");
                return FailureExitCode;
            }
            _out.Line("Nothing installed.");
            return 0;
        }
        foreach (FrogProjectWindow.Run run in runs)
        {
            string what = run.Verb switch
            {
                "extensions-install" => run.Dropped ? "Installed an extension" : $"Installed extension {ExtensionIdOf(run)}",
                "extensions-update" => run.Dropped ? "Updated an extension" : $"Updated extension {run.Input.Split('\n')[0]}",
                "extensions-remove" => $"Removed extension {run.Input}",
                "extensions-enable" => $"Enabled extension {run.Input}",
                "extensions-disable" => $"Disabled extension {run.Input}",
                "library-add" => run.Dropped ? "Added a library to the project" : $"Added {run.Input} to the project",
                _ => "",
            };
            if (what.Length > 0)
                _out.Line(what + ".");
        }
        return 0;
    }

    private int ReportWindowCreation(List<FrogProjectWindow.Run> runs, string directory, string folder, int exit)
    {
        FrogProjectWindow.Run? created = runs.LastOrDefault(run => run.Verb == "create");
        if (created is null)
        {
            if (exit != 0)
            {
                Fail("The project window stopped", $"FrogLight exited with {exit}.", "frog new asks the same questions in the terminal.");
                return FailureExitCode;
            }
            _out.Line("Nothing created.");
            return 0;
        }
        if (created.Dropped)
        {
            // Made, but the window's record of it was too large for the result file: frog cannot say what was written.
            _out.Line($"The project window created a project under {DisplayPath(Path.GetFullPath(directory))}, but its record was too large to read: look in that folder.");
            return 0;
        }
        FrogProjectSpec spec = FrogProjectJson.ReadSpec(created.Input);
        string requested = folder.Length > 0 ? folder : spec.ShortName;
        string target = Path.GetFullPath(Path.Combine(directory, requested));
        string? dependencyError = null;
        try
        {
            using JsonDocument output = JsonDocument.Parse(created.Output);
            if (output.RootElement.TryGetProperty("directory", out JsonElement made) && made.GetString() is { } madeDirectory)
                target = madeDirectory;
            if (output.RootElement.TryGetProperty("dependencyError", out JsonElement problem))
                dependencyError = problem.GetString();
        }
        catch (JsonException)
        {
            // frog's own output: always JSON; the folder computed above is the same one.
        }
        ReportCreation(spec, target, CreatedLines(spec), requested, dependencyError);
        return 0;
    }

    private int ReportWindowSettings(List<FrogProjectWindow.Run> runs, string manifestPath, string root,
        IReadOnlyDictionary<string, FrogProjectValue> before, int exit)
    {
        if (runs.All(run => run.Verb != "apply"))
        {
            if (exit != 0)
            {
                Fail("The project window stopped", $"FrogLight exited with {exit}.", "frog config edits the same settings in the terminal.");
                return FailureExitCode;
            }
            _out.Line("Nothing changed.");
            return 0;
        }
        ReportChanges(manifestPath, before, FrogProjectSettings.Read(ReadManifest(manifestPath), root), []);
        return 0;
    }
}
