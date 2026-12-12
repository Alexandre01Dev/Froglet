using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Froglet.Compilation.C;

namespace Froglet.Tiering;

/// <summary>
/// The C runtime that FletVm's native tier links into each module's library (<see cref="FletModuleTier"/>), built once
/// per compiler, flags and runtime rather than on every <c>frog tier</c>: the runtime's own unit (<c>froglet-rt.c</c>)
/// as an object and, with clang, the runtime header precompiled (<c>-include-pch</c>).
/// </summary>
/// <remarks>
/// <para>
/// Measured on Windows (clang 23 for MSVC, 2026-12-12) with a three-function module: built as one unit with the
/// runtime private to it, the library took about 1.05 s, nearly all of it reading <c>froglet-rt.h</c> (527 KB once its
/// parts are spliced in) and <c>froglet-rt.c</c> with <c>windows.h</c>, and compiling the runtime again. With the
/// object linked in it took 0.48 s; with the header precompiled too, 0.30 s, of which the link is 0.17 s.
/// </para>
/// <para>
/// The library still holds its own copy of the runtime, as with <c>FROGLET_RT_PRIVATE</c>: the object is linked in
/// statically and compiled with <c>-fvisibility=hidden</c>, so none of its names is exported or binds to the host's
/// own runtime. What the unit gives up is inlining the runtime's out-of-line functions (allocation, the collector,
/// the world), which <c>frog run --native</c>'s programs never had either.
/// </para>
/// <para>
/// Everything lives in <c>$FROG_HOME/cache/tier-runtime/&lt;key&gt;/</c> (<c>~/.frog</c> by default), the key hashing
/// the compiler (its path, size, date and <c>--version</c>), the flags, <c>INCLUDE</c> (on Windows, which Visual C++
/// headers) and the runtime's text. Each file is written once under a name of its own and moved into place, never
/// rewritten: clang checks that the files a precompiled header was made from have not changed since. A precompiled
/// header the compiler refuses all the same (a system header updated in place) is deleted and the unit compiled
/// without it; the next build makes it again. The newest <see cref="KeptFolders"/> folders are kept.
/// <c>FROGLET_TIER_PREBUILT=0</c> turns all of this off: the unit is then built whole, as before.
/// </para>
/// </remarks>
internal static class FletTierRuntime
{
    /// <summary>The runtime's object, and its precompiled header when the compiler made one.</summary>
    internal sealed record Prebuilt(string Object, string? PrecompiledHeader);

    /// <summary>The cache folders kept, the most recently used first.</summary>
    internal const int KeptFolders = 8;

    /// <summary>
    /// The lines a linked unit starts with, before its first declaration, and what the precompiled header holds: a unit
    /// that defines anything else before the runtime header cannot use the prebuilt runtime, which was compiled
    /// without it.
    /// </summary>
    internal const string Prefix = "#define FROGLET_STANDALONE 1\n#include \"froglet-rt.h\"\n";

    /// <summary>A change to what the folder holds or how it is built makes a new key.</summary>
    private const int LayoutVersion = 1;

    private const string ObjectName = "froglet-rt.o";
    private const string HeaderName = "froglet-rt.pch";
    private const string HeaderFailedName = "froglet-rt.pch.failed";
    private const string PrefixName = "tier-prefix.h";

    private static readonly Lazy<string> RuntimeHash = new(() =>
        Hash(FletCCompiler.RuntimeHeaderSource) + Hash(FletCCompiler.RuntimeSource));

    /// <summary>
    /// The cache: <c>$FROG_HOME/cache/tier-runtime</c>, else <c>~/.frog/cache/tier-runtime</c>; null when
    /// <c>FROGLET_TIER_PREBUILT=0</c>.
    /// </summary>
    internal static string? DefaultDirectory() =>
        Environment.GetEnvironmentVariable("FROGLET_TIER_PREBUILT") == "0"
            ? null
            : Path.Combine(Path.GetDirectoryName(FletNativeTier.DefaultCacheDirectory())!, "tier-runtime");

