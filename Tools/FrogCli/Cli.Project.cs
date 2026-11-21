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
                _out.Line(line.Length == 0 ? "" : "  " + line);
            _out.Line();
            return 0;
        }

        if (_out.Interactive)
        {
            _out.Line();
            foreach (string line in Frogs.Banner(_out, "the Froglet package manager",
                         "libraries, versions, registries"))
                _out.Line(line);
            _out.Line();
        }
        else
        {
            _out.Line($"frog {FrogVersion.Text} — the Froglet package manager");
            _out.Line();
        }

        _out.Line(_out.Bold("Usage") + ": frog <command> [options]");
        Section("Project",
        [
            ("init [name] [--lib]", "create a project (a library with --lib)"),
            ("add <package>[@range]", "add a dependency and install it"),
            ("remove <package>", "remove a dependency"),
            ("install [--frozen]", "install what frog.lock pins, or create it"),
            ("update [package…]", "move to the newest allowed versions"),
            ("list", "show the dependency tree"),
            ("run [file.flet]", "run a file or the project (--vm, --il, --native)"),
        ]);
        Section("Registry",
        [
            ("search <text>", "search for a package"),
            ("publish [--dry-run]", "publish this project as a library"),
            ("registry serve", "host an HTTP registry on this machine"),
        ]);
        Section("AI agents", AiHelpRows);
        Section("Options",
        [
            ("--registry <url|folder>", "the registry to use"),
            ("--token <token>", "publish token (or FROG_TOKEN)"),
            ("--plain, --no-color", "plain text output, no animation"),
            ("-h, --help", "detailed help: frog help <command>"),
        ]);
        _out.Line();
        _out.Line(_out.Dim("  Default registry: FROG_REGISTRY, else the manifest's 'registry' line,"));
        _out.Line(_out.Dim($"  else the local folder {DisplayPath(FrogPaths.DefaultRegistry)} (works offline)."));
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

    private static string DisplayPath(string path) => FrogPaths.Display(path);

    private static readonly Dictionary<string, (string Usage, string[] Text)> CommandHelp = new(StringComparer.Ordinal)
    {
        ["init"] = ("init [name] [--lib]",
        [
            "Creates froglet.fletproj, an entry point and a .gitignore.",
            "Without a name, in the current folder; with a name, in a new folder.",
            "--lib sets up a library: <name>.flet exposes its functions with 'export'.",
        ]),
        ["add"] = ("add <package>[@range]…",
        [
            "Adds a 'dependency' line to the manifest, then installs.",
            "Without a range, takes the latest published version with a '^': json → json ^1.4.0.",
            "Examples: frog add json   frog add json@~1.2   frog add text@\">=0.3 <0.5\"",
        ]),
        ["remove"] = ("remove <package>…", ["Removes the dependency from the manifest and uninstalls what is no longer needed."]),
        ["install"] = ("install [--frozen]",
        [
            "Installs exactly the versions in frog.lock; creates or completes the lock when the",
            "manifest changed, keeping the versions already pinned while they still fit.",
            "--frozen (for CI) fails instead of changing frog.lock.",
        ]),
        ["update"] = ("update [package…]",
        [
            "Re-resolves the versions — all of them, or only those of the named packages —",
            "to the newest the manifest's ranges allow.",
        ]),
        ["list"] = ("list", ["Shows the dependency tree pinned by frog.lock."]),
        ["search"] = ("search <text>", ["Searches the registry's package names, keywords and descriptions."]),
        ["publish"] = ("publish [--dry-run] [--token <token>]",
        [
            "Checks that <name>.flet compiles, packs the project and sends it to the registry.",
            "A published version never changes: raise 'version' to publish again.",
            "--dry-run shows the archive without sending anything.",
        ]),
        ["run"] = ("run [file.flet] [--vm | --il | --native] [--entry <function>] [--max-instructions <n>]",
        [
            "Compiles and runs a Froglet file, inside a project or not.",
            "Without a file: the manifest's 'startup' line, else the project's main.flet.",
            "In a project, dependencies are installed first when needed.",
            "",
            "--vm       the virtual machine (default): runs every Froglet program.",
            "--il       the IL tier: compiled to IL, then optimized by the .NET JIT.",
            "--native   the C backend: built with clang, gcc or cc (or $CC), then cached.",
            "           It starts from a function without parameters, main by default, and",
            "           prints its result; it does not handle strings yet.",
            "When a tier refuses a program, frog explains why and offers the VM.",
            "",
            "--entry <function>        calls this function after initialization and prints",
            "                          its result (like 'startup … function').",
            "--max-instructions <n>    caps the VM at n instructions; no cap by default.",
        ]),
        ["registry"] = ("registry serve [--root <folder>] [--port 4873] [--host localhost] [--token <token>]",
        [
            "Hosts an HTTP registry. Packages are stored in --root",
            $"(default {DisplayPath(FrogPaths.DefaultRegistry)}), in the same layout as a folder registry.",
            "With --token (or FROG_REGISTRY_TOKEN), publishing requires that token.",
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
            throw new FrogPackageException($"There is already a Froglet project in '{DisplayPath(directory)}'.",
                "Add dependencies to it with frog add <package>.");
        }

        Directory.CreateDirectory(directory);
        List<string> created = [];
        WriteNew(FletProjectManifest.DefaultFileName, ManifestTemplate(name, library), "the manifest: name, version, dependencies");
        if (library)
        {
            WriteNew(name + ".flet", LibraryTemplate(name), $"the public module: import {name}.{{greet}}");
            WriteNew("main.flet", LibraryDemoTemplate(name), "a local try-out of the library");
        }
        else
        {
            WriteNew("main.flet", ApplicationTemplate(name), "the entry point");
        }
        EnsureGitIgnore(directory, created);

        if (_out.Interactive)
        {
            _out.Line();
            foreach (string line in Frogs.Banner(_out, library ? $"Library '{name}' created" : $"Project '{name}' created",
                         DisplayPath(directory)))
                _out.Line(line);
            _out.Line();
        }
        else
        {
            _out.Line(library ? $"Library '{name}' created in {directory}" : $"Project '{name}' created in {directory}");
        }
        foreach (string line in created)
            _out.Line("  " + line);
        _out.Line();
        _out.Line(_out.Bold("Next"));
        if (requested is not null)
            _out.Line("  " + Terminal.PadVisible(Code("cd " + requested), 22) + "  enter the project");
        _out.Line("  " + Terminal.PadVisible(Code("frog run"), 22) + "  run " + (library ? "the try-out" : "the project"));
        _out.Line("  " + Terminal.PadVisible(Code("frog add <package>"), 22) + "  add a dependency");
        if (library)
            _out.Line("  " + Terminal.PadVisible(Code("frog publish"), 22) + "  publish the library");
        _out.Line();
        return 0;

        void WriteNew(string file, string content, string description)
        {
            string path = Path.Combine(directory, file);
            if (File.Exists(path))
            {
                created.Add(Terminal.PadVisible(_out.Dim(file), 18) + "  " + _out.Dim("already there, kept"));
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
            created.Add(Terminal.PadVisible(_out.Green(".gitignore"), 18) + "  ignores .frog/ (installed packages)");
            return;
        }
        string text = File.ReadAllText(path);
        if (text.Split('\n').Any(line => line.Trim() is ".frog" or ".frog/" or "/.frog/"))
            return;
        File.AppendAllText(path, (text.EndsWith('\n') || text.Length == 0 ? "" : "\n") + ".frog/\n");
        created.Add(Terminal.PadVisible(_out.Green(".gitignore"), 18) + "  now ignores .frog/");
    }

    /// <summary>A folder name turned into a valid package name: "My Game-2" → my_game_2.</summary>
    internal static string PackageNameFrom(string folder)
    {
        StringBuilder builder = new();
        foreach (char character in FrogText.Fold(folder))
            builder.Append(char.IsAsciiLetterOrDigit(character) ? char.ToLowerInvariant(character) : '_');
        string name = builder.ToString().Trim('_');
        while (name.Contains("__", StringComparison.Ordinal))
            name = name.Replace("__", "_", StringComparison.Ordinal);
        if (name.Length == 0 || !char.IsAsciiLetter(name[0]))
            name = "project_" + name;
        if (name.Length > FletPackageMetadataMaxName)
            name = name[..FletPackageMetadataMaxName].TrimEnd('_');
        return FletPackageMetadata.IsValidName(name) ? name : name + "_project";
    }

    private const int FletPackageMetadataMaxName = 64;

    private static string ManifestTemplate(string name, bool library) =>
        $"""
        # froglet.fletproj — the manifest of '{name}'.
        name        {name}
        version     0.1.0
        froglet     {FletLanguageVersion.Current.ToString(2)}
        description {(library ? "A Froglet library" : "A Froglet project")}
        license     MIT

        # Native modules available in every file.
        include std
        {(library ? "" : "startup main.flet root\n")}
        # Dependencies, added by 'frog add <package>':

        """;

    private static string ApplicationTemplate(string name) =>
        $$"""
        // The entry point of {{name}}. Run it with: frog run
        print("Hello from {{name}}!");

        """;

    private static string LibraryTemplate(string name) =>
        $$"""
        // The public module of {{name}}: whatever is exported can be used with
        //   import {{name}}.{greet};
        // Sub-modules go in the {{name}}/ folder: {{name}}/tools.flet → import {{name}}.tools.{…}

        export fun greet(name: String): String {
            return "Hello, " + name + "!";
        }

        """;

    private static string LibraryDemoTemplate(string name) =>
        $$"""
        // A local try-out of the library (frog run).
        import {{name}}.{greet};

        print(greet("frog"));

        """;

    // ───────────────────────────── registry serve ─────────────────────────────

    private async Task<int> RegistryCommand()
    {
        string? sub = _args.Positionals.FirstOrDefault();
        if (sub is not "serve")
            throw new CliUsageException("only 'frog registry serve' exists for now.");

        string root = Path.GetFullPath(_args.Value("root") ?? FrogPaths.DefaultRegistry);
        string host = _args.Value("host") ?? "localhost";
        int port = 4873;
        if (_args.Value("port") is { } portText && (!int.TryParse(portText, out port) || port is < 0 or > 65535))
            throw new CliUsageException("--port needs a number between 0 and 65535.");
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
            throw new FrogPackageException($"Cannot listen on {host}:{port}: {exception.Message}",
                "The port may be taken: try --port 4874.");
        }

        IReadOnlyList<FrogSearchHit> packages = await storage.SearchAsync("");
        if (_out.Interactive)
        {
            _out.Line();
            foreach (string line in Frogs.Banner(_out, "Froglet registry running", server.Address!.AbsoluteUri))
                _out.Line(line);
            _out.Line();
        }
        else
        {
            _out.Line($"Froglet registry running on {server.Address!.AbsoluteUri}");
        }
        _out.Line($"  {_out.Bold("Storage")}     {DisplayPath(root)} · {FrogFormat.Count(packages.Count, "package", "packages")}");
        _out.Line($"  {_out.Bold("Publishing")}  {(token is null ? _out.Yellow("open to anyone (no --token)") : "token required")}");
        _out.Line($"  {_out.Bold("To use it")}   {Code($"frog add <package> --registry {server.Address.AbsoluteUri.TrimEnd('/')}")}");
        _out.Line(_out.Dim("  Ctrl+C to stop."));
        _out.Line();

        TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            stopped.TrySetResult();
        };
        await stopped.Task;
        _out.Line();
        _out.Line(_out.Dim("  Registry stopped."));
        return 0;
    }

    // ───────────────────────────── showcase (hidden) ─────────────────────────────

    /// <summary>
    /// A hidden visual check of every drawing: the banner, both frogs, and river frames. With
    /// <c>--showcase-frames</c> it prints a frame sequence instead of animating.
    /// </summary>
    private int Showcase()
    {
        foreach (string line in Frogs.Banner(_out, "the Froglet package manager", "libraries, versions, registries"))
            _out.Line(line);
        _out.Line();
        Succeed("Installed", [_out.Green("+ ") + "json " + _out.Dim("1.2.0"), _out.Green("+ ") + "text " + _out.Dim("0.3.1"),
            _out.Dim("2 packages in 0.4 s")]);
        foreach (string line in Frogs.Beside(Frogs.Sad(_out), ["", _out.Bold(_out.Red("Cannot resolve the dependencies"))]))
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
                             stops[frame] / (double)last, frame < 3 ? "Resolving dependencies" : "Downloading",
                             frame < 3 ? "json" : "text 0.3.1"))
                    _out.Line(line);
                _out.Line();
            }
            return 0;
        }

        using RiverLoader loader = new(_out, "Resolving dependencies");
        string[] labels = ["Resolving dependencies", "Downloading", "Installing"];
        for (int step = 0; step <= 60; step++)
        {
            double progress = step / 60.0;
            loader.Report(progress, labels[Math.Min(2, (int)(progress * 3))], $"package_{step / 8}");
            Thread.Sleep(70);
        }
        loader.Complete(success: true);
        Succeed("Done", ["the frog made it across"]);
        return 0;
    }
}
