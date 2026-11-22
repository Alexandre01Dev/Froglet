using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>
/// The <c>native</c> lines of a manifest, every error FLET1512:
/// <code>
/// native &lt;library&gt;                                        authorizes the library for extern (the C FFI form)
/// native &lt;library&gt; &lt;platform&gt; &lt;relative-path&gt;            a file the package ships for one platform
/// native &lt;library&gt; &lt;platform&gt; &lt;url&gt; sha256:&lt;hex&gt;          a prebuilt file frog install downloads
/// native &lt;library&gt; source &lt;folder&gt; [file.c|.cpp…] [-DNAME[=v]…]  C/C++ frog compiles for the platform installing it
/// native &lt;library&gt; cargo &lt;folder&gt;                          a Rust crate with a C ABI, built with cargo
/// </code>
/// Every long form also authorizes the library.
/// </summary>
internal sealed partial class FletPackageMetadataBuilder
{
    private readonly List<FletNativeDownload> _downloads = [];
    private readonly List<FletNativeSource> _sources = [];

    private const string NativeForms =
        "'native <library>', 'native <library> <platform> <relative-path>', " +
        "'native <library> <platform> <https-url> sha256:<hex>', " +
        "'native <library> source <folder> [file.c|file.cpp…] [-DNAME[=value]…]' or 'native <library> cargo <folder>'";

