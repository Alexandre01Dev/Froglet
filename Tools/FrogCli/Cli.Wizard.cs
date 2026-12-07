using System.Text;
using System.Text.Json;
using Froglet.Packages;
using Froglet.Packages.Projects;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── frog new: the wizard and its flags ─────────────────────────────

    /// <summary>Whether <c>frog new</c> asks its questions: no name in a terminal, or <c>--wizard</c>.</summary>
    private bool WantsWizard => _args.Flag("wizard") || (_args.Positionals.Count == 0 && CanAsk && !_args.Flag("yes"));

    /// <summary>
    /// The project <c>frog new</c>'s flags describe, every flag unsaid taking its default. The wizard starts from it,
    /// so a flag given with <c>--wizard</c> is the default of its question.
    /// </summary>
    private FrogProjectSpec SpecFromFlags(string name)
    {
        string kind = "app";
        string? templateId = null;
        bool defaultUi = false;
        if (_args.Value("kind") is { } kindText)
        {
            if (!FrogProjectCreator.TryParseKind(kindText, out kind))
                throw new CliUsageException($"unknown kind '{kindText}'. Kinds: {string.Join(", ", FrogProjectSchema.Kinds.Select(k => k.Value))}.");
            if (_args.Value("template") is not null)
                throw new CliUsageException("--kind and --template say the same thing: give one.");
        }
        else if (_args.Value("template") is { } templateText)
        {
            if (templateText.StartsWith("core:", StringComparison.OrdinalIgnoreCase))
            {
                if (!FrogProjectCatalog.TryParseCoreTemplateId(templateText, out kind))
                    throw new CliUsageException($"unknown template '{templateText}'.");
                templateId = templateText;
            }
            else if (templateText.StartsWith("example:", StringComparison.OrdinalIgnoreCase))
            {
                BuiltInExample builtIn = FrogProjectCatalog.FindBuiltInExample(templateText)
                    ?? throw new CliUsageException($"unknown example template '{templateText}'.");
                templateId = "example:" + builtIn.Id;
                kind = builtIn.Kind;
                defaultUi = builtIn.Ui;
            }
            else if (templateText.StartsWith("ext:", StringComparison.Ordinal))
            {
                var extItem = FrogProjectCatalog.FindExtensionItem(templateText)
                    ?? throw new CliUsageException($"unknown extension template '{templateText}'.");
                templateId = templateText;
                kind = extItem.Template?.Kind ?? "app";
                defaultUi = extItem.Template?.Ui ?? false;
            }
            else
            {
                kind = FrogTemplates.NameOf(SelectTemplate()) switch { "web" => "site", string other => other };
            }
        }
        else if (_args.Flag("lib"))
        {
            kind = FrogTemplates.NameOf(SelectTemplate()) switch { "web" => "site", string other => other };
        }
        if (_args.Flag("ui") && _args.Flag("no-ui"))
            throw new CliUsageException("--ui and --no-ui disagree: pick one.");

        FrogProjectSpec spec = new()
        {
            Name = name,
            Kind = kind,
            TemplateId = templateId,
            Targets = ListFlag("targets") ?? (kind == "site" ? ["web"] : ["vm"]),
            Ui = _args.Flag("ui") || (!_args.Flag("no-ui") && defaultUi),
            Forbid = ListFlag("forbid") ?? [],
            License = _args.Value("license") is { } license ? (license == "none" ? null : license) : "MIT",
            Description = _args.Value("description"),
            Platforms = ListFlag("platforms") ?? [],
            Dependencies = _args.Repeated.Where(option => option.Name == "dep").Select(option => option.Value).ToList(),
            LanguageExtension = _args.Value("extension")
        };
        return spec;
    }

    /// <summary><c>--targets vm,native</c> → [vm, native]; <c>none</c> → []; absent → null.</summary>
    private IReadOnlyList<string>? ListFlag(string name)
    {
        if (_args.Value(name) is not { } text)
            return null;
        if (text == "none")
            return [];
        return text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
    }

    /// <summary>
    /// The step-by-step <c>frog new</c>: the name, the kind, then only the questions that kind needs, each with its
    /// default; a summary with the command line that makes the same project without questions; a confirmation.
    /// </summary>
    private FrogProjectSpec? RunWizard(string? givenName)
    {
        Prompter ask = new(_out, Console.In);
        try
        {
            return RunWizardSteps(ask, givenName);
        }
        catch (WizardCancelledException)
        {
            _out.Line();
            _out.Line(_out.Dim("  Cancelled."));
            return null;
        }
    }

    private FrogProjectSpec? RunWizardSteps(Prompter ask, string? givenName)
    {
        if (_out.Interactive)
        {
            _out.Line();
            foreach (string line in Frogs.Banner(_out, "New Froglet project", "Arrows / j·k move · Space toggle · Esc cancels"))
                _out.Line(line);
        }
        FrogProjectSpec defaults = SpecFromFlags(givenName ?? "my_project");

        if (_out.AnsiKeys && !Console.IsInputRedirected)
            ask.Step(1, 3, "Project identity & kind");
        string name = givenName ?? ask.Text("Name of the project",
            "owner.name (ada.weather), or one word · the folder takes the last part", defaults.Name,
            answer => FletPackageNaming.Refusal(answer) ?? FolderProblem(FletPackageNaming.ShortName(answer)));

        string kind = ask.Choose("What are you making?", FrogProjectSchema.Kinds, defaults.Kind);
        if (kind == "language")
        {
            if (_out.AnsiKeys && !Console.IsInputRedirected)
                ask.Step(2, 3, "Language settings");
            string extension = ask.Text("File extension of the language", "a dot then letters: .toy", defaults.LanguageExtension ?? "." + FletPackageNaming.ShortName(name),
                answer => FrogProjectCreator.IsExtension(answer) ? null : $"'{answer}' is not a file extension: a dot, then letters and digits.");
            string? languageLicense = AskLicense(ask, defaults.License);
            if (_out.AnsiKeys && !Console.IsInputRedirected)
                ask.Step(3, 3, "Review & confirm");
            return Confirm(ask, defaults with { Name = name, Kind = kind, LanguageExtension = extension, License = languageLicense, Targets = ["vm"] });
        }
        if (kind == "pack")
        {
            if (_out.AnsiKeys && !Console.IsInputRedirected)
                ask.Step(2, 3, "Pack dependencies & license");
            // A pack has no code: no targets, window, platforms or forbid to ask about, only what it brings.
            string? packLicense = AskLicense(ask, defaults.License);
            FrogProjectSpec pack = defaults with { Name = name, Kind = kind, Targets = ["vm"], Ui = false, Platforms = [], Forbid = [], License = packLicense };
            string members = ask.Text("Packages it brings", "each in full, owner first (frogengine.gpu, or frogengine.gpu@^0.3.0), separated by commas; - for none yet",
                defaults.Dependencies.Count == 0 ? "-" : string.Join(",", defaults.Dependencies),
                answer => answer == "-" || answer.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .All(member => FrogProjectCreator.Check(pack with { Dependencies = [member] }) is null)
                    ? null
                    : "each package in full, owner first (frogengine.gpu, or frogengine.gpu@^0.3.0), separated by commas.");
            if (_out.AnsiKeys && !Console.IsInputRedirected)
                ask.Step(3, 3, "Review & confirm");
            return Confirm(ask, pack with
            {
                Dependencies = members == "-"
                    ? []
                    : members.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            });
        }

        if (_out.AnsiKeys && !Console.IsInputRedirected)
            ask.Step(2, 3, "Targets, platforms & packages");
        IReadOnlyList<string> targets = ask.ChooseMany("Where does it run?", FrogProjectSchema.Targets,
            kind == "site" && defaults.Targets is ["vm"] ? ["web"] : defaults.Targets, allowNone: false);
        bool ui = kind is "app" or "game" && ask.YesNo("Give it a window? (.fletx components with MOSS styles)",
            "an interface written in Froglet, shown by FrogLight or a browser", defaults.Ui);
        IReadOnlyList<string> platforms = ask.ChooseMany("Which platforms does it ship on?", FrogProjectSchema.Platforms,
            defaults.Platforms, allowNone: true);
        IReadOnlyList<string> forbid = ask.ChooseMany("What may it never use? (nor any of its dependencies)",
            FrogProjectSchema.ForbiddenCapabilities.Take(5).ToList(), defaults.Forbid, allowNone: true);
        string? license = AskLicense(ask, defaults.License);
        string dependencies = ask.Text("Packages to add from frogpkg", "owner.name, or owner.name@range, separated by commas; - for none",
            defaults.Dependencies.Count == 0 ? "-" : string.Join(",", defaults.Dependencies),
            answer => answer == "-" || answer.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .All(dependency => FrogProjectCreator.Check(defaults with { Name = name, Dependencies = [dependency] }) is null)
                ? null
                : "owner.name (frogengine.gpu) or that and a range (frogengine.gpu@^1.2.0), separated by commas.");

        if (_out.AnsiKeys && !Console.IsInputRedirected)
            ask.Step(3, 3, "Review & confirm");
        return Confirm(ask, defaults with
        {
            Name = name,
            Kind = kind,
            Targets = targets,
            Ui = ui,
            Platforms = platforms,
            Forbid = forbid,
            License = license,
            Dependencies = dependencies == "-"
                ? []
                : dependencies.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
        });
    }

    private static string? AskLicense(Prompter ask, string? current) =>
        ask.Choose("License", [.. FrogProjectSchema.Licenses, new("none", "None", "no license line: not publishable")],
            current ?? "none",
            answer => FrogProjectSchema.License.IsMatch(answer) ? null : $"'{answer}' is not an SPDX license id (MIT, Apache-2.0…).") switch
        {
            "none" => null,
            string chosen => chosen
        };

    /// <summary>The summary, the equivalent command line, and the last word.</summary>
    private FrogProjectSpec? Confirm(Prompter ask, FrogProjectSpec spec)
    {
        if (FrogProjectCreator.Check(spec) is { } error)
            throw new CliUsageException(error);
        _out.Line();
        _out.Line(_out.Bold("Summary"));
        foreach ((string label, string value) in SummaryOf(spec))
            _out.Line("  " + Terminal.PadVisible(_out.Dim(label), 14) + value);
        _out.Line();
        _out.Line(_out.Dim("  The same without questions:"));
        _out.Line("  " + Code(CommandLineOf(spec)));
        return ask.YesNo("Create it?", "", true) ? spec : null;
    }

    private static IEnumerable<(string Label, string Value)> SummaryOf(FrogProjectSpec spec)
    {
        yield return ("name", spec.Name);
        yield return ("kind", FrogProjectSchema.Kinds.First(kind => kind.Value == spec.Kind).Label);
        if (spec.Kind == "language")
        {
            yield return ("extension", spec.LanguageExtension ?? "." + spec.ShortName);
        }
        else if (spec.Kind == "pack")
        {
            yield return ("packages", spec.Dependencies.Count == 0 ? "none yet (frog add)" : string.Join(", ", spec.Dependencies));
        }
        else
        {
            yield return ("targets", string.Join(", ", spec.Targets));
            yield return ("window", spec.Ui ? ".fletx + MOSS" : "none");
            yield return ("platforms", spec.Platforms.Count == 0 ? "this machine's" : string.Join(", ", spec.Platforms));
            yield return ("forbid", spec.Forbid.Count == 0 ? "nothing" : string.Join(", ", spec.Forbid));
            yield return ("packages", spec.Dependencies.Count == 0 ? "none" : string.Join(", ", spec.Dependencies));
        }
        yield return ("license", spec.License ?? "none");
    }

    /// <summary>The <c>frog new</c> command line that makes <paramref name="spec"/> without a question.</summary>
    internal static string CommandLineOf(FrogProjectSpec spec)
    {
        StringBuilder line = new($"frog new {spec.Name}");
        if (spec.Kind != "app")
            line.Append(" --kind ").Append(spec.Kind);
        if (spec.Kind == "language")
        {
            if (spec.LanguageExtension is { } extension && extension != "." + spec.ShortName)
                line.Append(" --extension ").Append(extension);
        }
        else if (spec.Kind == "pack")
        {
            foreach (string dependency in spec.Dependencies)
                line.Append(" --dep ").Append(ShellWord(dependency));
        }
        else
        {
            IReadOnlyList<string> defaultTargets = spec.Kind == "site" ? ["web"] : ["vm"];
            if (!spec.Targets.SequenceEqual(defaultTargets))
                line.Append(" --targets ").Append(string.Join(',', spec.Targets));
            if (spec.Ui)
                line.Append(" --ui");
            if (spec.Platforms.Count > 0)
                line.Append(" --platforms ").Append(string.Join(',', spec.Platforms));
            if (spec.Forbid.Count > 0)
                line.Append(" --forbid ").Append(string.Join(',', spec.Forbid));
            foreach (string dependency in spec.Dependencies)
                line.Append(" --dep ").Append(ShellWord(dependency));
        }
        if (spec.License != "MIT")
            line.Append(" --license ").Append(spec.License ?? "none");
        if (spec.Description is { Length: > 0 } description)
            line.Append(" --description ").Append(ShellWord(description));
        return line.ToString();
    }

    private static string ShellWord(string text) =>
        text.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.' or '@' or '^' or '~' or ',')
            ? text
            : "\"" + text.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>Why a project of that name cannot be made here, or null.</summary>
    private static string? FolderProblem(string name)
    {
        string directory = Path.GetFullPath(name);
        if (File.Exists(directory))
            return $"'{name}' is a file here: pick another name.";
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
            return $"the folder '{name}' already exists and is not empty: pick another name.";
        return null;
    }

    /// <summary>Writes the project of <paramref name="spec"/> in <paramref name="directory"/>, then adds its packages.</summary>
    private async Task<int> CreateProject(FrogProjectSpec spec, string directory, string? requested)
    {
        if (FrogProjectCreator.Check(spec) is { } error)
            throw new CliUsageException(error);

        // Trust check before running an extension's generator for the first time.
        string? generatorFile = null;
        if (spec.TemplateId is { } templateId &&
            FrogProjectCatalog.FindExtensionItem(templateId) is { } extItem &&
            extItem.Entry.Manifest?.Generator is { } generator)
        {
            if (!extItem.Entry.Record.GeneratorTrusted && !spec.TrustGenerator && !_args.Flag("trust-generator") && !_args.Flag("yes"))
            {
                if (!CanAsk)
                {
                    throw new FrogPackageException(
                        $"Extension '{extItem.Entry.Record.Id}' has a generator script '{generator}' that requires trust confirmation.",
                        "Run frog new in a terminal and answer, or pass `--trust-generator` / `--yes` there: the project window cannot confirm a generator for you.");
                }
                Prompter ask = new(_out, Console.In);
                if (!ask.YesNo($"Trust and run generator '{generator}' from '{extItem.Entry.Record.Name}'?",
                        "This runs the extension's .flet generator once to finish creating the project.", @default: false))
                {
                    _out.Line("Cancelled.");
                    return FailureExitCode;
                }
            }
            FrogExtensions.MarkGeneratorTrusted(extItem.Entry.Record.Id);
            generatorFile = extItem.Entry.Manifest.PathOf(generator);
        }

        IReadOnlyList<FrogTemplateFile> files = FrogProjectCreator.Files(spec);
        IReadOnlyList<LanguagePackageFile> languageFiles = [];
        if (spec.Kind == "language")
        {
            try
            {
                languageFiles = LanguagePackageTemplate.Files(spec.ShortName, spec.LanguageExtension ?? "." + spec.ShortName);
            }
            catch (ArgumentException exception)
            {
                throw new CliUsageException(exception.Message);
            }
        }

        Directory.CreateDirectory(directory);
        List<string> created = [];
        foreach (FrogTemplateFile file in files)
            Write(directory, file, created);
        foreach (LanguagePackageFile file in languageFiles)
        {
            string relative = $".froglet/languages/{spec.ShortName}/{file.Path}";
            Write(directory, new FrogTemplateFile(relative, file.Content, file.Description), created);
        }

        int exit = 0;
        if (generatorFile is not null)
        {
            exit = await RunInside(directory, ["run", "--vm", generatorFile, "--", directory]);
            if (exit != 0)
                throw new FrogPackageException($"Extension generator '{Path.GetFileName(generatorFile)}' failed (exit {exit}).");
        }

        string? dependencyError = null;
        if (spec.Dependencies.Count > 0)
            (exit, dependencyError) = await AddInside(directory, spec.Dependencies);

        if (exit == 0 && !_args.Flag("no-open") && _args.Value("open") is { } openIde)
        {
            FrogDetectedIde ide = RequireIde(openIde);
            ApproveExtensionIde(ide);
            FrogIdeLauncher.Launch(ide, directory);
        }

        if (_args.Flag("json"))
        {
            _out.Line(CreationJson(spec, directory, files.Select(file => file.Path).Concat(
                languageFiles.Select(file => $".froglet/languages/{spec.ShortName}/{file.Path}")), dependencyError));
            return exit;
        }
        ReportCreation(spec, directory, created, requested, dependencyError);
        return exit;
    }

    /// <summary>
    /// An IDE an extension declares is started only once the user has said so, here, for this program: the extension chose
    /// where to look, and what it found runs with the user's rights. The answer is kept in <c>~/.frog/config</c>
    /// (<c>ide-trust.&lt;extension&gt;.&lt;ide&gt;</c> = the program) and holds for that program only. Neither <c>--yes</c> nor
    /// a window can give it: without a terminal frog refuses and says how.
    /// </summary>
    private void ApproveExtensionIde(FrogDetectedIde ide)
    {
        if (!ide.Source.StartsWith("ext:", StringComparison.Ordinal) || ide.Executable is null)
            return;
        string extension = ide.Source["ext:".Length..];
        string key = $"ide-trust.{extension}.{ide.Id}";
        FrogUserConfig config = FrogUserConfig.Load();
        if (string.Equals(config.Get(key), ide.Executable, StringComparison.Ordinal))
            return;
        if (!CanAsk)
        {
            throw new FrogPackageException(
                $"The extension '{extension}' starts '{ide.Executable}' as {ide.Name}, and you have not allowed that yet.",
                $"Allow it once, in a terminal: frog config open-ide {ide.Id}");
        }
        Prompter ask = new(_out, Console.In);
        if (!ask.YesNo($"The extension '{extension}' wants to start {ide.Executable} ({ide.Name}). Allow it?",
                "Only this program, from this extension. It runs with your rights.", @default: false))
            throw new FrogPackageException($"{ide.Name} was not started.");
        config.Set(key, ide.Executable);
    }

    private static FrogDetectedIde RequireIde(string id)
    {
        IReadOnlyList<FrogDetectedIde> all = FrogIdeDetectorService.DetectAll();
        FrogDetectedIde? found = all.FirstOrDefault(ide => string.Equals(ide.Id, id, StringComparison.OrdinalIgnoreCase));
        if (found is { Available: true })
            return found;
        string available = string.Join(", ", all.Where(ide => ide.Available).Select(ide => ide.Id));
        throw new FrogPackageException(
            found is null ? $"Unknown IDE '{id}'." : $"IDE '{found.Name}' ({found.Id}) is not installed.",
            available.Length > 0 ? $"Detected IDEs: {available}" : "No supported IDE was detected on this machine.");
    }

    /// <summary>The lines <c>frog new</c> prints for the files of <paramref name="spec"/>, as it writes them.</summary>
    private List<string> CreatedLines(FrogProjectSpec spec)
    {
        List<string> lines = FrogProjectCreator.Files(spec).Select(CreatedLine).ToList();
        if (spec.Kind == "language")
        {
            lines.AddRange(LanguagePackageTemplate.Files(spec.ShortName, spec.LanguageExtension ?? "." + spec.ShortName)
                .Select(file => CreatedLine(new FrogTemplateFile($".froglet/languages/{spec.ShortName}/{file.Path}", file.Content, file.Description))));
        }
        return lines;
    }

    /// <summary>What <c>frog new</c> prints once the project is written: the banner, its files, what to type next.</summary>
    private void ReportCreation(FrogProjectSpec spec, string directory, List<string> created, string? requested, string? dependencyError)
    {
        Announce(spec.Template, spec.Name, directory, created, requested);
        if (spec.Kind == "language")
            _out.Line($"froglet-lsp serves *{spec.LanguageExtension ?? "." + spec.ShortName} the next time this folder is opened in an editor.");
        if (spec.Ui)
            _out.Line("The window: " + Code("frog build --target web ui -o out") + " for a browser, " +
                      Code("frog build --lib ui/app.fletx --shared") + " for FrogLight.");
        if (spec.Kind != "pack")
            _out.Line(_out.Dim("Change any setting later: ") + Code("frog config") + _out.Dim(" (or frog config --gui)."));
        if (dependencyError is not null)
        {
            Fail("The project was created, its packages were not added", dependencyError,
                $"cd {requested ?? "."} && frog add {string.Join(' ', spec.Dependencies)}");
        }
    }

    /// <summary><c>frog add</c> run inside the new project, the same command a person would type next.</summary>
    private async Task<(int Exit, string? Error)> AddInside(string directory, IReadOnlyList<string> dependencies)
    {
        List<string> arguments = ["add", .. dependencies];
        if (_args.Value("registry") is { } registry)
            arguments.AddRange(["--registry", registry]);
        if (_args.Flag("allow-new"))
            arguments.Add("--allow-new");
        if (_args.Flag("json") || !_out.Interactive)
            arguments.Add("--plain");
        string previous = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = directory;
            Cli inner = new(_args.Flag("json") ? Terminal.Detect(forcePlain: true) : _out, CliArguments.Parse([.. arguments]));
            int exit = await inner.RunAsync();
            return (exit, exit == 0 ? null : "frog add failed (see above).");
        }
        catch (FrogPackageException exception)
        {
            return (FailureExitCode, exception.Message + (exception.Hint is { } hint ? "\n" + hint : ""));
        }
        finally
        {
            Environment.CurrentDirectory = previous;
        }
    }

    private static string CreationJson(FrogProjectSpec spec, string directory, IEnumerable<string> files, string? dependencyError)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", FrogProjectJson.Version);
            writer.WriteString("name", spec.Name);
            writer.WriteString("kind", spec.Kind);
            writer.WriteString("directory", directory);
            writer.WriteString("manifest", Path.Combine(directory, FletProjectManifest.DefaultFileName));
            writer.WriteString("command", CommandLineOf(spec));
            writer.WriteStartArray("files");
            foreach (string file in files)
                writer.WriteStringValue(file);
            writer.WriteEndArray();
            if (dependencyError is not null)
                writer.WriteString("dependencyError", dependencyError);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
