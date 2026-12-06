using System.Buffers;
using System.Net;

namespace Froglet.ProjectSystem;

/// <summary>
/// One <c>native &lt;library&gt; &lt;platform&gt; &lt;url&gt; sha256:&lt;hex&gt;</c> line: a prebuilt file for one platform
/// that <c>frog install</c> downloads, instead of every platform's binary travelling inside the archive. Only the
/// running platform's file is ever downloaded; its SHA-256 is checked before anything else reads it.
/// </summary>
/// <param name="Name">The logical library name <c>extern "…"</c> declarations use.</param>
/// <param name="Platform">A .NET runtime identifier from <see cref="FletNativeLibrary.KnownPlatforms"/>.</param>
/// <param name="Url">An <c>https</c> URL (or <c>http</c> to a loopback host, for local mirrors and tests).</param>
/// <param name="Sha256">The lowercase hex SHA-256 of the file, 64 characters.</param>
/// <param name="Line">The manifest line.</param>
public sealed record FletNativeDownload(string Name, string Platform, string Url, string Sha256, int Line)
{
    /// <summary>
    /// The name the downloaded file gets on disk: the URL's last segment when it is a plain file name, else the
    /// platform's convention for the library (<c>libfnv.dylib</c>, <c>libfnv.so</c>, <c>fnv.dll</c>). Windows
    /// appends <c>.dll</c> to a name without an extension, so the name matters.
    /// </summary>
    public string FileName
    {
        get
        {
            string segment = Uri.TryCreate(Url, UriKind.Absolute, out Uri? uri)
                ? WebUtility.UrlDecode(uri.Segments.LastOrDefault() ?? "")
                : "";
            return FletNativeFiles.IsPlainFileName(segment) && segment.Contains('.')
                ? segment
                : FletNativeFiles.ConventionalFileName(Name, Platform);
        }
    }
}

/// <summary>How a <see cref="FletNativeSource"/> is built.</summary>
public enum FletNativeSourceKind
{
    /// <summary><c>native &lt;library&gt; source &lt;folder&gt; [file.c…] [-DNAME[=value]…]</c>: C files built with the C compiler.</summary>
    C,

    /// <summary><c>native &lt;library&gt; cargo &lt;folder&gt;</c>: a Rust crate exporting a C ABI, built with cargo.</summary>
    Cargo
}

/// <summary>
/// A native library a package builds from sources it carries, for whatever platform installs it: a small C library
/// compiled with the same compiler as <c>frog run --native</c>, or a Rust wrapper crate built with cargo. No CMake,
/// vcpkg or Conan: the declaration is the whole build description.
/// </summary>
/// <param name="Name">The logical library name.</param>
/// <param name="Kind">C sources or a cargo crate.</param>
/// <param name="Folder">The source folder, relative to the package root, '/'-separated, never leaving it.</param>
/// <param name="Files">
/// The C and C++ files to compile, relative to <see cref="Folder"/>, in the order given; empty means every
/// <c>.c</c>, <c>.cpp</c>, <c>.cc</c> and <c>.cxx</c> file directly inside the folder, in ordinal order. Always empty
/// for cargo.
/// </param>
/// <param name="Defines">Preprocessor definitions (<c>NAME</c> or <c>NAME=value</c>), in the order given. Empty for cargo.</param>
/// <param name="Line">The manifest line.</param>
public sealed record FletNativeSource(
    string Name,
    FletNativeSourceKind Kind,
    string Folder,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Defines,
    int Line);

/// <summary>Rules shared by the manifest, the lock and the installer about native files and where they come from.</summary>
public static class FletNativeFiles
{
    /// <summary>
    /// Whether <paramref name="text"/> is a URL a native file may be downloaded from: <c>https</c>, or <c>http</c> to
    /// a loopback host (<c>localhost</c>, <c>127.0.0.0/8</c>, <c>::1</c>), with a host, without credentials or a
    /// fragment. Publishing a package also refuses the loopback form: only <c>https</c> reaches other machines.
    /// </summary>
    public static bool IsDownloadUrl(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && IsDownloadUrl(uri);

    /// <inheritdoc cref="IsDownloadUrl(string)"/>
    public static bool IsDownloadUrl(Uri uri) =>
        uri.IsAbsoluteUri &&
        uri.Host.Length > 0 &&
        uri.UserInfo.Length == 0 &&
        uri.Fragment.Length == 0 &&
        (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && IsLoopback(uri)));

    /// <summary>Whether the URL names this machine: <c>localhost</c> or a loopback address.</summary>
    public static bool IsLoopback(Uri uri) =>
        string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        (IPAddress.TryParse(uri.Host.Trim('[', ']'), out IPAddress? address) && IPAddress.IsLoopback(address));

    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");

    /// <summary>Whether <paramref name="text"/> is <c>sha256:</c> followed by 64 hex digits; returns them lowercased.</summary>
    public static bool TryParseSha256(string text, out string hex)
    {
        hex = "";
        if (!text.StartsWith("sha256:", StringComparison.Ordinal) || text.Length != 7 + 64 ||
            text.AsSpan(7).ContainsAnyExcept(HexDigits))
            return false;
        hex = text[7..].ToLowerInvariant();
        return true;
    }

    /// <summary>A file name with nothing a path or a shell could misread: letters, digits and <c>. _ - +</c>.</summary>
    public static bool IsPlainFileName(string name) =>
        name.Length is > 0 and <= 128 &&
        name[0] != '.' && name[0] != '-' &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-' or '+');

    /// <summary>Whether a manifest path is relative, '/'-separated and stays inside the package.</summary>
    public static bool IsContainedPath(string path) =>
        path.Length > 0 && !path.StartsWith('/') && !path.Contains(':') && !path.Contains('\\') &&
        path.Split('/').All(segment => segment is not ("" or "." or ".."));

    /// <summary>The source files a <c>native … source</c> line compiles: C (<c>.c</c>) and C++ (<c>.cpp .cc .cxx</c>).</summary>
    public static IReadOnlyList<string> SourceExtensions { get; } = [".c", ".cpp", ".cc", ".cxx"];

    /// <summary>Whether <paramref name="path"/> names a C or C++ source file.</summary>
    public static bool IsSourceFile(string path) =>
        SourceExtensions.Any(extension => path.EndsWith(extension, StringComparison.Ordinal));

    /// <summary>The file a platform's loader and linker expect for <paramref name="library"/>.</summary>
    public static string ConventionalFileName(string library, string platform) =>
        platform.StartsWith("win-", StringComparison.Ordinal) ? library + ".dll"
        : platform.StartsWith("osx-", StringComparison.Ordinal) ? "lib" + library + ".dylib"
        : platform == "browser-wasm" ? library + ".wasm"
        : "lib" + library + ".so";

    /// <summary>
    /// Whether <paramref name="define"/> is a preprocessor definition frog passes on: a C identifier, optionally
    /// <c>=</c> and a value of letters, digits and <c>_ . + -</c> — nothing that could become another compiler flag.
    /// </summary>
    public static bool IsDefine(string define)
    {
        int equals = define.IndexOf('=');
        string name = equals < 0 ? define : define[..equals];
        string value = equals < 0 ? "" : define[(equals + 1)..];
        return name.Length is > 0 and <= 128 &&
               (char.IsAsciiLetter(name[0]) || name[0] == '_') &&
               name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_') &&
               value.Length <= 256 &&
               value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '.' or '+' or '-');
    }
}
