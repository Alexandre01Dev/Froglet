using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Compilation.Java;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary.Http;

namespace Froglet.Cli;

/// <summary>
/// A Froglet program as a Java program (Docs/froglet/java.md, "A program on the JVM"): <c>frog build --target jvm</c>
/// writes a jar that <c>java -jar</c> runs, <c>frog run --target jvm</c> builds it and runs it. The program is the jvm
/// target's (FROGLET_SPEC.md §15.4.16), compiled to class files by Tools/FletJvm; the jar holds them, the Java runtime's
/// core (dev.froglet, compiled once from Tools/FrogJava with the JDK's javac) and a manifest whose Main-Class,
/// dev.froglet.jvm.Launcher, loads the program's class: its static initialiser is the top-level code.
/// With <c>--engine embedded</c> the jar carries the program's bytecode and FletVm itself instead (its embedding library,
/// Tools/FletVm/Embed.flet, for this machine's platform or the ones <c>--embed-native</c> names): the program runs as
/// <c>frog run</c> runs it, everything the language has, on Java 22 or newer (FFM); dev.froglet.embed.ProgramLauncher
/// is the Main-Class.
/// </summary>
internal sealed partial class Cli
{
    /// <summary>Whether <c>--target jvm</c> was given.</summary>
    private bool TargetsJvm => _args.Value("target") == FletPlatforms.Jvm;

