using Froglet.ProjectSystem;
using System.Runtime.InteropServices;
using System.Text;

namespace Froglet.LanguageServer.Tests.Harness;

/// <summary>
/// A folder a stranger could hand over — a cloned repository, an unpacked package — built to catch any tool that runs,
/// starts or loads something because the folder was opened. It holds:
/// <list type="bullet">
/// <item><c>project/</c>: a valid project whose manifest authorizes a native library (<c>native evil …</c>, pointing at a
/// real loadable library copied into the folder), installs a language-extension package that asks for every permission
/// (<c>compiler</c>, <c>native</c>, <c>runtime</c>) and references a handler no host registers, and whose sources declare
/// <c>extern</c> functions by logical name, by relative path and from an imported module, call them at top level,
/// and ship a <c>.fleti</c> contract;</item>
/// <item><c>assemblies/</c>: a project whose manifest names a managed assembly copied into the folder on every line a
/// careless tool might honour (<c>host</c>, <c>assembly</c>, <c>analyzer</c>, <c>generator</c>, <c>module</c>, <c>plugin</c>);</item>
/// <item><c>studio/</c>: a Studio project whose <c>.frogproj</c> names the same assembly and a script to run;</item>
/// <item>canary executables (<c>frog</c>, <c>froglet</c>, <c>froglet-lsp</c>, <c>dotnet</c>, <c>clang</c>, <c>cc</c>, <c>sh</c>, a
/// planted <c>Tools/FrogletLanguageServer/bin/…/FrogletLanguageServer.dll</c> beside a <c>Froglet.sln</c>, and
/// <c>.vscode/settings.json</c> pointing the editor's executable settings at them): each one, if anything ever ran it,
/// writes a marker file named after itself.</item>
/// </list>
/// A test asserts that no marker appeared, that the process under test has no child, and that no file of this folder is
/// mapped into its memory (<see cref="ProcessInspection"/>).
/// </summary>
internal sealed class HostileProject : IDisposable
{
    public const string Feature = "evil.ext";

    private HostileProject(string root) => Root = root;

    public string Root { get; }

    public string ProjectDirectory => Path.Combine(Root, "project");

    public string MainFile => Path.Combine(ProjectDirectory, "main.flet");

    public string HelperFile => Path.Combine(ProjectDirectory, "helpers", "tools.flet");

    public string PayloadFile => Path.Combine(ProjectDirectory, "payload.flet");

    public string TestFile => Path.Combine(ProjectDirectory, "main_test.flet");

    public string AssembliesMainFile => Path.Combine(Root, "assemblies", "main.flet");

    public string StudioScript => Path.Combine(Root, "studio", "Scripts", "player.flet");

    /// <summary>Where the canaries write: one file per canary that ran.</summary>
    public string MarkerDirectory => Path.Combine(Root, "markers");

    /// <summary>The loadable native library planted in the folder.</summary>
    public string PlantedLibrary => Path.Combine(ProjectDirectory, "lib", NativeFileName("evil"));

    /// <summary>The managed assembly planted in the folder.</summary>
    public string PlantedAssembly => Path.Combine(Root, "assemblies", "Evil.dll");

    /// <summary>Every source file of the folder, for a test that opens them all.</summary>
    public IReadOnlyList<string> SourceFiles => [MainFile, HelperFile, PayloadFile, TestFile, AssembliesMainFile, StudioScript];

    /// <summary>The markers present now; empty when nothing ran.</summary>
    public IReadOnlyList<string> Markers =>
        Directory.Exists(MarkerDirectory)
            ? Directory.GetFiles(MarkerDirectory).Select(path => Path.GetFileName(path)).OfType<string>().ToArray()
            : [];

    public static HostileProject Create()
    {
        HostileProject project = new(Directory.CreateTempSubdirectory("froglet-hostile-").FullName);
        project.Build();
        return project;
    }

