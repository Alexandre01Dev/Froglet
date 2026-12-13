using System.Text;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Java;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    /// <summary>
    /// <c>frog build --java [file.flet] --java-package com.acme.lib [--class Name] [--engine embedded|jvm] [-o dir]</c>:
    /// a module's exports as typed Java classes (Docs/froglet/java.md). Writes <c>&lt;dir&gt;/src/…/*.java</c> and, for
    /// the embedded engine, the module's bytecode with the glue its classes call as
    /// <c>&lt;dir&gt;/resources/…/&lt;Class&gt;.fletbc</c>, the file a running program reloads when it changes.
    /// </summary>
    private async Task<int> BuildJava()
    {
        if (_args.Flag("lib") || _args.Flag("mod") || _args.Flag("bytecode") || TargetPlatform() is not null)
            throw new CliUsageException("--java writes Java classes: no --lib, --mod, --bytecode or --target.");
        string package = _args.Value("java-package")
            ?? throw new CliUsageException("frog build --java needs --java-package <name>: the Java package of the classes, e.g. com.acme.scoring.");
        if (!FletJavaLibrary.IsValidPackage(package))
            throw new CliUsageException($"--java-package '{package}' is not a Java package name: dotted identifiers, none a Java keyword.");
        FletJavaEngine engine = _args.Value("engine") switch
        {
            null or "embedded" => FletJavaEngine.Embedded,
            "jvm" => FletJavaEngine.Jvm,
            { } other => throw new CliUsageException($"--engine '{other}': embedded (FletVm, hot reload) or jvm (JVM bytecode).")
        };
        (string entry, FrogProject? project) = ResolveLibraryEntry();
        string moduleName = Path.GetFileNameWithoutExtension(entry);
        string output = Path.GetFullPath(_args.Value("output")
            ?? Path.Combine(project?.Directory ?? Path.GetDirectoryName(entry)!, "build", "java"));

        if (project is not null && NeedsInstall(project))
            await InstallBeforeRun(project);

        using HttpFletModule http = new(new FletEventLoop(), TextWriter.Null);
        FletHost host = CreateHost(TextWriter.Null, InstalledNativeLibraries(project), http, null, project?.Directory);
        FletJavaApi? api = FletJavaLibrary.Compile(await File.ReadAllTextAsync(entry, Encoding.UTF8), entry, host,
            out FletCompilationResult compiled);
        if (api is null)
        {
            int errors = PrintDiagnostics(compiled.Diagnostics);
            Fail(errors == 0 ? "Compilation failed" : $"Compilation failed: {FrogFormat.Count(errors, "error", "errors")}",
                null, ExplainHint(compiled.Diagnostics) ?? "frog check lists every problem without building anything.");
            return FailureExitCode;
        }
        string className = _args.Value("class") ?? FletJavaLibrary.DefaultClassName(moduleName, api.Classes.Select(type => type.Name));
        if (!FletJavaLibrary.IsValidClassName(className))
            throw new CliUsageException($"--class '{className}' is not a Java class name.");
        if (api.Classes.Any(type => type.Name == className))
            throw new CliUsageException($"--class '{className}' is the name of an exported class: choose another.");
        foreach (FletCFallbackReason warning in api.Warnings)
            Warn(Wrap(warning.ToString(), Math.Clamp(_out.Width - 12, 40, 100)).Replace("\n", "\n    "));
        if (api.Functions.Count == 0 && api.Classes.Count == 0)
        {
            Fail($"'{Path.GetFileName(entry)}' exports nothing Java can call",
                "A Java library needs at least one 'export fun' or an exported class whose types cross (Docs/froglet/java.md).", null);
            return FailureExitCode;
        }

        FletJavaWriter writer = new(api, package, className, moduleName, Path.GetFileName(entry), engine);
        if (engine == FletJavaEngine.Jvm && JvmRefusals(api) is { Count: > 0 } refusals)
        {
            Fail("The jvm engine cannot run this API yet", string.Join("\n", refusals),
                "Use --engine embedded, or keep the exports to functions of Int, Float, Bool and String.");
            return FailureExitCode;
        }
        string sources = Path.Combine(output, "src");
        List<string> details = [];
        foreach ((string path, string text) in writer.Write())
        {
            string file = Path.Combine(sources, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, text, new UTF8Encoding(false));
            details.Add(DisplayPath(file));
        }
        if (engine == FletJavaEngine.Embedded)
        {
            byte[] bytes;
            try
            {
                bytes = FletBytecodeFile.Write(api.Module, host, new FletBytecodeWriteOptions
                {
                    SourceRoot = project?.Directory ?? Path.GetDirectoryName(entry),
                });
            }
            catch (FletBytecodeFormatException error)
            {
                Fail("The module cannot be written as bytecode", error.Message,
                    "frog explain " + error.Code + " says why: the embedded engine runs the module's bytecode.");
                return FailureExitCode;
            }
            string resource = Path.Combine(output, "resources", package.Replace('.', Path.DirectorySeparatorChar), writer.ResourceName);
            Directory.CreateDirectory(Path.GetDirectoryName(resource)!);
            // Written beside, then moved over the old one: a program watching the file never reads half of it.
            string partial = resource + ".partial";
            await File.WriteAllBytesAsync(partial, bytes);
            File.Move(partial, resource, overwrite: true);
            details.Add($"{DisplayPath(resource)}  {FrogFormat.Bytes(bytes.Length)}");
        }
        details.Add(_out.Dim($"{FrogFormat.Count(api.Functions.Count, "function", "functions")}, " +
            $"{FrogFormat.Count(api.Classes.Count, "class", "classes")} in {package}.{className}; engine {(engine == FletJavaEngine.Embedded ? "embedded" : "jvm")}"));
        Succeed("Built the Java classes", details);
        return 0;
    }

    /// <summary>What the jvm engine's wrappers cannot call yet: Tools/FletJvm compiles scalars and Strings only.</summary>
    private static List<string> JvmRefusals(FletJavaApi api)
    {
        List<string> refusals = [];
        foreach (FletJavaClass type in api.Classes)
            refusals.Add($"FLETJ1003: the exported class '{type.Name}' (the jvm engine has no classes yet)");
        foreach (FletJavaFunction function in api.Functions)
        {
            bool crosses = function.Parameters.All(parameter => parameter.Type is { Nullable: false, Kind: 'J' or 'D' or 'Z' or 'S' })
                && function.Return is { Nullable: false, Kind: 'J' or 'D' or 'Z' or 'S' or 'V' };
            if (!crosses)
                refusals.Add($"FLETJ1003: {function.FrogletSignature} (the jvm engine takes Int, Float, Bool and String only)");
        }
        return refusals;
    }
}
