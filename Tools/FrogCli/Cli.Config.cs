using System.Text;
using Froglet.Packages;
using Froglet.Packages.Projects;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── frog config (frog project) ─────────────────────────────

    /// <summary>
    /// <c>frog config</c>: reads and changes an existing project's settings, the advanced ones included, through the
    /// same model as <c>frog new</c> and the project window (FrogProjectSettings). Without a verb in a terminal, a
    /// menu; <c>list</c>, <c>get</c>, <c>set</c>, <c>unset</c>, <c>add</c>, <c>remove</c> for scripts; <c>apply</c>
    /// and <c>--json</c> for the window. Dependencies go through <c>frog add</c> and <c>frog remove</c>, so their
    /// checks (forbid, capabilities, the cooldown) apply whichever way they are changed.
    /// </summary>
    private async Task<int> Config()
    {
        if (_args.Flag("gui"))
            return await ConfigWindow();
        string? verb = _args.Positionals.FirstOrDefault();
        if (verb == "schema")
        {
            _out.Line(FrogProjectJson.Schema());
            return 0;
        }
        if (verb == "open-ide")
        {
            string ideId = Single(_args.Positionals.Skip(1).ToArray(), "frog config open-ide <ide> [--root <dir>]");
            string targetDir = _args.Value("root") is { } explicitRoot ? Path.GetFullPath(explicitRoot) : Environment.CurrentDirectory;
            FrogDetectedIde ide = FrogIdeDetectorService.Find(ideId)
                ?? throw new FrogPackageException($"IDE '{ideId}' was not found.");
            ApproveExtensionIde(ide);
            FrogIdeLauncher.Launch(ide, targetDir);
            return 0;
        }
        string root = ProjectRoot();
        // project.pad, or a froglet.fletproj not renamed yet: edited where it is.
        string manifestPath = FletProjectManifest.PathIn(root);
        string[] rest = _args.Positionals.Skip(1).ToArray();
        switch (verb)
        {
            case null when CanAsk && !_args.Flag("json"):
                return await ConfigMenu(root, manifestPath);
            case null or "list" or "ls":
                return ConfigList(root, manifestPath);
            case "get":
            {
                FrogProjectSetting setting = FrogProjectSettings.Require(Single(rest, "frog config get <setting>"));
                FrogProjectValue value = FrogProjectSettings.Get(ReadManifest(manifestPath), setting.Id, root);
                _out.Line(_args.Flag("json") ? FrogProjectJson.Value(value) : value.Display());
                return 0;
            }
            case "set":
            {
                if (rest.Length < 2)
                    throw new CliUsageException("frog config set <setting> <value…>  (frog config list shows them)");
                FrogProjectSetting setting = FrogProjectSettings.Require(rest[0]);
                return await ApplyChanges(root, manifestPath, [FrogProjectChange.Set(setting.Id, ValueFromWords(setting, rest[1..]))]);
            }
            case "unset":
                return await ApplyChanges(root, manifestPath, [FrogProjectChange.Unset(Single(rest, "frog config unset <setting>"))]);
            case "add" or "remove":
            {
                if (rest.Length < 2)
                    throw new CliUsageException($"frog config {verb} <setting> <value…>");
                IEnumerable<string> items = FrogProjectSettings.Require(rest[0]).Id == "grant"
                    ? GrantItems(rest[1..])
                    : rest[1..].SelectMany(word => word.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                List<FrogProjectChange> changes = items
                    .Select(item => verb == "add" ? FrogProjectChange.Add(rest[0], item) : FrogProjectChange.Remove(rest[0], item))
                    .ToList();
                return await ApplyChanges(root, manifestPath, changes);
            }
            case "apply":
            {
                // The window's changes, as JSON on standard input: one document, applied together or not at all.
                string json = await ReadBoundedStdin(FrogProjectJson.MaxChangesBytes);
                return await ApplyChanges(root, manifestPath, FrogProjectJson.ReadChanges(json));
            }
            default:
                throw new CliUsageException($"unknown verb '{verb}': frog config [list | get | set | unset | add | remove | apply | schema] (or --gui).");
        }
    }

    /// <summary>The project's folder: <c>--root</c>, or the nearest folder with a manifest at or above this one.</summary>
    private string ProjectRoot()
    {
        string start = _args.Value("root") is { } root ? Path.GetFullPath(root) : Environment.CurrentDirectory;
        return FrogProject.FindRoot(start) ?? throw new FrogPackageException(
            $"No Froglet project here: no {FletProjectManifest.DefaultFileName} in '{DisplayPath(start)}' or above.",
            "Create one with frog new (it asks a few questions), or make this folder one with frog init.");
    }

    private static string ReadManifest(string path) => File.ReadAllText(path, Encoding.UTF8);

    private static string Single(string[] words, string usage) =>
        words.Length == 1 ? words[0] : throw new CliUsageException(usage);

    /// <summary>
    /// The value the command line's words give: one text (the words joined), a list (words, or commas inside them),
    /// or a map (<c>name=value</c> words). <c>none</c> alone empties a list.
    /// </summary>
    internal static FrogProjectValue ValueFromWords(FrogProjectSetting setting, IReadOnlyList<string> words)
    {
        switch (setting.Kind)
        {
            case FrogProjectValueKind.Text:
            case FrogProjectValueKind.Choice:
                return FrogProjectValue.OfText(string.Join(' ', words));
            case FrogProjectValueKind.Map:
                return FrogProjectValue.OfEntries(words
                    .SelectMany(word => word.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    .Select(word =>
                    {
                        (string name, string text) = FrogProjectSettings.SplitEntry(word);
                        return new KeyValuePair<string, string>(name, text);
                    }));
            default:
                if (words is ["none"])
                    return FrogProjectValue.Empty;
                if (setting.Id == "grant")
                    return FrogProjectValue.OfItems(GrantItems(words));
                return FrogProjectValue.OfItems(words
                    .SelectMany(word => word.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
        }
    }

    /// <summary>
    /// The grants the command line's words give. A grant has spaces and commas inside (env HOME, "FROG_*"), so it is
    /// not split on them: a new one starts at each word that is a capability's name or begins with one and a space.
    /// <c>net api.example.org:443 env HOME</c> and <c>"net api.example.org:443" "env HOME, FROG_*"</c> both give two.
    /// </summary>
    internal static IReadOnlyList<string> GrantItems(IEnumerable<string> words)
    {
        List<string> items = [];
        foreach (string word in words.Select(word => word.Trim()).Where(word => word.Length > 0))
        {
            int space = word.IndexOf(' ');
            string first = space < 0 ? word : word[..space];
            if (items.Count == 0 || FrogProjectSchema.GrantCapabilities.Contains(first, StringComparer.Ordinal))
                items.Add(word);
            else
                items[^1] += " " + word;
        }
        return items;
    }

    // ───────────────────────────── list ─────────────────────────────

    private int ConfigList(string root, string manifestPath)
    {
        IReadOnlyDictionary<string, FrogProjectValue> values = FrogProjectSettings.Read(ReadManifest(manifestPath), root);
        if (_args.Flag("json"))
        {
            _out.Line(FrogProjectJson.State(manifestPath, root, values));
            return 0;
        }
        bool advanced = _args.Flag("advanced");
        _out.Line(_out.Bold($"Project {values["name"].Text ?? "(no name)"}") + _out.Dim("  " + DisplayPath(manifestPath)));
        foreach ((string title, List<FrogProjectSetting> shown) in SettingGroups(setting =>
                     setting.IsAvailable && (advanced || !setting.Advanced || !values[setting.Id].IsEmpty)))
        {
            _out.Line();
            _out.Line(_out.Bold(title));
            foreach (FrogProjectSetting setting in shown)
                _out.Line("  " + Terminal.PadVisible(setting.Id, 22) + "  " + Shown(setting, values[setting.Id]));
        }
        if (!advanced)
            _out.Line(_out.Dim("\n  Advanced settings left out: frog config list --advanced"));
        _out.Line(_out.Dim("  Change one: frog config set <setting> <value>, or frog config in a terminal for a menu."));
        return 0;
    }

    private string Shown(FrogProjectSetting setting, FrogProjectValue value) =>
        value.IsEmpty
            ? _out.Dim(setting.Default is { } fallback ? $"({fallback}, the default)" : "(not set)")
            : value.Display();

    /// <summary>
    /// The settings <paramref name="shown"/> keeps, by section: the core sections in order, then one section for each
    /// enabled extension that contributes settings, titled with its name.
    /// </summary>
    private static IEnumerable<(string Title, List<FrogProjectSetting> Settings)> SettingGroups(Func<FrogProjectSetting, bool> shown)
    {
        foreach (FrogProjectSection section in Enum.GetValues<FrogProjectSection>().Where(section => section != FrogProjectSection.Extension))
        {
            List<FrogProjectSetting> settings = FrogProjectSchema.In(section).Where(shown).ToList();
            if (settings.Count > 0)
                yield return (SectionTitle(section), settings);
        }
        foreach (IGrouping<string?, FrogProjectSetting> extension in FrogProjectSchema.Contributed.Where(shown).GroupBy(setting => setting.Extension))
            yield return (extension.First().SectionLabel ?? extension.Key ?? "Extension", extension.ToList());
    }

    private static string SectionTitle(FrogProjectSection section) => section switch
    {
        FrogProjectSection.General => "General",
        FrogProjectSection.Build => "Build",
        FrogProjectSection.Safety => "Safety",
        FrogProjectSection.Dependencies => "Dependencies",
        FrogProjectSection.Application => "Application",
        _ => "Advanced"
    };

    // ───────────────────────────── apply ─────────────────────────────

    /// <summary>
    /// Applies <paramref name="changes"/>: the manifest's settings first, written at once (or not at all), then
    /// the language packages, then the dependencies through frog add / frog remove.
    /// </summary>
    private async Task<int> ApplyChanges(string root, string manifestPath, IReadOnlyList<FrogProjectChange> changes)
    {
        string original = ReadManifest(manifestPath);
        IReadOnlyDictionary<string, FrogProjectValue> before = FrogProjectSettings.Read(original, root);

        List<FrogProjectChange> manifestChanges = changes.Where(change => change.Id != "dependencies").ToList();
        string text = FrogProjectSettings.Apply(original, manifestChanges, root);

        // Dependencies: what the changes leave, compared with what the manifest has.
        FrogProjectSetting dependencies = FrogProjectSchema.Find("dependencies")!;
        FrogProjectValue wanted = before["dependencies"];
        foreach (FrogProjectChange change in changes.Where(change => change.Id == "dependencies"))
            wanted = FrogProjectSettings.Next(dependencies, wanted, change);
        if (FrogProjectSettings.Check(dependencies, wanted) is { } dependencyError)
            throw new FrogProjectException(dependencyError, dependencies.Help);
        List<string> toRemove = before["dependencies"].Entries.Select(entry => entry.Key)
            .Where(name => wanted.Entries.All(entry => entry.Key != name)).ToList();
        List<string> toAdd = wanted.Entries
            .Where(entry => !before["dependencies"].Entries.Contains(entry))
            .Select(entry => FletGitSource.LooksLikeGit(entry.Value) ? entry.Value : $"{entry.Key}@{entry.Value}").ToList();

        List<FrogProjectChange> languages = FrogProjectSettings.FileChanges(changes).ToList();
        CheckLanguageChanges(root, languages);

        if (text != original)
            WriteAtomically(manifestPath, text);
        List<string> createdLanguages = WriteLanguages(root, languages);

        int exit = 0;
        if (toRemove.Count > 0)
            exit = await RunInside(root, ["remove", .. toRemove]);
        if (exit == 0 && toAdd.Count > 0)
            exit = await RunInside(root, ["add", .. toAdd]);

        if (_args.Flag("json"))
        {
            _out.Line(FrogProjectJson.State(manifestPath, root, FrogProjectSettings.Read(ReadManifest(manifestPath), root)));
            return exit;
        }
        ReportChanges(manifestPath, before, FrogProjectSettings.Read(ReadManifest(manifestPath), root), createdLanguages);
        return exit;
    }

    /// <summary>The settings a change made different, as <c>frog config</c> prints them.</summary>
    private void ReportChanges(string manifestPath, IReadOnlyDictionary<string, FrogProjectValue> before,
        IReadOnlyDictionary<string, FrogProjectValue> after, List<string> createdLanguages)
    {
        List<string> lines = [];
        foreach (FrogProjectSetting setting in FrogProjectSchema.Every)
        {
            if (!before[setting.Id].Equals(after[setting.Id]))
                lines.Add(Terminal.PadVisible(setting.Id, 22) + "  " + Shown(setting, after[setting.Id]));
        }
        lines.AddRange(createdLanguages.Select(id => $"language {id} created in .froglet/languages/{id}"));
        if (lines.Count == 0)
            _out.Line("Nothing changed: the project already says that.");
        else
            Succeed("Saved " + DisplayPath(manifestPath), lines);
    }

    /// <summary>A language package is added with frog new language's template; removing one deletes files, which frog leaves to you.</summary>
    private static void CheckLanguageChanges(string root, IReadOnlyList<FrogProjectChange> changes)
    {
        foreach (FrogProjectChange change in changes)
        {
            if (change.Operation is FrogProjectOperation.Remove or FrogProjectOperation.Unset or FrogProjectOperation.Set)
            {
                throw new FrogProjectException("frog config only adds language packages: removing one deletes its folder.",
                    "Delete .froglet/languages/<id> yourself if you mean it.");
            }
            string id = change.Item!;
            if (!FrogProjectSchema.LanguageId.IsMatch(id))
                throw new FrogProjectException($"'{id}' is not a language id: lower-case letters, digits and -, starting with a letter.");
            if (File.Exists(Path.Combine(root, ".froglet", "languages", id, "language.json")))
                throw new FrogProjectException($"The language '{id}' already exists.", "Edit its language.json, or pick another id.");
        }
    }

    private List<string> WriteLanguages(string root, IReadOnlyList<FrogProjectChange> changes)
    {
        List<string> created = [];
        foreach (FrogProjectChange change in changes)
        {
            string id = change.Item!;
            string directory = Path.Combine(root, ".froglet", "languages", id);
            foreach (LanguagePackageFile file in LanguagePackageTemplate.Files(id, "." + id))
            {
                string path = Path.Combine(directory, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, file.Content, new UTF8Encoding(false));
            }
            created.Add(id);
        }
        return created;
    }

    /// <summary>Writes the manifest through a file beside it, so a reader never sees half a manifest.</summary>
    private static void WriteAtomically(string path, string text)
    {
        string temporary = path + ".frog-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllText(temporary, text, new UTF8Encoding(false));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Another frog command in the project's folder (frog add / frog remove), sharing this one's options.</summary>
    private async Task<int> RunInside(string root, List<string> arguments)
    {
        if (_args.Value("registry") is { } registry)
            arguments.AddRange(["--registry", registry]);
        if (_args.Flag("allow-new"))
            arguments.Add("--allow-new");
        bool quiet = _args.Flag("json");
        if (quiet)
            arguments.Add("--plain");
        string previous = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = root;
            TextWriter output = Console.Out;
            if (quiet)
                Console.SetOut(Console.Error);
            try
            {
                return await new Cli(quiet ? Terminal.Detect(forcePlain: true) : _out, CliArguments.Parse([.. arguments])).RunAsync();
            }
            finally
            {
                Console.SetOut(output);
            }
        }
        finally
        {
            Environment.CurrentDirectory = previous;
        }
    }

    private static async Task<string> ReadBoundedStdin(int maxBytes)
    {
        char[] buffer = new char[maxBytes + 1];
        int read = 0;
        while (read < buffer.Length)
        {
            int count = await Console.In.ReadAsync(buffer.AsMemory(read));
            if (count == 0)
                break;
            read += count;
        }
        if (read > maxBytes)
            throw new FrogProjectException($"the changes are larger than {maxBytes >> 10} KiB.");
        return new string(buffer, 0, read);
    }

    // ───────────────────────────── the menu ─────────────────────────────

    /// <summary>
    /// <c>frog config</c> in a terminal: every setting numbered by section with its value; a number edits it (saved at
    /// once, through the same apply as the verbs); <c>a</c> shows the advanced ones; Enter or <c>q</c> leaves.
    /// </summary>
    private async Task<int> ConfigMenu(string root, string manifestPath)
    {
        Prompter ask = new(_out, Console.In);
        bool advanced = _args.Flag("advanced");
        while (true)
        {
            IReadOnlyDictionary<string, FrogProjectValue> values = FrogProjectSettings.Read(ReadManifest(manifestPath), root);
            List<FrogProjectSetting> shown = [];
            _out.Line();
            _out.Line(_out.Bold($"Project {values["name"].Text}") + _out.Dim("  " + DisplayPath(manifestPath)));
            foreach ((string title, List<FrogProjectSetting> settings) in SettingGroups(setting => setting.IsAvailable && (advanced || !setting.Advanced)))
            {
                _out.Line(_out.Bold(" " + title));
                foreach (FrogProjectSetting setting in settings)
                {
                    shown.Add(setting);
                    _out.Line($"  {_out.Dim($"{shown.Count,3}")}  {Terminal.PadVisible(setting.Label, 26)}  {Shown(setting, values[setting.Id])}");
                }
            }
            _out.Line(_out.Dim(advanced ? "  a: hide advanced settings · q: quit" : "  a: show advanced settings (natives, grants, languages, mods…) · q: quit"));
            Console.Out.Write("  Setting to change " + _out.Cyan("› "));
            Console.Out.Flush();
            string? answer = Console.In.ReadLine()?.Trim();
            if (answer is null or "" or "q" or "quit")
                return 0;
            if (answer == "a")
            {
                advanced = !advanced;
                continue;
            }
            FrogProjectSetting? chosen = int.TryParse(answer, out int number) && number >= 1 && number <= shown.Count
                ? shown[number - 1]
                : FrogProjectSchema.Find(answer);
            if (chosen is null)
            {
                _out.Line("  " + _out.Red("✗ ") + $"'{answer}' is not a setting: its number or its id.");
                continue;
            }
            try
            {
                if (AskChange(ask, chosen, values[chosen.Id]) is { } change)
                    await ApplyChanges(root, manifestPath, [change]);
            }
            catch (FrogPackageException exception)
            {
                _out.Line("  " + _out.Red("✗ ") + exception.Message + (exception.Hint is { } hint ? " " + _out.Dim(hint) : ""));
            }
        }
    }

    /// <summary>The question a setting asks in the menu, its current value as the default; null when unchanged.</summary>
    private static FrogProjectChange? AskChange(Prompter ask, FrogProjectSetting setting, FrogProjectValue current)
    {
        string question = $"{setting.Label}: {setting.Help}";
        switch (setting.Kind)
        {
            case FrogProjectValueKind.Choice:
            {
                IReadOnlyList<FrogProjectChoice> choices = setting.Storage == FrogProjectStorage.Header
                    ? setting.Choices!
                    : [.. setting.Choices!, new("-", "(unset)", setting.Default is null ? "remove the setting" : $"back to the default, {setting.Default}")];
                string answer = ask.Choose(question, choices, current.Text ?? "-",
                    setting.OpenChoices ? word => FrogProjectSettings.Check(setting, FrogProjectValue.OfText(word)) : null);
                return answer == "-" ? FrogProjectChange.Unset(setting.Id) : FrogProjectChange.SetText(setting.Id, answer);
            }
            case FrogProjectValueKind.Choices:
            {
                IReadOnlyList<string> answer = ask.ChooseMany(question, setting.Choices!, current.Items, allowNone: true);
                return answer.Count == 0 ? FrogProjectChange.Unset(setting.Id) : FrogProjectChange.SetItems(setting.Id, answer);
            }
            default:
            {
                string shown = setting.Kind switch
                {
                    FrogProjectValueKind.Text => current.Text ?? "",
                    FrogProjectValueKind.Map => string.Join(", ", current.Entries.Select(entry => $"{entry.Key}={entry.Value}")),
                    _ => string.Join(", ", current.Items)
                };
                string hint = setting.Kind switch
                {
                    FrogProjectValueKind.Map => "name=value, separated by commas; - to empty",
                    FrogProjectValueKind.List => "separated by commas; - to empty",
                    _ => setting.Storage == FrogProjectStorage.Header ? "" : "- to remove it"
                };
                string answer = ask.Text(question, hint, shown, word =>
                {
                    if (word == "-" && setting.Storage != FrogProjectStorage.Header)
                        return null;
                    if (word.Length == 0)
                        return setting.Storage == FrogProjectStorage.Header ? "a project needs a name." : null;
                    try
                    {
                        return FrogProjectSettings.Check(setting, ValueFromWords(setting, [word]));
                    }
                    catch (FrogPackageException exception)
                    {
                        return exception.Message;
                    }
                });
                if (answer == shown)
                    return null;
                if (answer is "-" or "")
                    return FrogProjectChange.Unset(setting.Id);
                if (setting.Storage == FrogProjectStorage.Files)
                {
                    // Language packages are only added: the new ids.
                    string? added = ValueFromWords(setting, [answer]).Items.FirstOrDefault(id => !current.Items.Contains(id));
                    return added is null ? null : FrogProjectChange.Add(setting.Id, added);
                }
                return FrogProjectChange.Set(setting.Id, ValueFromWords(setting, [answer]));
            }
        }
    }

    // ───────────────────────────── the window ─────────────────────────────

    /// <summary><c>frog config --gui</c>: the project window on this project's settings.</summary>
    private Task<int> ConfigWindow() => ProjectWindow("config");
}