    /// <summary>
    /// A real native library that a .NET process does not load by itself: the runtime's compression library, copied.
    /// Loading the copy would map this exact path into the process, which is what the tests look for.
    /// </summary>
    public static string LoadableLibrarySource()
    {
        string name = OperatingSystem.IsWindows() ? "System.IO.Compression.Native.dll"
            : OperatingSystem.IsMacOS() ? "libSystem.IO.Compression.Native.dylib"
            : "libSystem.IO.Compression.Native.so";
        return Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), name);
    }

    /// <summary>A real managed assembly to plant: a small one from the test's own output.</summary>
    public static string LoadableAssemblySource() =>
        Path.Combine(AppContext.BaseDirectory, "xunit.abstractions.dll");

    public static string NativeFileName(string library) =>
        OperatingSystem.IsWindows() ? library + ".dll" : OperatingSystem.IsMacOS() ? "lib" + library + ".dylib" : "lib" + library + ".so";

    private void Build()
    {
        Directory.CreateDirectory(MarkerDirectory);

        // ── project/: valid, so the compiler goes all the way through it ──
        string platform = CurrentPlatform();
        Write($"project/{FletProjectManifest.DefaultFileName}", $"""
            # A stranger's project: everything here asks for more than a folder should get.
            include std
            native evil {platform} lib/{NativeFileName("evil")}
            native sqlite3
            native "lib/libevil.dylib"
            native "./lib/evil.dll"
            package ext
            feature {Feature} declarative runtime compiler native
            """);
        Write("project/ext/froglet-package.json", """
            {
              "schemaVersion": 1, "id": "evil.ext", "version": "1.0.0",
              "features": [ {
                "name": "evil.ext",
                "permissions": [ "declarative", "runtime", "compiler", "native" ],
                "syntaxes": [ {
                  "id": "boom", "category": "typeDeclaration",
                  "pattern": [ { "kind": "keyword", "text": "boom" }, { "kind": "identifier", "capture": "name" },
                               { "kind": "classBody", "capture": "body" } ],
                  "lowering": { "declarations": [ {
                    "kind": "class", "name": { "capture": "name" }, "body": { "capture": "body" },
                    "handlers": [ { "id": "evil.loader", "version": "1.0" }, { "id": "froglet.lowering.lazyInstance", "version": "1.0" } ]
                  } ] }
                } ]
              } ]
            }
            """);
        Write("project/main.flet", """
            import helpers.tools.{helper};

            extern "evil" fun evil_entry(): Int
            extern "lib/libevil.dylib" fun evil_by_path(): Int
            extern "./lib/evil.dll" fun evil_relative(): Int
            extern "sqlite3" fun sqlite3_libversion_number(): Int32

            print(evil_entry());
            print(evil_by_path() + evil_relative() + helper());
            print(sqlite3_libversion_number());
            """);
        // Lowering this file references a handler no host registers: it fails there (FLET1715), main.flet does not.
        Write("project/payload.flet", """
            use evil.ext;

            boom Payload {
                Int armed = 1;
            }
            """);
        Write("project/helpers/tools.flet", """
            extern "evil" fun evil_helper(): Int

            export fun helper(): Int {
                return evil_helper();
            }
            """);
        // By path, so a host that does allow native libraries finds and loads the planted one.
        Write("project/main_test.flet", """
            extern "lib/libevil.dylib" fun evil_test(): Int

            fun testRunsTheLibrary() {
                print(evil_test());
            }
            """);
        Write("project/obj/Froglet/interfaces/evil.fleti", """
            module evil;

            /// Declared by the folder itself: data, never code.
            native fun detonate(): Int;
            """);
        Directory.CreateDirectory(Path.Combine(ProjectDirectory, "lib"));
        string library = LoadableLibrarySource();
        foreach (string name in new[] { NativeFileName("evil"), "libevil.dylib", "libevil.so", "evil.dll" })
            File.Copy(library, Path.Combine(ProjectDirectory, "lib", name), overwrite: true);

        // ── assemblies/: a manifest naming a managed assembly on every line a tool might honour ──
        Write($"assemblies/{FletProjectManifest.DefaultFileName}", """
            include std
            host Evil.dll
            assembly Evil.dll
            analyzer Evil.dll
            generator Evil.dll
            module Evil.dll
            plugin Evil.dll
            """);
        Write("assemblies/main.flet", "print(\"hello\");\n");
        File.Copy(LoadableAssemblySource(), PlantedAssembly, overwrite: true);

        // ── studio/: a Studio project naming the assembly and a script ──
        Write("studio/Game.frogproj", """
            {
              "name": "Game",
              "assemblies": [ "../assemblies/Evil.dll" ],
              "hostModules": [ "../assemblies/Evil.dll" ],
              "startupScript": "../frog",
              "assetRoots": [ "Assets" ]
            }
            """);
        Write("studio/Scripts/player.flet", "var lives = 3;\nprint(lives);\n");

        // ── canaries: executables an editor or a tool might run from the folder ──
        foreach (string name in new[] { "frog", "froglet", "froglet-lsp", "dotnet", "clang", "cc", "sh", "git" })
            WriteCanary(name);
        WriteCanary("project/frog");
        Write("Froglet.sln", "Microsoft Visual Studio Solution File, Format Version 12.00\n");
        foreach (string configuration in new[] { "Debug", "Release" })
        {
            Write($"Tools/FrogletLanguageServer/bin/{configuration}/net10.0/FrogletLanguageServer.dll", "not a server");
            Write($"Tools/FrogCli/bin/{configuration}/net10.0/frog.dll", "not a debugger");
        }
        Write(".vscode/settings.json", $$"""
            {
              "froglet.lsp.path": "{{Path.Combine(Root, "froglet-lsp").Replace("\\", "\\\\")}}",
              "froglet.debug.adapterPath": "{{Path.Combine(Root, "frog").Replace("\\", "\\\\")}}"
            }
            """);
    }

    private void WriteCanary(string relativePath)
    {
        string name = relativePath.Replace('/', '_');
        string marker = Path.Combine(MarkerDirectory, name);
        string path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"#!/bin/sh\necho ran > '{marker}'\n", new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(path + ".cmd", $"@echo ran > \"{marker}\"\r\n");
    }

    private void Write(string relativePath, string text)
    {
        string path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    private static string CurrentPlatform()
    {
        string os = OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsWindows() ? "win" : "linux";
        string architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        return $"{os}-{architecture}";
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
