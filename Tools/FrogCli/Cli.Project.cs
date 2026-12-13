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
            ("extension <verb>", "manage project/IDE extensions (list, search, install, enable, disable, remove)"),
            ("migrate [folder]", $"rewrite {FletProjectManifest.DefaultFileName} as a project block, old package names as owner.name"),
        ]);
        Section("Develop",
        [
            ("run [file.flet]", "run a file or the project (--vm, --il, --native)"),
            ("build --lib [file.flet]", "a C library of the exported functions, and its header"),
            ("build --target web [site]", "a site or module as plain HTML, CSS and JavaScript"),
            ("check [file.flet…]", "compile without running and show every problem"),
            ("facts [file.flet…] --json", "what the files declare, include and use, for tools (pond)"),
            ("lower <file> [--map]", "the Froglet a file of a workbench language becomes"),
            ("test [file|folder…]", "run the *_test.flet files"),
            ("examples check [path…]", "run the runnable examples as a page does, check their output"),
            ("explain <code>", "what a diagnostic means, with an example and its fix"),
            ("bind <header…> --lang c --lib <name>", "a package skeleton for a C or C++ library"),
            ("debug", "the debug adapter an editor starts (Debug Adapter Protocol)"),
            ("trace [app] [--list]", "the engine's newest black box report (resume.md)"),
            ("diagnose [file.flet]", "run instrumented under Tracy: a capture and a black box report"),
        ]);
        Section("Dependencies",
        [
            ("add <package>[@range]", "add a dependency and install it"),
            ("remove <package>", "remove a dependency"),
            ("install [--frozen]", "install what frog.lock pins, or create it"),
            ("update [package[@version]…]", "move to the newest allowed versions"),
            ("list", "show the dependency tree"),
            ("x <command> [args…]", "run a command of a tool or dependency, as frog.lock pins it"),
        ]);
        Section("Command-line tools",
        [
            ("tool install <package>", "add a package's commands to your shell, sandboxed"),
            ("tool update [package…]", "move tools to their newest versions (--frozen: nothing new)"),
            ("tool uninstall <package>", "remove a tool and its commands (--shim <name>: one bare name)"),
            ("tool list", "the tools installed, their commands and what they may use"),
            ("tool relink [--prune]", "write every tool's command again (--prune: drop unused bare names)"),
            ("tool which <name>", "what typing a command here runs, and why"),
        ]);
        Section("Registry",
        [
            ("search <text>", "search for a package"),
            ("publish [--dry-run] [--no-source]", "publish this project as a library (with its Git commit and tag)"),
            ("registry serve", "host an HTTP registry on this machine"),
            ("registry token add <owner>", "create a publish or read token for that registry"),
            ("login [<url>] / logout", "store or remove your token for a registry"),
            ("yank <package>@<version>", "stop ranges from picking a version (--undo)"),
            ("key generate | register", "your Ed25519 signing key for publishing"),
            ("doc [--json]", "the documentation package of this library"),
        ]);
        Section("AI agents", AiHelpRows);
        Section("Toolchain",
        [
            ("doctor", "what is installed around frog, and what is missing"),
            ("setup [--only <parts>]", "install the language server, VS Code extension, FrogLight"),
            ("update --self", "update frog and what frog setup installed"),
        ]);
        Section("Options",
        [
            ("--registry <url|folder>", "the registry to use"),
            ("--token <token>", "publish token (or FROG_TOKEN)"),
            ("--allow-capability <c>", "let packages gain capability c (net, fs, process, env, ffi)"),
            ("--allow-new", "accept versions published less than a day ago"),
            ("--allow-signer-change", "accept a package whose signing key changed"),
            ("--plain, --no-color", "plain text output, no animation"),
            ("-h, --help", "detailed help: frog help <command>"),
        ]);
        _out.Line();
        _out.Line(_out.Dim("  Default registry: FROG_REGISTRY, else the manifest's 'registry' entry, else the"));
        _out.Line(_out.Dim($"  'registry' of {DisplayPath(FrogUserConfig.DefaultPath)} (frog setup writes it), else the local"));
        _out.Line(_out.Dim($"  folder {DisplayPath(FrogPaths.DefaultRegistry)} (works offline)."));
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
        ["new"] = ("new [<name>] [--kind app|lib|game|site|pack|language] [options…]",
        [
            "Creates a project in a new folder: a manifest, main.flet, a module with its test,",
            "a README and a .gitignore. It runs with frog run and passes frog test as created.",
            "Without a name, in a terminal, it asks its questions one by one (each with a",
            "default: Enter takes it) and prints the command line that makes the same project.",
            "The name is owner.name (frog new ada.weather makes the folder weather); a single",
            "word is a name from before owners, still read, and also the folder's name.",
            "",
            $"app       {FrogTemplates.Summary(FrogTemplateKind.App)} (default)",
            $"lib       {FrogTemplates.Summary(FrogTemplateKind.Lib)} (or --lib)",
            $"game      {FrogTemplates.Summary(FrogTemplateKind.Game)}",
            $"site      {FrogTemplates.Summary(FrogTemplateKind.Web)} (--template web)",
            $"pack      {FrogTemplates.Summary(FrogTemplateKind.Pack)}",
            "language  a language package for editors (.froglet/languages/<name>)",
            "",
            "Every question is also an option, for scripts and CI:",
            "  --targets vm,il,native,web   where it runs (vm by default; web for a site)",
            "  --ui                         a window: ui/app.fletx and its MOSS styles",
            "  --platforms desktop,mobile   the platforms it ships on (this machine's by default)",
            "  --forbid net,process         what neither it nor its dependencies may use",
            "  --license <spdx> | none      MIT by default",
            "  --description \"…\"            one sentence",
            "  --dep owner.name[@range]     a package to add with frog add (repeatable)",
            "  --extension .ext             a language package's file extension",
            "  --wizard                     ask the questions even with a name or no terminal",
            "  --json                       print what was made as JSON",
            "  --from-json                  read the answers as JSON on stdin (the project window's form: its location,",
            "                               trustGenerator and Git dependencies are ignored or refused; see --trusted-form)",
            "  --base-dir <folder>          with --from-json: the folder the project goes under (default: here)",
            "  --trusted-form               with --from-json, a script that owns its input: location, trustGenerator and Git count",
            "  --gui                        ask them in the project window instead (frog config --gui edits later)",
            "  --open <ide>                 open the created project in a detected IDE",
            "  --no-open                    do not open any IDE after creation",
            "",
            "frog new language <id> [--extension .ext] adds a language package to the current",
            "project: .froglet/languages/<id>/, served by froglet-lsp in every editor.",
            "Change any setting later with frog config.",
        ]),
        ["extension"] = ("extension <list | search | install | update | enable | disable | remove> [arg] [--json]",
        [
            "Manages extensions (.frogpkg) that add project templates, examples, project settings,",
            "and IDE detectors.",
            "",
            "  frog extension list [--json]",
            "  frog extension search [query] [--json]",
            "  frog extension install <file.frogpkg | owner.name> [--yes] [--json]",
            "  frog extension update [id] [--yes] [--json]",
            "  frog extension enable <id> | disable <id> [--json]",
            "  frog extension remove <id> [--json]   (keeps ext.<id> settings in projects)",
        ]),
        ["config"] = ("config [list | get <setting> | set <setting> <value…> | unset <setting> | add | remove | apply | schema] [--gui]",
        [
            "Reads and changes the settings of the project in this folder (or --root <folder>),",
            "advanced ones included: native libraries, platforms, grants and forbids, language",
            "packages, mod policy. Comments and layout written by hand in the manifest stay.",
            "In a terminal, without a verb: a menu of every setting with its value.",
            "frog project is the same command.",
            "",
            "  frog config list [--advanced] [--json]",
            "  frog config set license Apache-2.0",
            "  frog config set targets vm,native",
            "  frog config add forbid net        frog config remove forbid net",
            "  frog config add dependencies frogengine.gpu@^1.2.0   (runs frog add: its checks apply)",
            "  frog config add languages toy     (runs frog new language's template)",
            "  frog config unset platforms",
            "  frog config apply < changes.json  (the window's changes, applied together)",
            "  frog config schema --json         every setting, its choices and its help",
            "  frog config --gui                 the project window, in FrogLight",
        ]),
        ["init"] = ("init [folder] [--template app|lib|game|web]",
        [
            "Makes a project of a folder: the current one, or the one named.",
            "A folder that already holds .flet files only gains a manifest and a .gitignore;",
            "an empty one gets the whole template, as frog new would write it.",
        ]),
        ["migrate"] = ("migrate [folder] [--recursive] [--check] [--owner <owner>] [--offline] [--no-install]",
        [
            $"Rewrites {FletProjectManifest.DefaultFileName} from the line format (name ecs, version 0.1.0…) to the",
            "project block (project ecs { version = \"0.1.0\" … }), keeping every comment.",
            "The new text is read back and must say exactly what the old one said, or",
            $"nothing is written. The line format is read until {FletManifestMigration.EndOfSupport:yyyy-MM-dd}.",
            "",
            "Also moves the project from the package names used before owners (paged_map) to",
            "owner.name (frogengine.paged_map): the manifest's dependencies, and the first part of",
            "every import and include in its .flet files and in the froglet code blocks of its",
            "Markdown. What moved comes from frog.lock's aliases and from the registry; --offline",
            "asks only frog.lock. --owner <owner> also renames the project's own package when its",
            "name has no owner yet (paged_list → frogengine.paged_list); its files keep their layout.",
            "Then installs, so that frog.lock records the new names; --no-install skips that.",
            "",
            "--recursive migrates every project below the folder; --check writes nothing",
            "and exits with 1 when a manifest is still in the line format or a name is old.",
        ]),
        ["lower"] = ("lower <file> [--map]",
        [
            "Prints the typed Froglet a file of a workbench language becomes (a language declared",
            "as data in a .fgram file: Docs/DESIGN-LANG-WORKBENCH.md), as frog compiles it when a",
            ".flet file includes it. --map prints the source map instead: which generated text",
            "comes from which source text. Languages are found in the project's",
            ".froglet/languages, its packages' languages, FROGLET_LANGUAGES and beside frog.",
        ]),
        ["python"] = ("python stubs <module> [-o <file.fleti>] [--force]",
        [
            "Writes python/<module>.fleti, the types `import python \"<module>\"` gives a file headed",
            "`interop python` (Docs/froglet/python.md): from the module's .pyi stub when it has one,",
            "else from the signatures Python reads, with PyObject where it finds no type. Read by the",
            "interpreter FROGLET_PYTHON names, else py -3 on Windows and python3 elsewhere.",
        ]),
        ["java"] = ("java stubs <class> [-o <file.fleti>] [--force]",
        [
            "Writes java/<class>.fleti, the methods `import java \"<class>\"` gives a file headed",
            "`target jvm` and `interop java` (Docs/froglet/java.md): the class's static methods whose",
            "types cross (Int, Float, Bool, String), read by the JDK's javap (JAVA_HOME or the PATH),",
            "one extern member a line. Without the file, a build asks javap itself, once per class.",
        ]),
        ["tier"] = ("tier <file.fletbc> [-o <folder>] [--cc <compiler>] [--json] | tier --serve [--cc <compiler>]",
        [
            "FletVm's native tier for one module (Docs/froglet/tiered-loading.md): every function",
            "that may leave the virtual machine (pure, Int, Float and Bool in and out, recursion",
            "allowed) is compiled by the C backend into one shared library in -o, with its",
            "manifest tier.txt written last. FletVm starts this command in the background when a",
            "module gets hot. Without -o, lists which functions would move and why the others",
            "stay, and builds nothing. --serve stays running and builds one module for each line",
            "<file.fletbc><TAB><folder> of its standard input (cancel<TAB><folder> drops a queued",
            "one), so FletVm's builds skip .NET's start; it ends with its input.",
        ]),
        ["examples"] = ("examples check [path…] [--tiers vm,il,native] [--json] [--output report.json]",
        [
            "Runs every runnable example under the paths (the current folder by default) as a",
            "page runs it: the same runner, its instruction budget, a virtual clock, no network,",
            "no files, no processes. An example is a folder (main.flet, other .flet files,",
            "example.json, expected.txt, stdin.txt), an entry of a coderun-examples/1 manifest,",
            "or a ```froglet run fence of a Markdown page followed by its ```output block.",
            "",
            "Each example must print its expected output and exit as it says (expectExit,",
            "expectCodes). One that declares a capability (net, fs, process, env, ffi, ui) is",
            "compiled with frog's own host and not run. Packages come from the frog.lock of the",
            "project around the path, and frog's cache. --tiers checks only those tiers (the IL",
            "tier refuses some dynamic code, which is reported as skipped; the native tier is",
            "not checked here yet). --json prints a coderun-check/1 report, --output writes it.",
            "Exits with 1 when an example fails.",
            "",
            "A command example runs a frog command on its files instead: \"command\": \"check",
            "main.flet\" in example.json (check, test, explain or lower), frog=check,main.flet",
            "on a fence. frog runs in a scratch folder with the example's files and input; its",
            "output, errors included, must be the expected one (the folder reads '.', any",
            "duration matches any). frog test runs the code with frog's own host, not a page's.",
        ]),
        ["check"] = ("check [file.flet…]",
        [
            "Compiles without running anything and prints every error and warning with the",
            "line it points at. Without a file: the project's entry points — the file frog run",
            "starts, the library module <name>.flet and every test file — and all they import.",
            "Exits with 1 when something does not compile.",
        ]),
        ["bind"] = ("bind <header…> --lang c|c++ --lib <name> --out <folder> [--package owner.name] [--prefix p_] [--rules bind.rules] [-I dir] [-D X=1] [--check]",
        [
            "Writes a Froglet package for a C or C++ library without touching the library:",
            "project.pad, <lib>_raw.flet (one extern block, regenerated), <lib>.flet (the facade,",
            "written once: yours), bind.rules (the settings, your overrides and every decision frog",
            "bind made, commented), abi_check.c (static assertions on every type, constant and",
            "signature) and, when needed, shim/shim.c or shim.cpp (exported wrappers: header-only",
            "libraries, static inline functions, macros, C++ classes behind froglet::guard).",
            "Run it again with only --out <folder>: the settings are read back from bind.rules.",
            "--package  the package's name in project.pad (owner.name); else the --lib name.",
            "",
            "--check  regenerates in memory and fails (exit 1) when a committed file is out of date,",
            "         or when abi_check or the shim no longer compiles against the headers. For CI.",
            "--clang  the clang to read headers with (else FROGLET_CLANG, else clang on PATH);",
            "         only the author needs clang: the package's users do not.",
            "A header is a path, or <name.h> for one clang finds on its include path (a system",
            "library's), so the package names no folder of your machine.",
            "Rust crates are not read: write the extern \"C\" wrapper crate by hand (native <lib> cargo).",
        ]),
        ["facts"] = ("facts [file.flet…] [--json] [--no-packages] [--syntax-only]",
        [
            "What the project's files declare, include and use, as the compiler resolves it:",
            "functions, methods, types and externs (with their library and C prototype), the",
            "modules each file includes and the file each one is, and every call, function",
            "value, host function and method call made by each declaration. For tools that",
            "show how a project is linked, such as pond. Without a file: every .flet file of",
            "the project (hidden folders and build outputs left out), and the declarations of",
            "the installed packages (--no-packages leaves them out). Each file is compiled as",
            "frog check compiles it; a file that does not compile keeps its declarations and",
            "includes; --syntax-only reads them without compiling (no uses, no C prototypes),",
            "faster, for files whose dependencies did not change. Nothing is installed,",
            "written or run.",
            $"--json prints the facts ({FrogFacts.Schema}); without it, a summary.",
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
        ["add"] = ("add <package>[@range]… | git+https://host/user/repo@<tag> | github:user/repo@<tag> [--allow-new] [--syntax | --no-syntax]",
        [
            "Adds the package to the manifest's dependencies, then installs.",
            "Without a range, takes the latest published version with a '^': json → json ^1.4.0.",
            "Examples: frog add json   frog add json@~1.2   frog add text@\">=0.3 <0.5\"",
            "",
            "From Git, without a registry: frog add git+https://host/user/repo@v1.2.0, or",
            "frog add github:user/repo@v1.2.0. A tag or a full commit, never a branch or a range;",
            "frog.lock records the commit and the SHA-256 of the packed tree.",
            "",
            "A package with native code says what it brings: its license and upstream, the files it",
            "downloads or builds for this platform, and — for a Rust crate, built with cargo only for",
            "a package you add by name — that cargo runs the crate's build.rs.",
            "",
            "Prints the capabilities the new packages declare (net, fs, process, env, ffi) and",
            "grants them: frog.lock records what each package's code may reach, and the",
            "compiler refuses package code that reaches more.",
            "Versions published less than 24 hours ago are passed over (from an HTTP registry)",
            "unless you name the version (json@1.4.0) or pass --allow-new.",
            "",
            "The manifest's 'forbid' lines (forbid net, forbid module std.process, forbid package",
            "left_pad) refuse a package before anything is downloaded, direct or transitive,",
            "and say how it comes in. No option lifts a 'forbid': only editing that line does.",
            "",
            "A library that brings syntax says so. A 'recommended' one asks \"Enable the syntax …?\" and",
            "writes yes into the manifest (syntax = [lib]); --syntax or --no-syntax answers for you, and",
            "without a terminal the answer is yes, printed. A 'required' one is on in each file that",
            "imports it; an 'optional' one stays off until syntax = [lib] or 'import lib.* with syntax'.",
            "syntax.deny = [lib] in the manifest refuses any of them.",
        ]),
        ["remove"] = ("remove <package>…", ["Removes the dependency from the manifest and uninstalls what is no longer needed."]),
        ["tool"] = ("tool install <package>[@range] [--as <command>=<name>]… [--allow-capability <c>]… [--allow-native-tool <package>] | update [package…] [--frozen] | uninstall <package> | list [--json] | relink",
        [
            "Installs a package's commands for your whole account, like npm i -g: each tool gets its",
            "own environment in ~/.frog/tools/<package> (its own frog.lock), and each command a small",
            "launcher in ~/.frog/bin. Nothing of the package runs while it installs.",
            "",
            "Before anything is in place frog shows the commands it adds and what they may reach",
            "when you run them: capabilities (net, fs, env) narrowed by the package's sandbox lines to",
            "endpoints, folders (the folder you run it in, the project, its own data folder, a",
            "temporary folder) and variables. On a terminal it asks; elsewhere --allow-capability <c>",
            "must name each capability.",
            "",
            "No tool may start programs (process): the install is refused. A native tool (ffi) runs",
            "with your rights: frog lists its native files and asks once more, at install or at its",
            "first run, and again whenever its files change; off a terminal only",
            "--allow-native-tool <package> accepts it. The yes is yours alone, never the project's.",
            "",
            "A command named like a program on your PATH, a shell builtin, or another tool's",
            "command is refused, with the list: --as fmt=afmt installs it under another name.",
            "",
            "update asks again when a version wants more; --frozen fails instead. Cooldown,",
            "signatures and checksums apply as for libraries.",
        ]),
        ["x"] = ("x [owner.name:]<command> [arguments…]  |  x --list",
        [
            "Runs a command of a tool the project declares (tools { alice.fmt = \"^1.4\" }) or of a",
            "package it depends on, at the version frog.lock pins; every word after the command is",
            "the command's. A tool frog.lock does not pin yet needs frog install: frog x never picks",
            "a version itself. Two packages with the same command: frog x alice.fmt:fmt.",
        ]),
        ["install"] = ("install [--frozen] [--allow-capability <c>]… [--allow-new] [--from-source | --prebuilt]",
        [
            "Installs exactly the versions in frog.lock; creates or completes the lock when the",
            "manifest changed, keeping the versions already pinned while they still fit.",
            "--frozen (for CI) fails instead of changing frog.lock.",
            "",
            "A package that would hold a capability frog.lock does not grant it — because the",
            "lock is missing, or the manifest gained a dependency — is refused: on a terminal",
            "frog asks, elsewhere pass --allow-capability <c> (repeatable, or net,fs).",
            "Installing runs no package code: there are no install scripts. The only programs it",
            "starts are git for Git sources, the C/C++ compiler for packages that carry C or C++",
            "sources, and cargo for a Rust crate of a package you added by name (cargo runs its",
            "build.rs).",
            "",
            "Native libraries, for this platform only: a prebuilt file is downloaded over https and",
            "checked against its SHA-256 (--frozen downloads only what frog.lock lists); sources are",
            "built with --cc <path> (else FROGLET_CC, CC, clang, gcc, cc) and --cxx <path> (else",
            "FROGLET_CXX, CXX, clang++, g++), Rust crates with --cargo <path> (else cargo on PATH).",
            "--from-source builds even when a prebuilt file exists, and is remembered; --prebuilt",
            "goes back. A crate that downloads crates needs --allow-network-build (or a yes).",
        ]),
        ["update"] = ("update [package[@version]…] [--allow-capability <c>]… [--allow-new]",
        [
            "Re-resolves the versions — all of them, or only those of the named packages —",
            "to the newest the manifest's ranges allow.",
            "",
            "Versions published less than 24 hours ago (from an HTTP registry) are held back",
            "and listed; json@1.4.0 takes that exact version now, --allow-new takes them all.",
            "A new version that declares a capability it was not granted before is refused",
            "unless you answer yes on a terminal or pass --allow-capability <c>. frog also says",
            "when a package changes hands or adds extern (native) functions.",
            "A new version that declares a capability the manifest forbids is never taken: the",
            "update keeps the newest version without it, and says so.",
            "",
            "frog update --self (or frog update outside a project) updates frog itself, then",
            "the language server and FrogLight that frog setup installed and the VS Code",
            "extension, from the newest frog release, asking first (--yes does not ask).",
        ]),
        ["setup"] = ("setup [--only registry,lsp,vscode,froglight,pond] [--no-pond] [--yes] [--from <release>] [--force] [--registry <url|folder>] [--allow-new]",
        [
            "Installs what goes around frog, asking before each part:",
            $"registry   the package registry {FrogToolchain.RegistryUrl}, written to {DisplayPath(FrogUserConfig.DefaultPath)}",
            $"lsp        the language server froglet-lsp, in {DisplayPath(FrogToolchain.Bin)} (no .NET needed)",
            "vscode     the VS Code extension (code --install-extension)",
            $"froglight  FrogLight, LilyFrame pages in a window, in {DisplayPath(FrogToolchain.Bin)}",
            $"pond       the tool {"frogengine.pond"} from the registry, with tadpole's page and the Tadpole engine: the",
            "           graph in VS Code, JetBrains and the browser. Asks nothing (--no-pond skips it); an older",
            $"           pond is kept in {DisplayPath(Path.Combine(FrogToolchain.Bin, "backup"))}; then pond view is started and its page asked.",
            "Then it checks the C compiler that --native needs; it never installs one.",
            "",
            "Parts already there are left alone (--force installs them again). The files come",
            $"from the Windows setup's copy in {DisplayPath(FrogToolchain.Share)}, else --from <folder|https URL>,",
            $"else {FrogToolchain.DownloadBaseVariable}, else the newest frog release of the forge; each is",
            $"checked against the release's SHA-256. {FrogToolchain.DownloadTokenVariable} is sent to the forge only.",
        ]),
        ["doctor"] = ("doctor",
        [
            "Lists each part around frog — frog on the PATH, the registry, the language",
            "server, the VS Code extension, FrogLight, a C compiler — with the command that",
            "fixes what is missing. Exits with 1 when a needed part is missing; the optional",
            "ones (FrogLight, the C compiler, an unreachable registry) only warn.",
        ]),
        ["trace"] = ("trace [app] [--list]",
        [
            "Prints the resume.md of the newest black box report: the engine keeps the last",
            "30 s of every thread and writes a report folder on a slow frame, a crash,",
            "Ctrl+Alt+F12 or trace.report() (the manifest's 'blackbox on|off [hitch <ms>]').",
            "With an app's name, that app's newest report. Only folders holding",
            ".frog-trace-report count.",
            "",
            "--list   the five newest reports, name and time.",
            "",
            "Folder: FROG_TRACE_DIR, else %LOCALAPPDATA%\\FrogEngine\\traces (Windows),",
            "~/Library/Logs/FrogEngine/traces (macOS), $XDG_STATE_HOME/FrogEngine/traces",
            "or ~/.local/state/FrogEngine/traces (Linux).",
        ]),
        ["diagnose"] = ("diagnose [file.flet] [--output <folder>] [--stack-depth <n>] [--seconds <n>] [--entry <function>]",
        [
            "A deep diagnosis of one run. Builds the program natively with every Froglet",
            "function instrumented for the Tracy profiler, runs it while Tracy's own capture",
            "tool records it, and writes one report folder:",
            "  capture.tracy   the whole run, for Tracy's viewer (release " + FrogTracy.Version + "): zones with",
            "                  Froglet names, files and lines, plots, messages, memory events",
            "  trace.json      the same run in the black box's format, for Scalpel and Perfetto",
            "  resume.md       where the time and the memory went, to read first",
            "  logs.txt        what the program wrote",
            "frog trace then prints that resume.md. In the program, std.trace adds named zones",
            "(trace.measure), messages (trace.mark), plots (trace.plot) and frames (trace.frame).",
            "",
            "--output <folder>    the report folder (default: a new folder where frog trace reads).",
            "--stack-depth <n>    frames of call stack per allocation and free, 0 to " +
                FrogTracy.MaxStackDepth.ToString(System.Globalization.CultureInfo.InvariantCulture) + " (default " +
                FrogTracy.DefaultStackDepth.ToString(System.Globalization.CultureInfo.InvariantCulture) + "; 0: none).",
            "--seconds <n>        stop after n seconds (a program that never ends by itself).",
            "",
            "The first use fetches Tracy " + FrogTracy.Tag + " from its official repository (BSD 3-clause) and",
            "builds its capture tool and frog's export tool: git, cmake and a C++ compiler, a few",
            "minutes, kept in frog's cache. " + FrogTracy.DirectoryVariable + " names a checkout to use instead.",
            "",
            "To watch a program live instead: frog run --native --tracy [--tracy-wait], then",
            "connect Tracy's viewer to 127.0.0.1. An instrumented program is a profiling build:",
            "whatever connects to its port can read its memory. Never ship one.",
        ]),
        ["list"] = ("list", ["Shows the dependency tree pinned by frog.lock, with the capabilities granted",
            "to each package in brackets: json 1.2.0 [net]."]),
        ["search"] = ("search <text> [--all]", ["Searches the registry's package names, keywords and descriptions.",
            "In a project with 'forbid' lines, packages it could not add are hidden and listed",
            "with the reason; --all shows them too."]),
        ["publish"] = ("publish [--dry-run] [--token <token>] [--no-sign] [--key file]",
        [
            "Checks that <name>.flet compiles as its users will compile it — held to the",
            "manifest's 'capabilities' entry — packs the project and sends it to the registry.",
            "A published version never changes: raise 'version' to publish again.",
            "--dry-run shows the archive without sending anything.",
            "",
            "Registries require a 'license' entry. A package that ships native binaries or",
            "C/C++/Rust sources is repackaged code: it needs upstream { url = …, version = … }",
            "and the upstream's LICENSE file at its root.",
        ]),
        ["run"] = ("run [file.flet] [--vm | --il | --native [--dev] [--tracy]] [--entry <function>] [--port <n>] [--max-instructions <n>]",
        [
            "Compiles and runs a Froglet file, inside a project or not.",
            "Without a file: the manifest's 'startup' entry, else the project's main.flet.",
            "In a project, dependencies are installed first when needed.",
            "",
            "--vm       the virtual machine (default): runs every Froglet program.",
            "--il       the IL tier: compiled to IL, then optimized by the .NET JIT.",
            "--native   the C backend: built with clang, gcc or cc (--cc, $FROGLET_CC or $CC),",
            "           then cached. It runs the top-level code, then main (or --entry) if",
            "           declared, and prints that function's result. Built with -O2; --dev",
            "           builds faster with -O1, for slower code. The C is cut into parts",
            "           compiled in parallel ($FROGLET_NATIVE_JOBS, one per core by default),",
            "           whose objects are cached: after an edit only the changed parts compile.",
            "--tracy    the native build instrumented for the Tracy profiler (frog help diagnose):",
            "           every Froglet function is a zone; a viewer connects to 127.0.0.1.",
            "           --tracy-wait keeps the program alive at its end until a viewer has",
            "           read everything (a short program is over before one connects).",
            "When a tier refuses a program, frog explains why and offers the VM.",
            "",
            "--entry <function>        calls this function after initialization and prints",
            "                          its result (like 'startup … function').",
            "--max-instructions <n>    caps the VM at n instructions; no cap by default.",
            "--invoke <event> [--arg <value>]…",
            "                          dispatches an event after initialization, with",
            "                          arguments parsed as null, true/false, numbers or text.",
            "-- <word>…                the program's own arguments: canon.process.args() on",
            "                          every tier, the native binary's argv.",
            "",
            "A program that starts an http server (include http;) keeps serving until",
            "Ctrl+C or SIGTERM. --port <n> imposes the port of every server it starts",
            "(0 picks a free one), whatever the program asks for.",
        ]),
        ["build"] = ("build --lib [file.flet] [--static | --shared] [-o <folder>] [--name <name>] [--cc <compiler>] [--dev] | build --mod [--strip] | build --package [-o <folder>] | build --target web [site | file.flet] [-o <folder>] [--page-reset scoped|global] [--moss-classes stable]",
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
            "--dev                    -O1 instead of -O2: builds faster, runs a little slower.",
            "",
            "Int is int64_t, Float double, Bool bool, a String a UTF-8 pointer and length, a",
            "record of scalars a struct, anything else an opaque handle; every function returns",
            "a status. A signature that cannot cross is refused with FLETC1515 at build time.",
            "Docs/froglet/c-abi.md is the full contract, with C, Python and Rust examples.",
            "",
            "build --package [-o <folder>]",
            "    The library package as it ships without its sources, in build/package: its",
            "    manifest, readme and licenses, a header for each public module (its exported",
            "    declarations, bodies left out) and <name>.fletbc, its stripped bytecode. Run",
            "    frog publish in that folder; programs that install it link its bytecode in.",
            "",
            "build --mod [--strip] [--no-sign] [--key file] [-o <folder>]",
            "    The project as a game mod, build/<name>-<version>.fletmod: its code compiled",
            "    against the game's API description ('mod api game-api.json' in froglet.fletproj),",
            "    verified as the game will verify it and written as bytecode, with the files of",
            "    its assets folder, signed with your key (frog key generate) unless --no-sign.",
            "    --strip leaves out the sources and debug information. 'mod game <name> <range>'",
            "    names the game and the versions of its API the mod works with.",
            "",
            "build --target web [site | file.flet] [-o <folder>]",
            "    A site whose pages name their logic with <script type=\"application/froglet\"",
            "    src=\"logic.flet\"> (as LilyFrame runs it natively) built into plain files any",
            "    browser runs: each logic an ES module beside its page, the tag rewritten to load",
            "    it through froglet-page.js (default folder: <site>-web beside the site). With a",
            "    .flet file: that module as <name>.js, its export funs its exports (default",
            "    folder: build/web). name.web.flet replaces name.flet in a web build, and",
            "    name.native.flet in --lib; std.platform tells the code which target it is.",
            "    Docs/froglet/web.md is the contract.",
            "    --page-reset scoped: the MOSS sheets' page base resets only inside an element",
            "    marked data-lf-root, for a site that embeds a component (a sheet can say",
            "    `page scoped` itself); global resets the whole page whatever the sheet says.",
            "    --moss-classes stable: MOSS classes named by where a declaration is written,",
            "    not by its value (FROGLET_MOSS_CLASSES=stable): an edited value changes the",
            "    style sheet alone, and FrogLight's --watch restyles the page without reloading",
            "    its logic. For development; atomic (the default) shares identical declarations.",
            "",
            "  build --target jvm [file.flet] [--engine jvm|embedded] [--java-release 8|17] [-o app.jar]",
            "      The program as a jar 'java -jar app.jar' runs (FletJvm class files and the runtime's",
            "      core); 'frog run --target jvm file.flet [-- args]' builds it and runs it. Docs/froglet/java.md.",
            "      --engine embedded: FletVm itself in the jar (Java 22+), the program run as frog run runs it;",
            "      --embed-native <dir> ships fletvm_embed libraries built elsewhere (<os>-<arch> subfolders).",
            "",
            "  build --java [file.flet] --java-package <pkg> [--class <Name>]",
            "               [--engine embedded|jvm] [--java-release 8|17] [-o <dir>]",
            "      The module's exports as typed Java classes (<dir>/src) and, for the embedded engine,",
            "      its bytecode beside them (<dir>/resources), which a running program reloads when it",
            "      changes. Docs/froglet/java.md; the runtime jar is Tools/FrogJava.",
            "",
            "  build --python [file.flet] [--python-package <name>] [--wheel-version <x.y.z>]",
            "               [-o <dir>]",
            "      The module's exports as a typed Python package (<dir>/<package>: __init__.py,",
            "      .pyi stubs, its bytecode, reloaded when it changes) and its wheel (<dir>/dist).",
            "      Docs/froglet/python.md; the runtime wheel is Tools/FrogPython.",
            "",
            "  build --bytecode [file.flet] [-o <file.fletbc>] [--strip]",
            "      The module as Froglet bytecode (.fletbc), its sources kept unless --strip, for",
            "      a machine that runs bytecode: FletVm, and FrogLight in development, which runs",
            "      a page's logic from it and reloads it at each build (Tools/FletVm/PageLogic.flet).",
            "      Default: <site>/.lily/froglet/<name>.fletbc in a project with a site (its page",
            "      and public files written too, as frog build writes them), else build/<name>.fletbc.",
        ]),
        ["doc"] = ("doc [folder] [--json] [--output path]",
        [
            "The documentation package of a library, as frog publish puts it in the archive",
            "under docs/ and the registry shows it: docs/frogdoc.json (the pages in order), the",
            "pages (README.md as index.md, docs/**/*.md; link a symbol with [`json.quote`]),",
            "api.json (the symbols, read by the parser: nothing compiled or run), docs/examples/.",
            "Written to .frog/doc (or --output) after the registry's own checks.",
            $"--json prints api.json alone (frog-docs' model, {FrogDocModel.Schema}).",
            "frog doc std.dom prints a package that ships with Froglet, offline.",
        ]),
        ["api"] = ("api diff <old> [<new>] [--json]",
        [
            "What changed in a package's public API between two versions: the exported",
            "declarations of the modules its dependents may import (its api block), internal",
            "ones left out. Each side is a package folder, an api.json (frog doc --json) or a",
            "package archive; the old side may be a version of this package, fetched from its",
            "registry (frog api diff 1.3.0). A removed or changed symbol, or a method added to",
            "an interface, breaks: it needs a major version (a minor one below 1.0.0). Exits",
            "with 1 when the new version number says less than the changes need.",
        ]),
        ["bundled"] = ("bundled list [--json] | bundled export --output DIR",
        [
            "The packages that ship with Froglet (std.*, froglet.*): nothing to install, nothing to",
            "pin but the toolchain. frog add std.x explains one, frog doc std.x prints it.",
            "export writes bundled.json (frog-bundled/1) and every package's files into an empty folder.",
        ]),
        ["key"] = ("key generate | show | register [--label text] [--key file]",
        [
            "Your Ed25519 signing key, in ~/.frog/keys/default.ed25519 (or FROG_SIGNING_KEY, --key).",
            "generate  creates it (never overwrites one) and prints the public key",
            "show      prints the public key and its id",
            "register  registers the public key with the registry (--registry, --token with scope keys)",
            "",
            "frog publish signs with it when it exists (--no-sign not to). Once a key is",
            "registered, frogpkg refuses your unsigned publishes, and frog.lock pins the key:",
            "a later version signed by another key needs --allow-signer-change.",
        ]),
        ["yank"] = ("yank <package>@<version> [--undo] [--token <token>]",
        [
            "Ranges no longer pick the version; projects whose frog.lock holds it still install it.",
            "--undo restores it. Needs a token with the 'yank' scope, from an owner.",
        ]),
        ["login"] = ("login [<registry url>] [--registry <url|name>]",
        [
            "Stores your token for one HTTP registry in ~/.frog/credentials.json (readable by",
            "you only), under the registry's exact address. The token is read from standard",
            "input: typed without echo, or piped (echo $TOKEN | frog login https://…).",
            "frog sends it to that address only. Without an address: this project's registry.",
            "",
            "Which token goes where: --token and FROG_TOKEN go only to the registry you name",
            "(--registry <url> or FROG_REGISTRY); any other registry, such as one a project.pad",
            "names, gets only the token frog login stored for its address.",
        ]),
        ["logout"] = ("logout [<registry url>] [--registry <url|name>]",
        [
            "Removes the stored token of that registry. Revoke it on the registry too if it leaked.",
        ]),
        ["registry"] = ("registry serve [--root <folder>] [--port 4873] [--host localhost] [--token <token>] [--private] [--read-token <token>]",
        [
            "Hosts an HTTP registry. Packages are stored in --root",
            $"(default {DisplayPath(FrogPaths.DefaultRegistry)}), in the same layout as a folder registry.",
            "With --token (or FROG_REGISTRY_TOKEN), publishing requires that token.",
            "Reading is open unless --private, --read-token (or FROG_REGISTRY_READ_TOKEN) is",
            "given or tokens.json holds a read token: then every request needs a token.",
            "",
            "registry token add <owner> [--scope publish|read|read,publish] [--packages a,acme.*] [--root <folder>]",
            "    creates a token for <owner>, prints it once and stores only its SHA-256 in",
            "    <root>/tokens.json. The scope is publish by default; publish also reads what it",
            "    may publish. --packages limits the token to those names (owner.* for an owner).",
            "    An owner owns the names it publishes first; others cannot publish them, nor a",
            "    name one letter away from them.",
            "registry token list | remove <owner>",
            "",
            "Each client may try to publish 10 times a minute; further attempts get HTTP 429.",
        ]),
    };

    // ───────────────────────────── registry move ─────────────────────────────

    /// <summary>
    /// <c>frog registry move &lt;old&gt; &lt;new&gt;</c>: in a folder registry (<c>--root</c>), marks an old name as moved
    /// to <c>owner.name</c>. Its versions stay installable; clients resolve it to the new name and <c>frog migrate</c>
    /// rewrites projects. frogpkg has its own: <c>frogpkg admin alias</c>.
    /// </summary>
    private async Task<int> RegistryMove()
    {
        if (_args.Positionals.Count != 3)
            throw new CliUsageException("expected 'frog registry move <old> <owner.name> [--root <folder>]'.");
        string root = Path.GetFullPath(_args.Value("root") ?? FrogPaths.DefaultRegistry);
        if (!Directory.Exists(root))
            throw new FrogPackageException($"There is no registry at {DisplayPath(root)}.");
        string from = _args.Positionals[1];
        string to = _args.Positionals[2];
        await new FrogFolderRegistry(root).MoveAsync(from, to);
        Succeed($"Moved {from} to {to}", [_out.Dim($"in {DisplayPath(root)}: '{from}' resolves to '{to}' and installs " +
            "with a deprecation note; frog migrate rewrites projects.")]);
        return 0;
    }

    // ───────────────────────────── registry serve ─────────────────────────────

    private async Task<int> RegistryCommand()
    {
        string? sub = _args.Positionals.FirstOrDefault();
        if (sub is "token")
            return RegistryToken();
        if (sub is "move")
            return await RegistryMove();
        if (sub is not "serve")
            throw new CliUsageException("expected 'frog registry serve', 'frog registry token add|list|remove' or 'frog registry move <old> <new>'.");

        string root = Path.GetFullPath(_args.Value("root") ?? FrogPaths.DefaultRegistry);
        string host = _args.Value("host") ?? "localhost";
        int port = 4873;
        if (_args.Value("port") is { } portText && (!int.TryParse(portText, out port) || port is < 0 or > 65535))
            throw new CliUsageException("--port needs a number between 0 and 65535.");
        string? token = _args.Value("token") ?? Environment.GetEnvironmentVariable("FROG_REGISTRY_TOKEN");
        string? readToken = _args.Value("read-token") ?? Environment.GetEnvironmentVariable("FROG_REGISTRY_READ_TOKEN");

        Directory.CreateDirectory(root);
        FrogFolderRegistry storage = new(root);
        await using FrogRegistryServer server = new(storage, token,
            new FrogRegistryServerOptions { Private = _args.Flag("private") }, readToken);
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
        int owners = FrogRegistryTokens.Load(root).Owners.Count;
        string publishing = !server.RequiresToken
            ? _out.Yellow("open to anyone (no --token, no tokens.json)")
            : "token required" + (owners > 0 ? $" · {FrogFormat.Count(owners, "owner", "owners")} in tokens.json" : "");
        _out.Line($"  {_out.Bold("Publishing")}  {publishing}");
        _out.Line($"  {_out.Bold("Reading")}     {(server.ReadsArePrivate ? "token required (read or publish scope)" : _out.Yellow("open to anyone who reaches it"))}");
        _out.Line($"  {_out.Bold("To use it")}   {Code($"frog add <package> --registry {server.Address.AbsoluteUri.TrimEnd('/')}")}");
        if (server.ReadsArePrivate)
            _out.Line($"  {_out.Bold("Each reader")} {Code($"frog login {server.Address.AbsoluteUri.TrimEnd('/')}")}");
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

    /// <summary>
    /// <c>frog registry token add &lt;owner&gt;</c> creates a publish token, prints it once and stores only its
    /// SHA-256; <c>list</c> shows the owners; <c>remove &lt;owner&gt;</c> revokes their tokens. The registry being
    /// served picks the change up at once.
    /// </summary>
    private int RegistryToken()
    {
        string root = Path.GetFullPath(_args.Value("root") ?? FrogPaths.DefaultRegistry);
        string? action = _args.Positionals.ElementAtOrDefault(1);
        string? owner = _args.Positionals.ElementAtOrDefault(2);
        FrogRegistryTokens tokens = FrogRegistryTokens.Load(root);
        switch (action)
        {
            case "add" when owner is not null:
                FrogTokenScopes scopes;
                IReadOnlyList<string>? packages = null;
                try
                {
                    scopes = FrogRegistryTokens.ParseScopes((_args.Value("scope") ?? "publish")
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    if (_args.Value("packages") is { } list)
                        packages = FrogRegistryTokens.CheckPackages(list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                }
                catch (FormatException exception)
                {
                    throw new CliUsageException(exception.Message + ".");
                }
                string token = tokens.Add(owner, scopes, packages);
                bool publishes = scopes.HasFlag(FrogTokenScopes.Publish);
                Succeed($"Created a {(publishes ? "publish" : "read")} token for '{owner}'" +
                        (packages is null ? "" : " (" + string.Join(", ", packages) + ")"),
                [
                    _out.Bold(token),
                    _out.Dim("Shown once: the registry keeps only its SHA-256, in " + DisplayPath(tokens.FilePath!) + "."),
                    publishes
                        ? _out.Dim("Publish with: ") + Code("frog publish --registry <url> --token <token>") + _out.Dim(" (or FROG_TOKEN).")
                        : _out.Dim("Store it on each machine that reads: ") + Code("frog login <url>") + _out.Dim(" (reads now need a token)."),
                ]);
                return 0;
            case "remove" when owner is not null:
                int removed = tokens.Remove(owner);
                if (removed == 0)
                    throw new FrogPackageException($"'{owner}' has no token in {DisplayPath(tokens.FilePath!)}.", "See: frog registry token list");
                Succeed($"Revoked {FrogFormat.Count(removed, "token", "tokens")} of '{owner}'", []);
                return 0;
            case "list":
                if (tokens.Count == 0)
                {
                    _out.Line($"No tokens in {DisplayPath(tokens.FilePath!)}: create one with frog registry token add <owner>.");
                    return 0;
                }
                foreach (FrogRegistryTokens.Entry entry in tokens.Entries.OrderBy(entry => entry.Owner, StringComparer.Ordinal))
                {
                    string scope = entry.Scopes switch
                    {
                        FrogTokenScopes.Read => "read",
                        FrogTokenScopes.Publish => "publish",
                        _ => "read, publish"
                    };
                    _out.Line($"  {entry.Owner,-24} {scope,-14} {(entry.Packages is null ? "every package" : string.Join(", ", entry.Packages))}");
                }
                return 0;
            default:
                throw new CliUsageException("expected 'frog registry token add <owner>', 'list' or 'remove <owner>'.");
        }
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