    /// <summary><c>frog build --target jvm [file.flet] [-o app.jar]</c>, or with <paramref name="run"/> <c>frog run</c>.</summary>
    private async Task<int> JvmProgram(bool run)
    {
        bool embedded = _args.Value("engine") switch
        {
            null or "jvm" => false,
            "embedded" => true,
            { } other => throw new CliUsageException($"--engine '{other}': jvm (JVM bytecode, the default) or embedded (FletVm in the jar)."),
        };
        string release = _args.Value("java-release") ?? (embedded ? "22" : "17");
        if (!embedded && release is not ("8" or "17"))
            throw new CliUsageException($"--java-release '{release}': the jvm target writes Java 8 or Java 17 class files (8 or 17).");
        if (embedded && release != "22")
            throw new CliUsageException($"--java-release '{release}': the embedded engine needs Java 22 (FFM); --engine jvm runs on Java 8 or 17.");
        if (!embedded && _args.Value("embed-native") is not null)
            throw new CliUsageException("--embed-native goes with --engine embedded: the jvm engine carries no native library.");
        (string entry, FrogProject? project) = ResolveLibraryEntry();
        string moduleName = Path.GetFileNameWithoutExtension(entry);
        string className = FletJavaLibrary.DefaultClassName(moduleName, []);
        string binaryName = "froglet/app/" + className + "$Impl";

        if (project is not null && NeedsInstall(project))
            await InstallBeforeRun(project);
        using HttpFletModule http = new(new FletEventLoop(), TextWriter.Null);
        // The embedded engine runs the program FletVm runs for frog run; the jvm engine's is the jvm target's.
        FletHost host = CreateHost(TextWriter.Null, InstalledNativeLibraries(project), http, null, project?.Directory,
            configure: embedded ? null : builder => builder.ForJvm());
        FletCompilationResult compiled = FletCompilation.Create(await File.ReadAllTextAsync(entry, Encoding.UTF8), entry)
            .Compile(host);
        if (!compiled.IsSuccess)
        {
            int errors = PrintDiagnostics(compiled.Diagnostics);
            Fail(errors == 0 ? "Compilation failed" : $"Compilation failed: {FrogFormat.Count(errors, "error", "errors")}",
                null, ExplainHint(compiled.Diagnostics) ?? "frog check lists every problem without building anything.");
            return FailureExitCode;
        }
        byte[] bytes;
        try
        {
            bytes = FletBytecodeFile.Write(compiled.Module!, host, new FletBytecodeWriteOptions
            {
                SourceRoot = project?.Directory ?? Path.GetDirectoryName(entry),
            });
        }
        catch (FletBytecodeFormatException error)
        {
            Fail("The program cannot be written as bytecode", error.Message,
                "frog explain " + error.Code + " says why: FletJvm starts from the program's bytecode.");
            return FailureExitCode;
        }

        string work = Path.Combine(Path.GetTempPath(), "froglet-jvm-program-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (embedded)
            {
                if (await JavaRuntimeCore(withEmbed: true) is not { } embedRuntime)
                    return FailureExitCode;
                if (await EmbedNativeLibraries() is not { } natives)
                    return FailureExitCode;
                string embeddedJar = run
                    ? Path.Combine(work, moduleName + ".jar")
                    : Path.GetFullPath(_args.Value("output")
                        ?? Path.Combine(project?.Directory ?? Path.GetDirectoryName(entry)!, "build", moduleName + ".jar"));
                WriteEmbeddedProgramJar(embeddedJar, embedRuntime, natives, bytes, "froglet/app/" + moduleName + ".fletbc");
                if (!run)
                {
                    Succeed("Built the Java program (embedded FletVm)", [
                        $"{DisplayPath(embeddedJar)}  {FrogFormat.Bytes(new FileInfo(embeddedJar).Length)}",
                        _out.Dim("native: " + string.Join(", ", natives.Select(native => native.Platform))),
                        $"java -jar {DisplayPath(embeddedJar)}   (Java 22+)"]);
                    return 0;
                }
                return await RunJava(embeddedJar, _args.Passthrough);
            }

            string classes = Path.Combine(work, "classes");
            if (await RunFletJvm(bytes, classes, binaryName, release) is { } failure)
            {
                Fail("FletJvm did not compile the program", failure,
                    "FLETJVM1001 names what the jvm target cannot run yet (Tools/FletJvm/DESIGN.md); frog run runs everything.");
                return FailureExitCode;
            }
            if (await JavaRuntimeCore() is not { } runtime)
                return FailureExitCode;

            string jar = run
                ? Path.Combine(work, moduleName + ".jar")
                : Path.GetFullPath(_args.Value("output")
                    ?? Path.Combine(project?.Directory ?? Path.GetDirectoryName(entry)!, "build", moduleName + ".jar"));
            WriteProgramJar(jar, runtime, classes, binaryName.Replace('/', '.'));
            if (!run)
            {
                Succeed("Built the Java program", [
                    $"{DisplayPath(jar)}  {FrogFormat.Bytes(new FileInfo(jar).Length)}",
                    $"java -jar {DisplayPath(jar)}   (Java {release}+)"]);
                return 0;
            }
            return await RunJava(jar, _args.Passthrough);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// The runtime's Java 8 core (dev.froglet and dev.froglet.jvm) as class files, with <paramref name="withEmbed"/> the
    /// FFM engine too (dev.froglet.embed, Java 22): compiled from Tools/FrogJava of frog's own checkout with the JDK's
    /// javac, once per version of the sources, into frog's temp folder. Null, with the reason printed, when there is no
    /// checkout or no javac.
    /// </summary>
    private async Task<string?> JavaRuntimeCore(bool withEmbed = false)
    {
        string? root = null;
        for (DirectoryInfo? candidate = new(AppContext.BaseDirectory); candidate is not null; candidate = candidate.Parent)
        {
            string sources = Path.Combine(candidate.FullName, "Tools", "FrogJava", "runtime", "src", "main", "java");
            if (Directory.Exists(Path.Combine(sources, "dev", "froglet")))
            {
                root = sources;
                break;
            }
        }
        if (root is null)
        {
            Fail("The Java runtime's sources are not found", "frog looks for Tools/FrogJava beside its own checkout.", null);
            return null;
        }
        string[] all = Directory.EnumerateFiles(Path.Combine(root, "dev", "froglet"), "*.java", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .ToArray();
        static bool IsEmbed(string file) => file.Replace('\\', '/').Contains("/embed/", StringComparison.Ordinal);
        string[] files = all.Where(file => !IsEmbed(file)).ToArray();
        string[] embed = withEmbed ? all.Where(IsEmbed).ToArray() : [];
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string file in files.Concat(embed))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(root, file)));
            hash.AppendData(await File.ReadAllBytesAsync(file));
        }
        string output = Path.Combine(Path.GetTempPath(), (withEmbed ? "froglet-java-embed-runtime-" : "froglet-java-runtime-")
            + Convert.ToHexString(hash.GetHashAndReset())[..16]);
        if (File.Exists(Path.Combine(output, ".complete")))
            return output;

