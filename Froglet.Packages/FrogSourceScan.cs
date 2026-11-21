using System.IO.Compression;
using System.Text;
using Froglet.Syntax;

namespace Froglet.Packages;

/// <summary>
/// Reads a package's Froglet sources without compiling or running anything, to report what changed between two
/// versions that matters for trust: the native functions it binds with <c>extern</c>. Only the parser runs.
/// </summary>
public static class FrogSourceScan
{
    /// <summary>Every <c>extern</c> of the archive's <c>.flet</c> files, as <c>library.symbol</c>, sorted.</summary>
    public static IReadOnlyList<string> ExternsInArchive(byte[] archive)
    {
        SortedSet<string> externs = new(StringComparer.Ordinal);
        using ZipArchive zip = new(new MemoryStream(archive, writable: false), ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (!entry.FullName.EndsWith(".flet", StringComparison.OrdinalIgnoreCase) || entry.Length > FrogArchive.MaxExtractedBytes)
                continue;
            using StreamReader reader = new(entry.Open(), Encoding.UTF8);
            Collect(reader.ReadToEnd(), entry.FullName, externs);
        }
        return externs.ToArray();
    }

    /// <summary>Every <c>extern</c> of the <c>.flet</c> files under an unpacked package folder.</summary>
    public static IReadOnlyList<string> ExternsInFolder(string folder)
    {
        SortedSet<string> externs = new(StringComparer.Ordinal);
        if (!Directory.Exists(folder))
            return [];
        foreach (string file in Directory.EnumerateFiles(folder, "*.flet", SearchOption.AllDirectories).Take(FrogArchive.MaxEntries))
            Collect(File.ReadAllText(file, Encoding.UTF8), file, externs);
        return externs.ToArray();
    }

    /// <summary>The <c>extern</c> declarations of one source text, as <c>library.symbol</c>.</summary>
    public static IEnumerable<string> Externs(string source, string path = "<package>")
    {
        SortedSet<string> externs = new(StringComparer.Ordinal);
        Collect(source, path, externs);
        return externs;
    }

    private static void Collect(string source, string path, SortedSet<string> externs)
    {
        SyntaxTree tree = SyntaxTree.Parse(source, path);
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            if (declaration is FunctionDeclarationSyntax { IsExtern: true } function)
                externs.Add($"{function.ExternLibraryName ?? "?"}.{function.ExternSymbolName ?? function.Identifier.Text}");
        }
    }
}
