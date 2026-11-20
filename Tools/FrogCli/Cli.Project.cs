using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── help ─────────────────────────────

    private int Help(string? topic)
    {
        if (topic is not null && CommandHelp.TryGetValue(topic, out (string Usage, string[] Text) entry))
        {
            _out.Line(_out.Bold("frog " + entry.Usage));
            _out.Line();
            foreach (string line in entry.Text)
                _out.Line("  " + line);
            _out.Line();
            return 0;
        }

        if (_out.Interactive)
        {
            _out.Line();
            foreach (string line in Frogs.Banner(_out, "le gestionnaire de paquets de Froglet",
                         "bibliothèques, versions, registre"))
                _out.Line(line);
            _out.Line();
        }
        else
        {
            _out.Line($"frog {FrogVersion.Text} — le gestionnaire de paquets de Froglet");
            _out.Line();
        }

        _out.Line(_out.Bold("Utilisation") + " : frog <commande> [options]");
        Section("Projet",
        [
            ("init [nom] [--lib]", "crée un projet (une bibliothèque avec --lib)"),
            ("add <paquet>[@version]", "ajoute une dépendance et l'installe"),
            ("remove <paquet>", "retire une dépendance"),
            ("install [--frozen]", "installe ce que fixe frog.lock, ou le crée"),
            ("update [paquet…]", "passe aux versions permises les plus récentes"),
            ("list", "montre l'arbre des dépendances"),
            ("run [fichier.flet]", "compile et exécute le projet"),
        ]);
        Section("Registre",
        [
            ("search <texte>", "cherche un paquet"),
            ("publish [--dry-run]", "publie ce projet comme bibliothèque"),
            ("registry serve", "héberge un registre HTTP sur cette machine"),
        ]);
        Section("Options",
        [
            ("--registry <url|dossier>", "registre à utiliser"),
            ("--token <jeton>", "jeton de publication (ou FROG_TOKEN)"),
            ("--plain, --no-color", "sortie texte simple, sans animation"),
            ("-h, --help", "aide détaillée : frog help <commande>"),
        ]);
        _out.Line();
        _out.Line(_out.Dim("  Registre par défaut : FROG_REGISTRY, sinon la ligne « registry » du manifeste,"));
        _out.Line(_out.Dim($"  sinon le dossier local {DisplayPath(FrogPaths.DefaultRegistry)} (hors ligne)."));
        _out.Line();
        return 0;

        void Section(string title, (string Usage, string Text)[] rows)
        {
            _out.Line();
            _out.Line(_out.Bold(_out.Green(title)));
            foreach ((string usage, string text) in rows)
                _out.Line("  " + Terminal.PadVisible(Code(usage), 26) + "  " + text);
        }
    }

    private static string DisplayPath(string path)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path.StartsWith(home, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }

    private static readonly Dictionary<string, (string Usage, string[] Text)> CommandHelp = new(StringComparer.Ordinal)
    {
        ["init"] = ("init [nom] [--lib]",
        [
            "Crée froglet.fletproj, un point d'entrée et un .gitignore.",
            "Sans nom, dans le dossier courant ; avec un nom, dans un nouveau dossier.",
            "--lib prépare une bibliothèque : <nom>.flet expose ses fonctions avec « export ».",
        ]),
        ["add"] = ("add <paquet>[@version]…",
        [
            "Ajoute une ligne « dependency » au manifeste puis installe.",
            "Sans version, prend la dernière publiée avec un « ^ » : json → json ^1.4.0.",
            "Exemples : frog add json   frog add json@~1.2   frog add texte@\">=0.3 <0.5\"",
        ]),
        ["remove"] = ("remove <paquet>…", ["Retire la dépendance du manifeste et désinstalle ce qui n'est plus utile."]),
        ["install"] = ("install [--frozen]",
        [
            "Installe exactement les versions de frog.lock ; crée ou complète le verrou si le",
            "manifeste a changé, en gardant les versions déjà fixées quand elles conviennent.",
            "--frozen (pour la CI) échoue au lieu de modifier frog.lock.",
        ]),
        ["update"] = ("update [paquet…]",
        [
            "Recalcule les versions : toutes, ou seulement celles des paquets nommés,",
            "vers les plus récentes que permettent les contraintes du manifeste.",
        ]),
        ["list"] = ("list", ["Affiche l'arbre des dépendances fixées par frog.lock."]),
        ["search"] = ("search <texte>", ["Cherche dans les noms, mots-clés et descriptions du registre."]),
        ["publish"] = ("publish [--dry-run] [--token <jeton>]",
        [
            "Vérifie que <nom>.flet compile, empaquette le projet et l'envoie au registre.",
            "Une version publiée ne change plus : augmentez « version » pour republier.",
            "--dry-run montre l'archive sans rien envoyer.",
        ]),
        ["run"] = ("run [fichier.flet] [-- arguments]",
        [
            "Installe les dépendances si besoin, compile puis exécute sur la VM Froglet.",
            "Sans fichier : la ligne « startup » du manifeste, sinon main.flet.",
        ]),
        ["registry"] = ("registry serve [--root <dossier>] [--port 4873] [--host localhost] [--token <jeton>]",
        [
            "Héberge un registre HTTP. Les paquets sont stockés dans --root",
            $"(par défaut {DisplayPath(FrogPaths.DefaultRegistry)}), au même format qu'un registre dossier.",
            "Avec --token (ou FROG_REGISTRY_TOKEN), la publication exige ce jeton.",
        ]),
    };

    // ───────────────────────────── init ─────────────────────────────

    private int Init()
    {
        string directory = Environment.CurrentDirectory;
        string? requested = _args.Positionals.FirstOrDefault();
        if (requested is not null)
            directory = Path.GetFullPath(requested);
        string name = PackageNameFrom(Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar)));
        bool library = _args.Flag("lib");

        string manifestPath = Path.Combine(directory, FletProjectManifest.DefaultFileName);
        if (File.Exists(manifestPath))
        {
            throw new FrogPackageException($"Il y a déjà un projet Froglet dans « {DisplayPath(directory)} ».",
                "Ajoutez-y des dépendances avec frog add <paquet>.");
        }

        Directory.CreateDirectory(directory);
        List<string> created = [];
        WriteNew(FletProjectManifest.DefaultFileName, ManifestTemplate(name, library), "le manifeste : nom, version, dépendances");
        if (library)
        {
            WriteNew(name + ".flet", LibraryTemplate(name), $"le module public : import {name}.{{saluer}}");
            WriteNew("main.flet", LibraryDemoTemplate(name), "un essai local de la bibliothèque");
        }
        else
        {
            WriteNew("main.flet", ApplicationTemplate(name), "le point d'entrée");
        }
        EnsureGitIgnore(directory, created);

        if (_out.Interactive)
        {
            _out.Line();
            foreach (string line in Frogs.Banner(_out, library ? $"Bibliothèque « {name} » créée" : $"Projet « {name} » créé",
                         DisplayPath(directory)))
                _out.Line(line);
            _out.Line();
        }
        else
        {
            _out.Line(library ? $"Bibliothèque « {name} » créée dans {directory}" : $"Projet « {name} » créé dans {directory}");
        }
        foreach (string line in created)
            _out.Line("  " + line);
        _out.Line();
        _out.Line(_out.Bold("Ensuite"));
        if (requested is not null)
            _out.Line("  " + Terminal.PadVisible(Code("cd " + requested), 22) + "  entrer dans le projet");
        _out.Line("  " + Terminal.PadVisible(Code("frog run"), 22) + "  lancer " + (library ? "l'essai" : "le projet"));
        _out.Line("  " + Terminal.PadVisible(Code("frog add <paquet>"), 22) + "  ajouter une dépendance");
        if (library)
            _out.Line("  " + Terminal.PadVisible(Code("frog publish"), 22) + "  publier la bibliothèque");
        _out.Line();
        return 0;

        void WriteNew(string file, string content, string description)
        {
            string path = Path.Combine(directory, file);
            if (File.Exists(path))
            {
                created.Add(Terminal.PadVisible(_out.Dim(file), 18) + "  " + _out.Dim("déjà présent, conservé"));
                return;
            }
            File.WriteAllText(path, content, new UTF8Encoding(false));
            created.Add(Terminal.PadVisible(_out.Green(file), 18) + "  " + description);
        }
    }

    private void EnsureGitIgnore(string directory, List<string> created)
    {
        string path = Path.Combine(directory, ".gitignore");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, "# Installed packages: frog install recreates them from frog.lock.\n.frog/\n",
                new UTF8Encoding(false));
            created.Add(Terminal.PadVisible(_out.Green(".gitignore"), 18) + "  ignore .frog/ (paquets installés)");
            return;
        }
        string text = File.ReadAllText(path);
        if (text.Split('\n').Any(line => line.Trim() is ".frog" or ".frog/" or "/.frog/"))
            return;
        File.AppendAllText(path, (text.EndsWith('\n') || text.Length == 0 ? "" : "\n") + ".frog/\n");
        created.Add(Terminal.PadVisible(_out.Green(".gitignore"), 18) + "  complété avec .frog/");
    }

    /// <summary>A folder name turned into a valid package name: « Mon Jeu-2 » → mon_jeu_2.</summary>
    internal static string PackageNameFrom(string folder)
    {
        StringBuilder builder = new();
        foreach (char character in FrogFolderRegistryFold(folder))
            builder.Append(char.IsAsciiLetterOrDigit(character) ? char.ToLowerInvariant(character) : '_');
        string name = builder.ToString().Trim('_');
        while (name.Contains("__", StringComparison.Ordinal))
            name = name.Replace("__", "_", StringComparison.Ordinal);
        if (name.Length == 0 || !char.IsAsciiLetter(name[0]))
            name = "projet_" + name;
        if (name.Length > FletPackageMetadataMaxName)
            name = name[..FletPackageMetadataMaxName].TrimEnd('_');
        return FletPackageMetadata.IsValidName(name) ? name : name + "_projet";
    }

    private const int FletPackageMetadataMaxName = 64;

    private static string FrogFolderRegistryFold(string text)
    {
        string decomposed = text.Normalize(NormalizationForm.FormD);
        StringBuilder builder = new(decomposed.Length);
        foreach (char character in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(character) !=
                System.Globalization.UnicodeCategory.NonSpacingMark)
                builder.Append(character);
        }
        return builder.ToString();
    }

    private static string ManifestTemplate(string name, bool library) =>
        $"""
        # froglet.fletproj — le manifeste de « {name} ».
        name        {name}
        version     0.1.0
        froglet     {FletLanguageVersion.Current.ToString(2)}
        description {(library ? "Une bibliothèque Froglet" : "Un projet Froglet")}
        license     MIT

        # Les modules natifs disponibles dans chaque fichier.
        include std
        {(library ? "" : "startup main.flet root\n")}
        # Les dépendances, ajoutées par « frog add <paquet> » :

        """;

    private static string ApplicationTemplate(string name) =>
        $$"""
        // Le point d'entrée de {{name}}. Lancez-le avec : frog run
        print("Bonjour depuis {{name}} !");

        """;

    private static string LibraryTemplate(string name) =>
        $$"""
        // Le module public de {{name}} : ce qui est « export » est utilisable par
        //   import {{name}}.{saluer};
        // Les sous-modules vont dans le dossier {{name}}/ : {{name}}/outils.flet → import {{name}}.outils.{…}

        export fun saluer(nom: String): String {
            return "Bonjour, " + nom + " !";
        }

        """;

    private static string LibraryDemoTemplate(string name) =>
        $$"""
        // Un essai local de la bibliothèque (frog run).
        import {{name}}.{saluer};

        print(saluer("grenouille"));

        """;

    // ───────────────────────────── run ─────────────────────────────

    private async Task<int> RunProject()
    {
        FrogProject project = FrogProject.Load(Environment.CurrentDirectory);
        string? file = _args.Positionals.FirstOrDefault();
        string entry = file is not null
            ? Path.GetFullPath(file)
            : project.Manifest.Startup is { } startup
                ? Path.Combine(project.Directory, startup.FilePath)
                : Path.Combine(project.Directory, "main.flet");
        if (!File.Exists(entry))
        {
            throw new FrogPackageException($"Rien à exécuter : « {DisplayPath(entry)} » n'existe pas.",
                "Indiquez un fichier (frog run jeu.flet) ou une ligne « startup » dans froglet.fletproj.");
        }

        if (NeedsInstall(project))
        {
            using RegistryScope scope = new(OpenRegistry(project));
            FrogInstallReport report;
            using (RiverLoader loader = new(_out, "Résolution des dépendances"))
            {
                report = await FrogInstaller.InstallAsync(new FrogInstallRequest
                {
                    Project = project,
                    Registry = scope.Registry,
                    Cache = new FrogCache(FrogPaths.Cache),
                    Progress = new InstallProgress(loader)
                });
                loader.Complete(success: true);
            }
            _out.Error(_out.Dim($"  {FrogFormat.Count(report.Lock.Packages.Count, "dépendance installée", "dépendances installées")}" +
                $" en {FrogFormat.Duration(report.Elapsed)}"));
        }

        long budget = FletExecutionOptions.DefaultInstructionBudget;
        if (_args.Value("max-instructions") is { } text && (!long.TryParse(text, out budget) || budget <= 0))
            throw new CliUsageException("--max-instructions attend un entier positif.");

        FletHost host = CreateHost(Console.Out);
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
        if (!compilation.IsSuccess)
        {
            Fail("La compilation a échoué",
                string.Join("\n", compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())), null);
            return FailureExitCode;
        }

        using FletVirtualMachine machine = new(compilation.Module!, host);
        FletExecutionOptions options = new() { InstructionBudget = budget };
        FletExecutionResult result = machine.Execute(options);
        if (result.IsSuccess && project.Manifest.Startup is { } start && file is null)
        {
            result = start.Kind switch
            {
                FletProjectStartupKind.Function => machine.InvokeFunction(start.Target!, ReadOnlySpan<FletValue>.Empty, options),
                FletProjectStartupKind.Event => machine.InvokeEvent(start.Target!, ReadOnlySpan<FletValue>.Empty, options),
                _ => result
            };
        }
        Console.Out.Flush();
        if (!result.IsSuccess)
        {
            Fail("Erreur à l'exécution", result.Error?.ToString(), null);
            return 2;
        }
        return 0;
    }

    private static bool NeedsInstall(FrogProject project)
    {
        if (project.Manifest.Dependencies.Count == 0 && !File.Exists(project.LockPath))
            return false;
        FletDependencyLock? packageLock = project.ReadLock();
        if (packageLock is null || !packageLock.MatchesManifest(project.Manifest.Dependencies))
            return true;
        return packageLock.Packages.Any(package => !File.Exists(Path.Combine(
            FletPackageLayout.PackageDirectory(project.Directory, package.Name), FletProjectManifest.DefaultFileName)));
    }

    // ───────────────────────────── registry serve ─────────────────────────────

    private async Task<int> RegistryCommand()
    {
        string? sub = _args.Positionals.FirstOrDefault();
        if (sub is not "serve")
            throw new CliUsageException("seule « frog registry serve » existe pour l'instant.");

        string root = Path.GetFullPath(_args.Value("root") ?? FrogPaths.DefaultRegistry);
        string host = _args.Value("host") ?? "localhost";
        int port = 4873;
        if (_args.Value("port") is { } portText && (!int.TryParse(portText, out port) || port is < 0 or > 65535))
            throw new CliUsageException("--port attend un numéro entre 0 et 65535.");
        string? token = _args.Value("token") ?? Environment.GetEnvironmentVariable("FROG_REGISTRY_TOKEN");

        Directory.CreateDirectory(root);
        FrogFolderRegistry storage = new(root);
        await using FrogRegistryServer server = new(storage, token);
        server.RequestLogged = (method, path, status) =>
        {
            string time = DateTime.Now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            string code = status < 400 ? _out.Green(status.ToString()) : _out.Red(status.ToString());
            _out.Line($"  {_out.Dim(time)}  {code}  {method,-4} {path}");
        };
        try
        {
            server.Start(host, port);
        }
        catch (System.Net.HttpListenerException exception)
        {
            throw new FrogPackageException($"Impossible d'écouter sur {host}:{port} : {exception.Message}",
                "Le port est peut-être pris : essayez --port 4874.");
        }

        IReadOnlyList<FrogSearchHit> packages = await storage.SearchAsync("");
        if (_out.Interactive)
        {
            _out.Line();
            foreach (string line in Frogs.Banner(_out, "Registre Froglet en service", server.Address!.AbsoluteUri))
                _out.Line(line);
            _out.Line();
        }
        else
        {
            _out.Line($"Registre Froglet en service sur {server.Address!.AbsoluteUri}");
        }
        _out.Line($"  {_out.Bold("Stockage")}      {DisplayPath(root)} · {FrogFormat.Count(packages.Count, "paquet", "paquets")}");
        _out.Line($"  {_out.Bold("Publication")}   {(token is null ? _out.Yellow("ouverte à tous (pas de --token)") : "protégée par jeton")}");
        _out.Line($"  {_out.Bold("Pour l'utiliser")} {Code($"frog add <paquet> --registry {server.Address.AbsoluteUri.TrimEnd('/')}")}");
        _out.Line(_out.Dim("  Ctrl+C pour arrêter."));
        _out.Line();

        TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            stopped.TrySetResult();
        };
        await stopped.Task;
        _out.Line();
        _out.Line(_out.Dim("  Registre arrêté."));
        return 0;
    }

    // ───────────────────────────── showcase (hidden) ─────────────────────────────

    /// <summary>
    /// A hidden visual check of every drawing: the banner, both frogs, and river frames. With
    /// <c>--showcase-frames</c> it prints a frame sequence instead of animating.
    /// </summary>
    private int Showcase()
    {
        foreach (string line in Frogs.Banner(_out, "le gestionnaire de paquets de Froglet", "bibliothèques, versions, registre"))
            _out.Line(line);
        _out.Line();
        Succeed("Installé", [_out.Green("+ ") + "json " + _out.Dim("1.2.0"), _out.Green("+ ") + "texte " + _out.Dim("0.3.1"),
            _out.Dim("2 paquets en 0,4 s")]);
        foreach (string line in Frogs.Beside(Frogs.Sad(_out), ["", _out.Bold(_out.Red("Impossible de résoudre les dépendances"))]))
            _out.Line(line);
        _out.Line();

        if (_args.Flag("showcase-frames"))
        {
            RiverLoader scene = RiverLoader.ForFrames(_out);
            int last = scene.Stops - 1;
            int[] stops = [0, 1, 1, 2, 3, last - 1, last];
            for (int frame = 0; frame < stops.Length; frame++)
            {
                bool hopping = frame == 2;
                foreach (string line in scene.Render(frame * 7, stops[frame], hopping ? 2 : -1, 2, 6, frame == 3 ? 2 : 0,
                             stops[frame] / (double)last, frame < 3 ? "Résolution des dépendances" : "Téléchargement",
                             frame < 3 ? "json" : "texte 0.3.1"))
                    _out.Line(line);
                _out.Line();
            }
            return 0;
        }

        using RiverLoader loader = new(_out, "Résolution des dépendances");
        string[] labels = ["Résolution des dépendances", "Téléchargement", "Installation"];
        for (int step = 0; step <= 60; step++)
        {
            double progress = step / 60.0;
            loader.Report(progress, labels[Math.Min(2, (int)(progress * 3))], $"paquet_{step / 8}");
            Thread.Sleep(70);
        }
        loader.Complete(success: true);
        Succeed("Terminé", ["la grenouille a traversé"]);
        return 0;
    }
}