        string partial = output + "-" + Guid.NewGuid().ToString("N");
        // The core targets Java 8, so that the jvm engine's classes run there; the embedded engine calls FletVm through
        // FFM, final in Java 22 (scripts/build-runtime.sh does the same).
        string? failure = await Javac(["--release", "8", "-Xlint:-options", "-nowarn", "-d", partial, .. files]);
        if (failure is null && embed.Length > 0)
            failure = await Javac(["--release", "22", "-nowarn", "-cp", partial, "-d", partial, .. embed]);
        if (failure is not null)
        {
            if (failure.Length > 0)
                Fail("javac did not compile the Java runtime", failure, null);
            return null;
        }
        await File.WriteAllTextAsync(Path.Combine(partial, ".complete"), "");
        try
        {
            Directory.Move(partial, output);
        }
        catch (IOException) when (File.Exists(Path.Combine(output, ".complete")))
        {
            Directory.Delete(partial, recursive: true);
        }
        return output;
    }

    /// <summary>Runs the JDK's javac: null when it compiled, else what it said ("" when it is missing, already said).</summary>
    private async Task<string?> Javac(IReadOnlyList<string> arguments)
    {
        ProcessStartInfo start = new(JdkTool("javac"));
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.UseShellExecute = false;
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        try
        {
            using Process process = Process.Start(start) ?? throw new IOException("javac did not start.");
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return process.ExitCode == 0 ? null : ((await stdout) + (await stderr)).Trim();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Fail("javac is not found", "The jvm target compiles its small Java runtime once with a JDK's javac.",
                "Install a JDK (17 or newer; 22 or newer for --engine embedded) and put its bin folder on the PATH, or set JAVA_HOME.");
            return "";
        }
    }

    /// <summary>A JDK tool: JAVA_HOME's when it is set, else the PATH's.</summary>
    private static string JdkTool(string name)
    {
        string? home = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(home))
        {
            string tool = Path.Combine(home, "bin", OperatingSystem.IsWindows() ? name + ".exe" : name);
            if (File.Exists(tool))
                return tool;
        }
        return name;
    }

    /// <summary>The jar: a manifest naming the launcher and the program, the runtime's core, the program's classes.</summary>
    private static void WriteProgramJar(string jar, string runtime, string classes, string programClass)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(jar)!);
        string partial = jar + ".partial";
        using (FileStream stream = File.Create(partial))
        using (ZipArchive archive = new(stream, ZipArchiveMode.Create))
        {
            ZipArchiveEntry manifest = archive.CreateEntry("META-INF/MANIFEST.MF");
            using (StreamWriter writer = new(manifest.Open(), new UTF8Encoding(false)))
            {
                writer.NewLine = "\r\n";
                writer.WriteLine("Manifest-Version: 1.0");
                writer.WriteLine("Created-By: frog build --target jvm");
                writer.WriteLine("Main-Class: dev.froglet.jvm.Launcher");
                writer.WriteLine("Froglet-Main: " + programClass);
                writer.WriteLine();
            }
            foreach (string folder in new[] { runtime, classes })
            {
                foreach (string file in Directory.EnumerateFiles(folder, "*.class", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                    archive.CreateEntryFromFile(file, Path.GetRelativePath(folder, file).Replace('\\', '/'), CompressionLevel.Optimal);
            }
        }
        File.Move(partial, jar, overwrite: true);
    }

    /// <summary><c>java -jar</c> on the jar, with the program's arguments, this console's streams; its exit status.</summary>
    private static async Task<int> RunJava(string jar, IReadOnlyList<string> arguments)
    {
        ProcessStartInfo start = new(JdkTool("java")) { UseShellExecute = false };
        start.ArgumentList.Add("-jar");
        start.ArgumentList.Add(jar);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        try
        {
            using Process process = Process.Start(start) ?? throw new IOException("java did not start.");
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            await Console.Error.WriteLineAsync("frog: java is not found: install a Java runtime (17 or newer) or set JAVA_HOME.");
            return FailureExitCode;
        }
    }
}