    private void ParseNative(string[] parts, int line, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        if (parts.Length == 2)
        {
            ParseNativeAuthorization(parts[1], source, span, diagnostics);
            return;
        }
        if (parts.Length < 4)
        {
            diagnostics.Report("FLET1512", $"Expected {NativeForms}.", source, span);
            return;
        }

        string library = parts[1];
        if (!library.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
        {
            diagnostics.Report("FLET1512", $"Invalid native library name '{library}'.", source, span);
            return;
        }

        string form = parts[2];
        if (form is "source" or "cargo")
        {
            ParseNativeSource(library, form == "source" ? FletNativeSourceKind.C : FletNativeSourceKind.Cargo, parts, line,
                source, span, diagnostics);
            return;
        }
        if (!FletNativeLibrary.KnownPlatforms.Contains(form, StringComparer.Ordinal))
        {
            diagnostics.Report("FLET1512",
                $"Unknown platform '{form}'; expected one of {string.Join(", ", FletNativeLibrary.KnownPlatforms)}, " +
                "or 'source' or 'cargo' to build the library.", source, span);
            return;
        }
        if (_natives.Any(existing => existing.Name == library && existing.Platform == form) ||
            _downloads.Any(existing => existing.Name == library && existing.Platform == form))
        {
            diagnostics.Report("FLET1512", $"Native library '{library}' is already declared for {form}.", source, span);
            return;
        }

        bool looksLikeUrl = parts[3].Contains("://", StringComparison.Ordinal);
        if (parts.Length == 5 || looksLikeUrl)
        {
            ParseNativeDownload(library, form, parts, line, source, span, diagnostics);
            return;
        }
        if (parts.Length != 4)
        {
            diagnostics.Report("FLET1512", $"Expected {NativeForms}.", source, span);
            return;
        }

        string path = parts[3].Replace('\\', '/');
        if (!FletNativeFiles.IsContainedPath(path))
        {
            diagnostics.Report("FLET1512",
                $"Native library path '{parts[3]}' must be relative to the package and stay inside it.", source, span);
            return;
        }
        _natives.Add(new FletNativeLibrary(library, form, path, line));
        Authorize(library);
    }

    private void ParseNativeAuthorization(string text, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        string authorized = text.Length >= 2 && text[0] == '"' && text[^1] == '"' ? text[1..^1] : text;
        if (string.IsNullOrWhiteSpace(authorized))
        {
            diagnostics.Report("FLET1512", "Expected 'native <library>' in the Froglet project manifest, for example 'native m'.",
                source, span);
            return;
        }
        if (!_nativeAuthorizations.Add(authorized))
        {
            diagnostics.Report("FLET1512", $"Native library '{authorized}' is already authorized by this project.",
                source, span);
            return;
        }
        Authorize(authorized);
    }

    /// <summary><c>native fnv osx-arm64 https://example.org/libfnv.dylib sha256:…</c>.</summary>
    private void ParseNativeDownload(string library, string platform, string[] parts, int line, SourceText source,
        TextSpan span, DiagnosticBag diagnostics)
    {
        if (parts.Length != 5)
        {
            diagnostics.Report("FLET1512",
                $"A downloaded native file needs its hash: 'native {library} {platform} <https-url> sha256:<hex>'. " +
                "frog refuses a file whose SHA-256 differs, so the URL alone is never trusted.", source, span);
            return;
        }
        string url = parts[3];
        if (!FletNativeFiles.IsDownloadUrl(url))
        {
            diagnostics.Report("FLET1512",
                $"Native files are downloaded over https only: '{url}' is not an https URL (plain http is accepted for " +
                "localhost alone, and a URL may carry no credentials or '#' fragment).", source, span);
            return;
        }
        if (!FletNativeFiles.TryParseSha256(parts[4], out string hex))
        {
            diagnostics.Report("FLET1512",
                $"Expected 'sha256:' followed by 64 hexadecimal digits after the URL, not '{parts[4]}'.", source, span);
            return;
        }
        _downloads.Add(new FletNativeDownload(library, platform, url, hex, line));
        Authorize(library);
    }

    /// <summary><c>native fnv source csrc fnv1a.c -DFNV_WIDE=1</c> or <c>native rfnv cargo crate</c>.</summary>
    private void ParseNativeSource(string library, FletNativeSourceKind kind, string[] parts, int line, SourceText source,
        TextSpan span, DiagnosticBag diagnostics)
    {
        string keyword = kind == FletNativeSourceKind.C ? "source" : "cargo";
        string folder = parts[3].Replace('\\', '/').TrimEnd('/');
        if (!FletNativeFiles.IsContainedPath(folder))
        {
            diagnostics.Report("FLET1512",
                $"The {keyword} folder '{parts[3]}' must be relative to the package and stay inside it.", source, span);
            return;
        }
        if (_sources.Any(existing => existing.Name == library))
        {
            diagnostics.Report("FLET1512",
                $"Native library '{library}' already has a 'source' or 'cargo' line; one build per library.", source, span);
            return;
        }
        if (kind == FletNativeSourceKind.Cargo && parts.Length != 4)
        {
            diagnostics.Report("FLET1512",
                $"Expected 'native {library} cargo <folder>': the crate's Cargo.toml says everything else.", source, span);
            return;
        }

        List<string> files = [];
        List<string> defines = [];
        foreach (string token in parts.Skip(4))
        {
            if (token.StartsWith("-D", StringComparison.Ordinal))
            {
                string define = token[2..];
                if (!FletNativeFiles.IsDefine(define))
                {
                    diagnostics.Report("FLET1512",
                        $"Invalid definition '{token}': expected -DNAME or -DNAME=value, a C identifier and a value of " +
                        "letters, digits and _ . + -.", source, span);
                    return;
                }
                defines.Add(define);
                continue;
            }
            if (token.StartsWith('-'))
            {
                diagnostics.Report("FLET1512",
                    $"'{token}' is not allowed: frog chooses the compiler flags itself so every machine builds the same " +
                    "library; a 'source' line takes C and C++ files and -D definitions only.", source, span);
                return;
            }
            string file = token.Replace('\\', '/');
            if (!FletNativeFiles.IsSourceFile(file) || !FletNativeFiles.IsContainedPath(file))
            {
                diagnostics.Report("FLET1512",
                    $"'{token}' is not a C or C++ file inside the source folder: list '.c', '.cpp', '.cc' or '.cxx' " +
                    $"files relative to '{folder}'.", source, span);
                return;
            }
            if (files.Contains(file, StringComparer.Ordinal))
            {
                diagnostics.Report("FLET1512", $"'{token}' is listed twice.", source, span);
                return;
            }
            files.Add(file);
        }

        _sources.Add(new FletNativeSource(library, kind, folder, files, defines, line));
        Authorize(library);
    }

    private void Authorize(string library)
    {
        if (!_nativeNames.Contains(library, StringComparer.Ordinal))
            _nativeNames.Add(library);
    }
}
