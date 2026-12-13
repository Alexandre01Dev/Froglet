using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Froglet.Cli;

/// <summary>
/// <c>frog build --target jvm --engine embedded</c> (Cli.JvmProgram.cs): a jar that runs the program in FletVm, the
/// same virtual machine <c>frog run</c> uses, through the Java runtime's FFM engine (Tools/FrogJava, dev.froglet.embed).
/// The jar carries FletVm's embedding library (Tools/FletVm/Embed.flet as a shared C library) under
/// <c>dev/froglet/native/&lt;os&gt;-&lt;arch&gt;/</c>, the layout NativeLibrary.java reads: this machine's, built once
/// from frog's checkout with clang and kept in frog's temp folder, or the folders <c>--embed-native</c> (or
/// <c>FROGLET_EMBED_NATIVE</c>) names, one per platform, to ship several.
/// </summary>
internal sealed partial class Cli
{
    /// <summary>One platform's native files: the libraries the embedding library imports first, itself last.</summary>
    private sealed record EmbedNative(string Platform, string Folder, IReadOnlyList<string> Files);

    private static readonly Regex PlatformName = new("^(windows|linux|macos)-[a-z0-9_]+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// The native folders the jar carries. <c>--embed-native &lt;dir&gt;</c>: a folder holding this platform's
    /// <c>fletvm_embed</c> library (what <c>frog build --lib Embed.flet --shared --name fletvm_embed</c> writes), and/or
    /// <c>&lt;os&gt;-&lt;arch&gt;</c> subfolders, one per platform. Without it, this machine's, built once.
    /// </summary>
    private async Task<IReadOnlyList<EmbedNative>?> EmbedNativeLibraries()
    {
        string? given = _args.Value("embed-native");
        if (string.IsNullOrEmpty(given))
            given = Environment.GetEnvironmentVariable("FROGLET_EMBED_NATIVE");
        if (string.IsNullOrEmpty(given))
            return await BuildEmbedNative() is { } built ? [built] : null;

        string folder = Path.GetFullPath(given);
        if (!Directory.Exists(folder))
        {
            Fail("The native folder does not exist", folder, "--embed-native names a folder holding fletvm_embed, or <os>-<arch> subfolders.");
            return null;
        }
        List<EmbedNative> found = [];
        if (NativeFolder(CurrentNativePlatform(), folder) is { } here)
            found.Add(here);
        foreach (string sub in Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(sub);
            if (PlatformName.IsMatch(name) && found.All(native => native.Platform != name) && NativeFolder(name, sub) is { } other)
                found.Add(other);
        }
        if (found.Count == 0)
        {
            Fail("No FletVm embedding library in " + DisplayPath(folder),
                $"Expected {MainLibrary(CurrentNativePlatform())} there, or <os>-<arch> subfolders (windows-x86_64, linux-x86_64, macos-aarch64…) holding one.",
                "Build one on each platform: frog build --lib Tools/FletVm/Embed.flet --shared --name fletvm_embed -o <dir>.");
            return null;
        }
        return found;
    }

    /// <summary><c>windows-x86_64</c>, <c>linux-aarch64</c>…: NativeLibrary.java's names for this machine.</summary>
    private static string CurrentNativePlatform()
    {
        string os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
        string arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x86_64",
            Architecture.Arm64 => "aarch64",
            Architecture other => other.ToString().ToLowerInvariant(),
        };
        return os + "-" + arch;
    }

    private static string MainLibrary(string platform) =>
        platform.StartsWith("windows", StringComparison.Ordinal) ? "fletvm_embed.dll"
        : platform.StartsWith("macos", StringComparison.Ordinal) ? "libfletvm_embed.dylib"
        : "libfletvm_embed.so";

