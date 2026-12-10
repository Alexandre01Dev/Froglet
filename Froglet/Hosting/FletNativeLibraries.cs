using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Froglet.Hosting;

/// <summary>
/// Configures the native libraries <c>extern</c> functions may load, passed to
/// <see cref="FletHostBuilder.AllowNativeLibraries(Action{FletNativeLibraryOptions}?)"/>.
/// </summary>
/// <remarks>
/// A library is named in Froglet by a <em>logical</em> name — <c>extern "sqlite" fun ...</c> — so the same
/// source runs on every platform. <see cref="Map"/> binds a logical name to the file this machine should load,
/// which is what a package manager does with the per-platform files a package declares. A name that is not
/// mapped is probed with the platform's conventions (<c>libname.dylib</c>, <c>libname.so</c>, <c>name.dll</c>)
/// in the search directories and then on the system search path.
/// </remarks>
public sealed class FletNativeLibraryOptions
{
    private readonly Dictionary<string, string> _mappings = new(StringComparer.Ordinal);
    private readonly List<string> _searchDirectories = [];

    /// <summary>Binds a logical library name to the file loaded for it on this machine.</summary>
    public FletNativeLibraryOptions Map(string name, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!_mappings.TryAdd(name, path))
            throw new InvalidOperationException($"Native library '{name}' is already mapped to '{_mappings[name]}'.");
        return this;
    }

    /// <summary>Adds a directory probed, before the system search path, for libraries that are not mapped.</summary>
    public FletNativeLibraryOptions AddSearchDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _searchDirectories.Add(Path.GetFullPath(directory));
        return this;
    }

    internal IReadOnlyDictionary<string, string> Mappings => _mappings;

    internal IReadOnlyList<string> SearchDirectories => _searchDirectories;
}

