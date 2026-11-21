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
            foreach (string line in Frogs.Banner(_out, "the Froglet command-line tool",
                         "projects, tests, packages"))
                _out.Line(line);
            _out.Line();
        }
        else
        {
            _out.Line($"frog {FrogVersion.Text} — the Froglet command-line tool");
            _out.Line();
        }

        _out.Line(_out.Bold("Usage") + ": frog <command> [options]");
        Section("Start",
        [
            ("new <name>", "create a project in a new folder (--template app|lib|game|web)"),
            ("init [folder]", "make a project of an existing folder"),
        ]);
        Section("Develop",
        [
            ("run [file.flet]", "run a file or the project (--vm, --il, --native)"),
            ("build --lib [file.flet]", "a C library of the exported functions, and its header"),
            ("check [file.flet…]", "compile without running and show every problem"),
            ("test [file|folder…]", "run the *_test.flet files"),
            ("explain <code>", "what a diagnostic means, with an example and its fix"),
            ("debug", "the debug adapter an editor starts (Debug Adapter Protocol)"),
        ]);
        Section("Dependencies",
        [
            ("add <package>[@range]", "add a dependency and install it"),
            ("remove <package>", "remove a dependency"),
            ("install [--frozen]", "install what frog.lock pins, or create it"),
            ("update [package…]", "move to the newest allowed versions"),
            ("list", "show the dependency tree"),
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
        ["new"] = ("new <name> [--template app|lib|game|web]",
        [
            "Creates a project in a new folder: a manifest, main.flet, a module with its test,",
            "a README and a .gitignore. It runs with frog run and passes frog test as created.",
            "",
            $"app    {FrogTemplates.Summary(FrogTemplateKind.App)} (default)",
            $"lib    {FrogTemplates.Summary(FrogTemplateKind.Lib)} (or --lib)",
            $"game   {FrogTemplates.Summary(FrogTemplateKind.Game)}",
            $"web    {FrogTemplates.Summary(FrogTemplateKind.Web)}",
        ]),
        ["init"] = ("init [folder] [--template app|lib|game|web]",
        [
            "Makes a project of a folder: the current one, or the one named.",
            "A folder that already holds .flet files only gains a manifest and a .gitignore;",
            "an empty one gets the whole template, as frog new would write it.",
        ]),
        ["check"] = ("check [file.flet…]",
        [
            "Compiles without running anything and prints every error and warning with the",
            "line it points at. Without a file: the project's entry points — the file frog run",
            "starts, the library module <name>.flet and every test file — and all they import.",
            "Exits with 1 when something does not compile.",
        ]),
        ["test"] = ("test [file_test.flet | folder]… [--max-instructions <n>]",
        [
            "Runs every *_test.flet file of the project (or the files and folders given).",
            "In a test file, each function whose name starts with 'test' and that takes no",
            "parameter is a test: it runs on a fresh VM after the file's top-level code, and",
            "fails when it throws. A test file without such functions is one test.",
            "What a test prints is shown only when it fails. Exits with 1 when a test fails.",
            "",
            $"--max-instructions <n>    the budget of each test ({FrogTestOptions.DefaultInstructionBudget:N0} by default),",
            "                          so that a runaway loop fails instead of hanging.",
        ]),
        ["debug"] = ("debug",
        [
            "Speaks the Debug Adapter Protocol on standard input and output: an editor such as",
            "VS Code starts 'frog debug' and drives a program on the VM through it (breakpoints,",
            "stepping, variables, the call stack). You do not run it by hand; the editor sends",
            "the program to debug in its launch request.",
        ]),
        ["explain"] = ("explain [<code>] [--json]",
        [
            "Explains a diagnostic code such as FLET1202 (or just 1202): what it means, how",
            "to fix it, and for the common codes a program that reports it next to the same",
            "program fixed. Every code the compiler, the runtime and the backends emit has",
            "an explanation; without a code, frog explain lists those with examples.",
            "",
            "--json   the same as JSON (code, family, stage, reason, help, failing, fixed);",
            "         without a code, every known code.",
        ]),
        ["fmt"] = ("fmt",
        [
            "Not available yet: Froglet has no formatter. frog fmt will reuse the language",
            "server's formatter once it has one, so the editor and frog never disagree.",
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
        ["run"] = ("run [file.flet] [--vm | --il | --native] [--entry <function>] [--port <n>] [--max-instructions <n>]",
        [
            "Compiles and runs a Froglet file, inside a project or not.",
            "Without a file: the manifest's 'startup' line, else the project's main.flet.",
            "In a project, dependencies are installed first when needed.",
            "",
            "--vm       the virtual machine (default): runs every Froglet program.",
            "--il       the IL tier: compiled to IL, then optimized by the .NET JIT.",
            "--native   the C backend: built with clang, gcc or cc (--cc, $FROGLET_CC or $CC),",
            "           then cached. It runs the top-level code, then main (or --entry) if",
            "           declared, and prints that function's result.",
            "When a tier refuses a program, frog explains why and offers the VM.",
            "",
            "--entry <function>        calls this function after initialization and prints",
            "                          its result (like 'startup … function').",
            "--max-instructions <n>    caps the VM at n instructions; no cap by default.",
            "--invoke <event> [--arg <value>]…",
            "                          dispatches an event after initialization, with",
            "                          arguments parsed as null, true/false, numbers or text.",
            "",
            "A program that starts an http server (include http;) keeps serving until",
            "Ctrl+C or SIGTERM. --port <n> imposes the port of every server it starts",
            "(0 picks a free one), whatever the program asks for.",
        ]),
        ["build"] = ("build --lib [file.flet] [--static | --shared] [-o <folder>] [--name <name>] [--cc <compiler>]",
        [
            "Compiles a module's exported functions (export fun) through the native C backend",
            "into a C library that Rust, C, C++, Go, Python or Swift can call: lib<name>.a,",
            "lib<name>.dylib (.so on Linux, .dll on Windows) and the header <name>.h, with the",
            "native runtime (CCMEL) compiled in and nothing to link but libc and libm. Only the",
            "exported functions are visible. Without a file: the project's <name>.flet.",
            "",
            "--static, --shared       only that kind of library (both by default).",
            "-o, --output <folder>    where to write them (default: build/ beside the module);",
            "                         the C sources go to <folder>/src, to build elsewhere.",
            "--name <name>            the C prefix of every symbol (default: the project's or",
            "                         the file's name, as a C identifier).",
            "--cc <compiler>          the C compiler (default: $FROGLET_CC, $CC, clang, gcc, cc).",
            "",
            "Int is int64_t, Float double, Bool bool, a String a UTF-8 pointer and length, a",
            "record of scalars a struct, anything else an opaque handle; every function returns",
            "a status. A signature that cannot cross is refused with FLETC1515 at build time.",
            "Docs/froglet/c-abi.md is the full contract, with C, Python and Rust examples.",
        ]),
        ["registry"] = ("registry serve [--root <folder>] [--port 4873] [--host localhost] [--token <token>]",
        [
            "Hosts an HTTP registry. Packages are stored in --root",
            $"(default {DisplayPath(FrogPaths.DefaultRegistry)}), in the same layout as a folder registry.",
            "With --token (or FROG_REGISTRY_TOKEN), publishing requires that token.",
        ]),
    };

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
        foreach (string line in Frogs.Banner(_out, "the Froglet command-line tool", "projects, tests, packages"))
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