    /// <summary>Whether <paramref name="compilerVersion"/>, the compiler's <c>--version</c>, is clang's.</summary>
    internal static bool IsClang(string compilerVersion) =>
        compilerVersion.Contains("clang version", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The runtime built by <paramref name="compiler"/> with <paramref name="flags"/> under <paramref name="root"/>,
    /// built now when missing (the object and the precompiled header side by side); null, with the reason, when the
    /// object could not be built.
    /// </summary>
    internal static Prebuilt? Get(string root, string compiler, string compilerVersion, IReadOnlyList<string> flags,
        out string? failure)
    {
        failure = null;
        string folder = Path.Combine(root, Key(compiler, compilerVersion, flags));
        string objectFile = Path.Combine(folder, ObjectName);
        string header = Path.Combine(folder, HeaderName);
        bool wantsHeader = IsClang(compilerVersion);
        if (File.Exists(objectFile) &&
            (!wantsHeader || File.Exists(header) || File.Exists(Path.Combine(folder, HeaderFailedName))))
        {
            Touch(folder);
            return new Prebuilt(objectFile, File.Exists(header) ? header : null);
        }

        string prefix = Path.Combine(folder, PrefixName);
        try
        {
            Directory.CreateDirectory(folder);
            WriteOnce(Path.Combine(folder, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            WriteOnce(Path.Combine(folder, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            WriteOnce(prefix, Prefix);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            failure = $"The tier's runtime could not be written to '{folder}': {exception.Message}";
            return null;
        }

        // Paths in full: a precompiled header names the files it was made from, which clang finds again from any folder.
        Task<string?> objectBuild = File.Exists(objectFile)
            ? Task.FromResult<string?>(null)
            : Task.Run(() => Build(compiler, [.. flags, "-c", Path.Combine(folder, "froglet-rt.c")], folder, objectFile));
        Task<string?> headerBuild = !wantsHeader || File.Exists(header)
            ? Task.FromResult<string?>(null)
            : Task.Run(() => Build(compiler, [.. flags, "-x", "c-header", prefix], folder, header));
        failure = objectBuild.GetAwaiter().GetResult();
        if (headerBuild.GetAwaiter().GetResult() is { } headerFailure)
        {
            // Not asked again on every build: the object alone is most of the gain.
            TryWriteOnce(Path.Combine(folder, HeaderFailedName), headerFailure + "\n");
        }
        if (!File.Exists(objectFile))
        {
            failure ??= "The tier's runtime object was not built.";
            return null;
        }
        Prune(root, folder);
        return new Prebuilt(objectFile, File.Exists(header) ? header : null);
    }

    /// <summary>
    /// Deletes a precompiled header the compiler refused, so that the next build makes it again from files as they are
    /// now; the build that found it compiles without it.
    /// </summary>
    internal static void Forget(string precompiledHeader) => FletNativeTier.TryDelete(precompiledHeader);

    /// <summary>The folder's name: the compiler, its flags, the Visual C++ headers and the runtime's text.</summary>
    internal static string Key(string compiler, string compilerVersion, IReadOnlyList<string> flags)
    {
        FletMsvcEnvironment.Ensure();
        StringBuilder key = new();
        key.Append("tier-runtime ").Append(LayoutVersion.ToString(CultureInfo.InvariantCulture)).Append('\0')
            .Append(compiler).Append('\0');
        if (Resolve(compiler) is { } file)
        {
            key.Append(file.FullName).Append('\0').Append(file.Length.ToString(CultureInfo.InvariantCulture)).Append('\0')
                .Append(file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\0');
        }
        key.Append(compilerVersion).Append('\0').AppendJoin(' ', flags).Append('\0')
            .Append(Environment.GetEnvironmentVariable("INCLUDE") ?? "").Append('\0')
            .Append(Prefix).Append('\0').Append(RuntimeHash.Value);
        return Hash(key.ToString())[..32];
    }

    /// <summary>Runs the compiler into a name of its own, then moves the result into place; the failure, or null.</summary>
    private static string? Build(string compiler, IReadOnlyList<string> arguments, string folder, string target)
    {
        string partial = target + $".{Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}-{Guid.NewGuid():N}.partial";
        (int exitCode, string output, string error) = FletNativeTier.Run(compiler, [.. arguments, "-o", partial], folder);
        if (exitCode != 0 || !File.Exists(partial))
        {
            FletNativeTier.TryDelete(partial);
            return $"{Path.GetFileName(target)}: {Path.GetFileName(compiler)} exited with " +
                $"{exitCode.ToString(CultureInfo.InvariantCulture)}: {(error + output).Trim()}";
        }
        Publish(partial, target);
        return null;
    }

    /// <summary>Moves a finished file under its name; if another build got there first, its copy is as good.</summary>
    private static void Publish(string partial, string path)
    {
        try
        {
            File.Move(partial, path, overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            FletNativeTier.TryDelete(partial);
        }
    }

    /// <summary>Writes a file that does not exist yet; one that does is left as it is, date included.</summary>
    private static void WriteOnce(string path, string text)
    {
        if (File.Exists(path))
            return;
        string partial = path + $".{Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}-{Guid.NewGuid():N}.partial";
        File.WriteAllText(partial, text, new UTF8Encoding(false));
        Publish(partial, path);
    }

    private static void TryWriteOnce(string path, string text)
    {
        try
        {
            WriteOnce(path, text);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Only a note: the next build tries the header again.
        }
    }

    /// <summary>Marks the folder as just used, so that pruning keeps it.</summary>
    private static void Touch(string folder)
    {
        try
        {
            Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another build holds it: it is in use, which is all the date says.
        }
    }

    /// <summary>Keeps the <see cref="KeptFolders"/> most recently used folders under <paramref name="root"/>.</summary>
    private static void Prune(string root, string current)
    {
        DirectoryInfo[] folders;
        try
        {
            folders = new DirectoryInfo(root).GetDirectories();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return;
        }
        if (folders.Length <= KeptFolders)
            return;
        foreach (DirectoryInfo folder in folders.OrderByDescending(folder => folder.LastWriteTimeUtc).Skip(KeptFolders))
        {
            if (string.Equals(folder.FullName, Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                folder.Delete(recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // In use by a build right now (Windows): the next prune takes it.
            }
        }
    }

    /// <summary>The compiler's file: the path itself, else the first match on PATH.</summary>
    private static FileInfo? Resolve(string compiler)
    {
        if (File.Exists(compiler))
            return new FileInfo(compiler);
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ""] : [""];
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (folder.Length == 0)
                continue;
            foreach (string extension in extensions)
            {
                string candidate = Path.Combine(folder, compiler + extension);
                if (File.Exists(candidate))
                    return new FileInfo(candidate);
            }
        }
        return null;
    }

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