/// <summary>
/// The host's permission to load native code, and the loader that does it. A host has one only when it called
/// <see cref="FletHostBuilder.AllowNativeLibraries(Action{FletNativeLibraryOptions}?)"/>; without it every
/// <c>extern</c> declaration is a compile error (FLET1850), and a module compiled elsewhere fails with
/// FLET3101 when it calls one.
/// </summary>
/// <remarks>
/// <para>
/// Libraries are loaded on first use and never unloaded: a function pointer handed to generated code has no
/// owner that could say when the last call through it has returned, and unloading under a live pointer is a
/// crash rather than an error.
/// </para>
/// <para>
/// Nothing here makes a native call safe. A wrong signature, a null pointer dereferenced inside the library or
/// a C++ exception unwinding through the boundary takes the process down, which is why the capability is
/// opt-in at both the host and the project level.
/// </para>
/// </remarks>
public sealed class FletNativeLibraries
{
    private readonly Dictionary<string, string> _mappings;
    private readonly ConcurrentDictionary<string, nint> _handles = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string Library, string Symbol), nint> _symbols = new();

    internal FletNativeLibraries(FletNativeLibraryOptions options)
    {
        _mappings = new Dictionary<string, string>(options.Mappings, StringComparer.Ordinal);
        SearchDirectories = options.SearchDirectories.ToArray();
    }

    /// <summary>Logical library names bound to a file on this machine.</summary>
    public IReadOnlyDictionary<string, string> Mappings => _mappings;

    /// <summary>Directories probed before the system search path.</summary>
    public IReadOnlyList<string> SearchDirectories { get; }

    /// <summary>
    /// Resolves an exported symbol, loading its library on first use. Failure is a Froglet error code and a
    /// message naming every file that was tried — never an exception.
    /// </summary>
    /// <param name="library">The library as written in the extern declaration.</param>
    /// <param name="symbol">The C symbol.</param>
    /// <param name="sourceDirectory">The declaring source's directory, against which a relative path resolves.</param>
    /// <param name="address">The function's address.</param>
    /// <param name="errorCode">FLET3102 when the library cannot be loaded, FLET3103 when it lacks the symbol.</param>
    /// <param name="errorMessage">What failed, for the runtime error.</param>
    public bool TryResolve(
        string library,
        string symbol,
        string? sourceDirectory,
        out nint address,
        out string? errorCode,
        out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(symbol);
        errorCode = null;
        errorMessage = null;
        // A relative path means a different file from a different source directory, so it is cached by the
        // file it resolves to; a logical name means the same library wherever it is written.
        string key = IsPath(library) ? ResolvePath(_mappings.GetValueOrDefault(library, library), sourceDirectory) : library;
        if (_symbols.TryGetValue((key, symbol), out address))
            return true;

        if (!TryLoadLibrary(key, library, sourceDirectory, out nint handle, out string? loadFailure))
        {
            errorCode = "FLET3102";
            errorMessage = $"Native library '{library}' could not be loaded: {loadFailure}";
            return false;
        }

        bool found;
        try
        {
            found = NativeLibrary.TryGetExport(handle, symbol, out address);
            if (!found && OperatingSystem.IsWindows() && WindowsCrtName(library, symbol) is { } underscored)
                found = NativeLibrary.TryGetExport(handle, underscored, out address);
        }
        catch (Exception exception) when (exception is PlatformNotSupportedException or NotSupportedException)
        {
            found = false;
        }

        if (!found || address == 0)
        {
            address = 0;
            errorCode = "FLET3103";
            errorMessage = $"Native library '{library}' does not export a symbol named '{symbol}'.";
            return false;
        }

        _symbols.TryAdd((key, symbol), address);
        return true;
    }

    /// <summary>
    /// The files a library name stands for on this platform, in the order they are tried: a mapping, a path, a
    /// well-known system library (<c>c</c> and <c>m</c>), or the platform's naming conventions.
    /// </summary>
    public IReadOnlyList<string> GetCandidates(string library, string? sourceDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(library);
        if (_mappings.TryGetValue(library, out string? mapped))
            return [ResolvePath(mapped, sourceDirectory)];
        if (IsPath(library))
            return [ResolvePath(library, sourceDirectory)];
        if (TryGetSystemLibrary(library, out string? system))
            return [system!];

        List<string> candidates = [];
        string[] fileNames = PlatformFileNames(library);
        IEnumerable<string> directories = SearchDirectories;
        if (sourceDirectory is not null)
            directories = directories.Append(sourceDirectory);
        foreach (string directory in directories)
        {
            foreach (string fileName in fileNames)
                candidates.Add(Path.Combine(directory, fileName));
        }
        // Bare file names last: the platform loader searches its own path for them.
        candidates.AddRange(fileNames);
        if (OperatingSystem.IsWindows())
        {
            IEnumerable<string> path = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            candidates.AddRange(WindowsAbiNamedFiles(library, directories.Concat(path)));
            if (WindowsOwnName(library) is { } own)
                candidates.Add(own);
        }
        return candidates;
    }

    /// <summary>
    /// The DLLs MinGW names after their ABI version, <c>lib{name}-{digits}.dll</c> (<c>libsqlite3-0.dll</c>,
    /// <c>libcurl-4.dll</c>), found in <paramref name="directories"/> in that order, each directory's newest version
    /// first (<c>libcurl-10.dll</c> before <c>libcurl-4.dll</c>). The loader cannot search for a pattern, so the
    /// directories are listed.
    /// </summary>
    internal static IEnumerable<string> WindowsAbiNamedFiles(string library, IEnumerable<string> directories)
    {
        string prefix = $"lib{library}-";
        foreach (string directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(directory, prefix + "*.dll");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                continue;
            }
            List<(string File, string Version)> versioned = [];
            foreach (string file in files)
            {
                string name = Path.GetFileNameWithoutExtension(file);
                string version = name.Length > prefix.Length ? name[prefix.Length..] : string.Empty;
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && version.Length > 0 &&
                    version.All(char.IsAsciiDigit))
                    versioned.Add((file, version.TrimStart('0')));
            }
            // Numerically, highest first: a longer digit string (leading zeros aside) is a larger number.
            versioned.Sort((left, right) => left.Version.Length != right.Version.Length
                ? right.Version.Length.CompareTo(left.Version.Length)
                : string.CompareOrdinal(right.Version, left.Version));
            foreach ((string file, _) in versioned)
                yield return file;
        }
    }

    /// <summary>
    /// The name the Windows C runtime exports a POSIX function under — <c>_strdup</c> for <c>strdup</c>, as MSVC's
    /// oldnames.lib and MinGW's import library alias them for a linked program — for a symbol of <c>c</c> or
    /// <c>m</c> that is not found as written; null for any other symbol or library. Only the aliases whose
    /// underscored function has the POSIX signature are listed: <c>_read</c> takes an <c>unsigned</c> count and
    /// <c>_mkdir</c> no mode, so <c>read</c> and <c>mkdir</c> are not found rather than called wrongly.
    /// </summary>
    internal static string? WindowsCrtName(string library, string symbol) =>
        library is "c" or "m" && WindowsCrtAliases.Contains(symbol) ? "_" + symbol : null;

    private static readonly HashSet<string> WindowsCrtAliases = new(StringComparer.Ordinal)
    {
        "access", "chdir", "close", "dup", "dup2", "fdopen", "fileno", "getpid", "isatty", "putenv", "rmdir",
        "strdup", "stricmp", "strnicmp", "strlwr", "strupr", "umask", "unlink", "wcsdup",
        "j0", "j1", "jn", "y0", "y1", "yn"
    };

    /// <summary>A library's own Windows file name when it follows neither convention: zlib's is <c>zlib1.dll</c>.</summary>
    internal static string? WindowsOwnName(string library) => library == "z" ? "zlib1.dll" : null;

    /// <summary>
    /// The linker arguments that make a native binary link against the libraries a C unit calls: <c>-lm</c> for
    /// libm, the file itself for a mapped or path library, and <c>-L</c>/<c>-l</c> for a logical name.
    /// </summary>
    public IReadOnlyList<string> GetLinkerArguments(IEnumerable<string> libraries, string? sourceDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(libraries);
        List<string> arguments = [];
        bool searchDirectoriesAdded = false;
        foreach (string library in libraries.Distinct(StringComparer.Ordinal))
        {
            if (_mappings.TryGetValue(library, out string? mapped))
            {
                arguments.Add(LinkableFile(ResolvePath(mapped, sourceDirectory)));
                continue;
            }
            if (IsPath(library))
            {
                arguments.Add(LinkableFile(ResolvePath(library, sourceDirectory)));
                continue;
            }
            if (library == "c")
                continue;
            if (!searchDirectoriesAdded)
            {
                foreach (string directory in SearchDirectories)
                    arguments.Add($"-L{directory}");
                searchDirectoriesAdded = true;
            }
            arguments.Add($"-l{library}");
        }
        return arguments;
    }

    /// <summary>
    /// The file a linker takes for a library file: on Windows a DLL is linked through its import library when one
    /// lies beside it (<c>frogsys.dll.lib</c>, as cargo names it, or <c>frogsys.lib</c>); MSVC's linker refuses the
    /// DLL itself.
    /// </summary>
    private static string LinkableFile(string path)
    {
        if (!OperatingSystem.IsWindows() || !path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            return path;
        if (File.Exists(path + ".lib"))
            return path + ".lib";
        string sibling = Path.ChangeExtension(path, ".lib");
        return File.Exists(sibling) ? sibling : path;
    }

    private bool TryLoadLibrary(
        string key, string library, string? sourceDirectory, out nint handle, out string? failure)
    {
        failure = null;
        if (_handles.TryGetValue(key, out handle))
            return true;

        IReadOnlyList<string> candidates = GetCandidates(library, sourceDirectory);
        foreach (string candidate in candidates)
        {
            try
            {
                if (NativeLibrary.TryLoad(candidate, out handle))
                {
                    _handles.TryAdd(key, handle);
                    return true;
                }
            }
            catch (Exception exception) when (exception is PlatformNotSupportedException or NotSupportedException
                                                  or ArgumentException)
            {
                failure = $"this runtime cannot load native libraries ({exception.Message}).";
                handle = 0;
                return false;
            }
        }

        handle = 0;
        failure = $"tried {string.Join(", ", candidates.Select(candidate => $"'{candidate}'"))}.";
        return false;
    }

    /// <summary>Whether a library string names a file rather than a logical library.</summary>
    public static bool IsPath(string library) =>
        library.Contains('/') || library.Contains('\\') ||
        library.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase) ||
        library.EndsWith(".so", StringComparison.OrdinalIgnoreCase) ||
        library.Contains(".so.", StringComparison.OrdinalIgnoreCase) ||
        library.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

    private static string ResolvePath(string path, string? sourceDirectory)
    {
        if (Path.IsPathRooted(path))
            return path;
        return Path.GetFullPath(Path.Combine(sourceDirectory ?? Environment.CurrentDirectory, path));
    }

    /// <summary>
    /// The C runtime and libm under their logical names. They are named rather than probed because their files
    /// are not found by convention: libm on Linux is <c>libm.so.6</c> (a bare <c>libm.so</c> is often a linker
    /// script), both live in libSystem on macOS, and in the universal CRT on Windows.
    /// </summary>
    private static bool TryGetSystemLibrary(string library, out string? file)
    {
        file = null;
        if (library is not ("c" or "m"))
            return false;
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            file = "/usr/lib/libSystem.B.dylib";
        else if (OperatingSystem.IsWindows())
            file = "ucrtbase.dll";
        else
            file = library == "m" ? "libm.so.6" : "libc.so.6";
        return true;
    }

    private static string[] PlatformFileNames(string library)
    {
        if (OperatingSystem.IsWindows())
            return [$"{library}.dll", $"lib{library}.dll"];
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
            return [$"lib{library}.dylib", $"{library}.dylib", $"lib{library}.so"];
        return [$"lib{library}.so", $"{library}.so"];
    }
}