    private static bool IsLibrary(string name) =>
        name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".so", StringComparison.Ordinal) ||
        name.EndsWith(".dylib", StringComparison.Ordinal);

    /// <summary>
    /// The platform's files in <paramref name="folder"/>, or null when its embedding library is not there: the order of
    /// its <c>files.txt</c> when it has one, else the other libraries by name and the embedding library last.
    /// </summary>
    private static EmbedNative? NativeFolder(string platform, string folder)
    {
        string main = MainLibrary(platform);
        if (!File.Exists(Path.Combine(folder, main)))
            return null;
        string index = Path.Combine(folder, "files.txt");
        List<string> files = File.Exists(index)
            ? [.. File.ReadAllLines(index).Select(line => line.Trim())
                .Where(name => name.Length > 0 && !name.Contains('/') && !name.Contains('\\') && File.Exists(Path.Combine(folder, name)))]
            : [.. Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>()
                .Where(name => IsLibrary(name) && name != main).Order(StringComparer.Ordinal), main];
        if (!files.Contains(main))
            files.Add(main);
        return new EmbedNative(platform, folder, files);
    }

    /// <summary>
    /// This machine's embedding library, built from Tools/FletVm/Embed.flet of frog's own checkout by this frog
    /// (<c>frog build --lib --shared</c>, clang, about a minute) once per version of FletVm's sources and of frog, into
    /// frog's temp folder. Null, with the reason printed, when there is no checkout or the build failed.
    /// </summary>
    private async Task<EmbedNative?> BuildEmbedNative()
    {
        string? fletVm = null;
        for (DirectoryInfo? candidate = new(AppContext.BaseDirectory); candidate is not null; candidate = candidate.Parent)
        {
            string tool = Path.Combine(candidate.FullName, "Tools", "FletVm");
            if (File.Exists(Path.Combine(tool, "Embed.flet")))
            {
                fletVm = tool;
                break;
            }
        }
        if (fletVm is null)
        {
            Fail("FletVm's sources are not found", "frog builds the embedding library from Tools/FletVm beside its own checkout.",
                "Pass --embed-native <dir> with a fletvm_embed library built elsewhere.");
            return null;
        }

        string platform = CurrentNativePlatform();
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(typeof(Cli).Assembly.ManifestModule.ModuleVersionId.ToByteArray());
        foreach (string file in Directory.EnumerateFiles(fletVm, "*", SearchOption.AllDirectories)
                     .Where(file => Path.GetExtension(file) is ".flet" or ".pad" or ".lock")
                     .Where(file => !Path.GetRelativePath(fletVm, file).Replace('\\', '/').Split('/')
                         .Any(part => part is "build" or "bench" or ".lily" or "bin" or "obj"))
                     .Order(StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(fletVm, file).Replace('\\', '/')));
            hash.AppendData(await File.ReadAllBytesAsync(file));
        }
        string output = Path.Combine(Path.GetTempPath(), $"froglet-fletvm-embed-{platform}-{Convert.ToHexString(hash.GetHashAndReset())[..16]}");
        if (File.Exists(Path.Combine(output, ".complete")) && NativeFolder(platform, output) is { } cached)
            return cached;

        ProcessStartInfo start;
        if (FrogLaunchers.FrogExecutable() is { } frog)
            start = new ProcessStartInfo(frog);
        else if (Environment.ProcessPath is { } self && typeof(Cli).Assembly.Location is { Length: > 0 } assembly)
        {
            start = new ProcessStartInfo(self);
            start.ArgumentList.Add(assembly);
        }
        else
        {
            Fail("frog cannot tell where it is", "It runs itself to build FletVm's embedding library.",
                "Pass --embed-native <dir> with a fletvm_embed library built by frog build --lib Tools/FletVm/Embed.flet --shared --name fletvm_embed.");
            return null;
        }
        string partial = output + "-" + Guid.NewGuid().ToString("N");
        foreach (string argument in new[] { "build", "--lib", "Embed.flet", "--shared", "--name", "fletvm_embed", "-o", partial })
            start.ArgumentList.Add(argument);
        start.WorkingDirectory = fletVm;
        start.UseShellExecute = false;
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.Environment["NO_COLOR"] = "1";
        await Console.Error.WriteLineAsync($"frog: building FletVm's embedding library for {platform}, once (about a minute)…");
        Stopwatch clock = Stopwatch.StartNew();
        using (Process process = Process.Start(start) ?? throw new IOException("frog did not start."))
        {
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0 || NativeFolder(platform, partial) is null)
            {
                Fail("FletVm's embedding library did not build", ((await stdout) + (await stderr)).Trim(),
                    "It needs clang (frog doctor says which compiler frog finds); --embed-native <dir> takes one built elsewhere.");
                return null;
            }
        }
        await Console.Error.WriteLineAsync($"frog: built in {clock.Elapsed.TotalSeconds:0} s, kept in {DisplayPath(output)}");
        await File.WriteAllTextAsync(Path.Combine(partial, ".complete"), "");
        try
        {
            Directory.Move(partial, output);
        }
        catch (IOException) when (File.Exists(Path.Combine(output, ".complete")))
        {
            Directory.Delete(partial, recursive: true);
        }
        return NativeFolder(platform, output);
    }

    /// <summary>
    /// The jar of an embedded program: a manifest naming ProgramLauncher and the program's bytecode, granting native
    /// access to the class path's code (java -jar needs no flag); the runtime with its FFM engine; each platform's
    /// native files with their <c>files.txt</c>; the bytecode.
    /// </summary>
    private static void WriteEmbeddedProgramJar(string jar, string runtime, IReadOnlyList<EmbedNative> natives, byte[] bytecode,
        string programResource)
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
                writer.WriteLine("Created-By: frog build --target jvm --engine embedded");
                writer.WriteLine("Main-Class: dev.froglet.embed.ProgramLauncher");
                writer.WriteLine("Froglet-Program: " + programResource);
                writer.WriteLine("Enable-Native-Access: ALL-UNNAMED");
                writer.WriteLine();
            }
            foreach (string file in Directory.EnumerateFiles(runtime, "*.class", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                archive.CreateEntryFromFile(file, Path.GetRelativePath(runtime, file).Replace('\\', '/'), CompressionLevel.Optimal);
            foreach (EmbedNative native in natives)
            {
                string prefix = "dev/froglet/native/" + native.Platform + "/";
                foreach (string file in native.Files)
                    archive.CreateEntryFromFile(Path.Combine(native.Folder, file), prefix + file, CompressionLevel.Optimal);
                ZipArchiveEntry index = archive.CreateEntry(prefix + "files.txt");
                using StreamWriter writer = new(index.Open(), new UTF8Encoding(false));
                writer.NewLine = "\n";
                foreach (string file in native.Files)
                    writer.WriteLine(file);
            }
            ZipArchiveEntry program = archive.CreateEntry(programResource, CompressionLevel.Optimal);
            using (Stream output = program.Open())
                output.Write(bytecode);
        }
        File.Move(partial, jar, overwrite: true);
    }
}
