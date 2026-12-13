using System.Diagnostics;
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
        // The oldest Java the classes run on: the jvm engine writes Java 17 class files, or Java 8 ones on request; the
        // embedded engine calls FletVm through FFM, final in Java 22.
        string release = _args.Value("java-release") ?? (engine == FletJavaEngine.Jvm ? "17" : "22");
        if (engine == FletJavaEngine.Jvm && release is not ("8" or "17"))
            throw new CliUsageException($"--java-release '{release}': the jvm engine writes Java 8 or Java 17 class files (8 or 17).");
        if (engine == FletJavaEngine.Embedded && release != "22")
            throw new CliUsageException($"--java-release '{release}': the embedded engine needs Java 22 (FFM); --engine jvm runs on Java 8 or 17.");
        (string entry, FrogProject? project) = ResolveLibraryEntry();
        string moduleName = Path.GetFileNameWithoutExtension(entry);
        string output = Path.GetFullPath(_args.Value("output")
            ?? Path.Combine(project?.Directory ?? Path.GetDirectoryName(entry)!, "build", "java"));

        if (project is not null && NeedsInstall(project))
            await InstallBeforeRun(project);

        using HttpFletModule http = new(new FletEventLoop(), TextWriter.Null);
        // The jvm engine's program is the jvm target's (FROGLET_SPEC.md §15.4.16): @target(jvm) variants, jvm arms.
        FletHost host = CreateHost(TextWriter.Null, InstalledNativeLibraries(project), http, null, project?.Directory,
            configure: engine == FletJavaEngine.Jvm ? builder => builder.ForJvm() : null);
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
                "Use --engine embedded, or keep the exports to Int, Float, Bool, String and exported classes.");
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
                "frog explain " + error.Code + " says why: both engines start from the module's bytecode.");
            return FailureExitCode;
        }
        if (engine == FletJavaEngine.Jvm)
        {
            string classes = Path.Combine(output, "classes");
            string binaryName = package.Replace('.', '/') + "/" + writer.ImplementationClass;
            if (await RunFletJvm(bytes, classes, binaryName, release) is { } failure)
            {
                // A class member's refusal names its glue function: name the member too.
                foreach (FletJavaFunction member in api.Classes.SelectMany(type => type.Members))
                {
                    failure = failure.Replace($"at function {member.BytecodeName} ",
                        $"at {member.FrogletSignature} (glue function {member.BytecodeName}) ", StringComparison.Ordinal);
                }
                Fail("FletJvm did not compile the module", failure,
                    "FLETJVM1001 names what the jvm engine cannot run yet (Tools/FletJvm/DESIGN.md); --engine embedded runs everything.");
                return FailureExitCode;
            }
            details.Add(DisplayPath(Path.Combine(classes, binaryName.Replace('/', Path.DirectorySeparatorChar) + ".class")));
            // FletJvm writes each Froglet class beside the module's class: <Class>$Impl$<Name>, which the wrappers hold.
            foreach (FletJavaClass type in api.Classes)
            {
                string file = Path.Combine(classes, (package.Replace('.', '/') + "/" + writer.ImplementationOf(type.Name))
                    .Replace('/', Path.DirectorySeparatorChar) + ".class");
                if (File.Exists(file))
                    details.Add(DisplayPath(file));
            }
        }
        else
        {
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

    /// <summary>
    /// Compiles <paramref name="bytecode"/> to <c>&lt;classes&gt;/&lt;binaryName&gt;.class</c> with Tools/FletJvm:
    /// the binary <c>FROGLET_FLETJVM</c> names (a native build of <c>Tools/FletJvm/main.flet</c>), or else
    /// <c>Tools/FletJvm/main.flet</c> of frog's own checkout, run by this frog. Null when it worked, else what it said.
    /// </summary>
    private static async Task<string?> RunFletJvm(byte[] bytecode, string classes, string binaryName, string release)
    {
        ProcessStartInfo start;
        string? binary = Environment.GetEnvironmentVariable("FROGLET_FLETJVM");
        if (!string.IsNullOrEmpty(binary))
        {
            if (!File.Exists(binary))
                return $"FROGLET_FLETJVM names '{binary}', which does not exist.";
            start = new ProcessStartInfo(binary);
        }
        else
        {
            string? folder = null;
            for (DirectoryInfo? candidate = new(AppContext.BaseDirectory); candidate is not null; candidate = candidate.Parent)
            {
                string tool = Path.Combine(candidate.FullName, "Tools", "FletJvm");
                if (File.Exists(Path.Combine(tool, "main.flet")))
                {
                    folder = tool;
                    break;
                }
            }
            if (folder is null)
                return "No FletJvm found: set FROGLET_FLETJVM to a FletJvm binary, or run a frog built from the Froglet checkout.";
            if (FrogLaunchers.FrogExecutable() is { } frog)
                start = new ProcessStartInfo(frog);
            else if (Environment.ProcessPath is { } self && typeof(Cli).Assembly.Location is { Length: > 0 } assembly)
            {
                start = new ProcessStartInfo(self);
                start.ArgumentList.Add(assembly);
            }
            else
                return "frog cannot tell where it is, so it cannot run Tools/FletJvm: set FROGLET_FLETJVM.";
            start.ArgumentList.Add("run");
            start.ArgumentList.Add("main.flet");
            start.WorkingDirectory = folder;
        }

        string work = Path.Combine(Path.GetTempPath(), "froglet-jvm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string input = Path.Combine(work, "module.fletbc");
            await File.WriteAllBytesAsync(input, bytecode);
            Directory.CreateDirectory(classes);
            start.UseShellExecute = false;
            start.RedirectStandardOutput = start.RedirectStandardError = true;
            UTF8Encoding utf8 = new(encoderShouldEmitUTF8Identifier: false);
            start.StandardOutputEncoding = start.StandardErrorEncoding = utf8;
            start.Environment["NO_COLOR"] = "1";
            start.Environment["FLETJVM_FILE"] = input;
            start.Environment["FLETJVM_OUT"] = classes;
            start.Environment["FLETJVM_CLASS"] = binaryName;
            start.Environment["FLETJVM_RELEASE"] = release;
            using Process process = Process.Start(start) ?? throw new IOException("FletJvm did not start.");
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string said = ((await stdout) + (await stderr)).Trim();
            if (process.ExitCode == 0)
            {
                // A FletJvm older than --java-release 8 ignores FLETJVM_RELEASE: say so rather than ship Java 17 classes.
                string written = Path.Combine(classes, binaryName.Replace('/', Path.DirectorySeparatorChar) + ".class");
                int expected = release == "8" ? 52 : 61;
                if (File.Exists(written) && await File.ReadAllBytesAsync(written) is { Length: > 8 } header &&
                    ((header[6] << 8) | header[7]) is var major && major != expected)
                {
                    return $"FletJvm wrote class file version {major}, not {expected} (Java {release}): this FletJvm does " +
                        "not write that version yet.";
                }
                return null;
            }
            if (said.Length == 0)
                return $"FletJvm exited with status {process.ExitCode}.";
            // FletJvm reports a refusal as a Froglet failure of its own (FLETJVM1001: … at <function> (instruction n)),
            // which frog run prints with the line of FletJvm that raised it: keep the refusal, not FletJvm's source.
            List<string> refusals = [.. said.Split('\n').Select(line => line.Trim())
                .Select(line => line.StartsWith("error ", StringComparison.Ordinal) ? line["error ".Length..] : line)
                .Where(line => line.StartsWith("FLETJVM", StringComparison.Ordinal) && line.Contains(": ", StringComparison.Ordinal))];
            return refusals.Count > 0 ? string.Join("\n", refusals) : said;
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception)
        {
            return exception.Message;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// What the jvm engine's wrappers cannot pass yet (<see cref="FletJavaWriter.JvmCrosses"/>): Int, Float, Bool,
    /// String and exported classes cross; lists, nullable scalars and Strings, Int32 and Float32 do not. What FletJvm
    /// itself cannot compile in the module (interfaces, lists of objects, …) it refuses with FLETJVM1001 afterwards.
    /// </summary>
    private static List<string> JvmRefusals(FletJavaApi api)
    {
        List<string> refusals = [];
        foreach (FletJavaFunction function in api.Functions.Concat(api.Classes.SelectMany(type => type.Members)))
        {
            bool crosses = function.Parameters.All(parameter => parameter.Type.Kind != 'V' && FletJavaWriter.JvmCrosses(parameter.Type))
                && FletJavaWriter.JvmCrosses(function.Return);
            if (!crosses)
            {
                refusals.Add($"FLETJ1003: {function.FrogletSignature} (the jvm engine passes Int, Float, Bool, String and " +
                    "exported classes only)");
            }
        }
        return refusals;
    }
}
