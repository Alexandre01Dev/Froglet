using System.Text;
using System.Text.Json;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Packages;

/// <summary>One documented declaration of a module: a function, a type, or a member of a type.</summary>
/// <param name="Kind"><c>function</c>, <c>class</c>, <c>interface</c>, <c>record</c>, <c>enum</c>, <c>type</c>, <c>method</c>, <c>field</c>, <c>variant</c>.</param>
/// <param name="Name">Its name.</param>
/// <param name="Signature">Its declaration as written, without the body, on one line.</param>
/// <param name="Doc">Its <c>///</c> comment (Markdown, untrusted), or null.</param>
/// <param name="Line">The 1-based line of the declaration.</param>
/// <param name="Exported">Whether it is <c>export</c>ed: what an importer reaches.</param>
/// <param name="Members">Methods, fields or variants of a type.</param>
public sealed record FrogDocItem(
    string Kind, string Name, string Signature, string? Doc, int Line, bool Exported, IReadOnlyList<FrogDocItem> Members);

/// <summary>One module of a package: <c>json</c> for <c>json.flet</c>, <c>json.format</c> for <c>json/format.flet</c>.</summary>
public sealed record FrogDocModule(string Name, string Path, string? Doc, IReadOnlyList<FrogDocItem> Items);

/// <summary>
/// The documentation model of a Froglet library, read from its sources with the parser — nothing is compiled or run,
/// so it is safe on an untrusted archive. It is what <c>frog doc --json</c> prints and what the registry hands to
/// frog-docs at publish time. Its JSON shape is <see cref="Schema"/>; frog-docs owns the schema, and this follows it.
/// </summary>
public sealed record FrogDocModel(
    string Name,
    string Version,
    string? Description,
    string? License,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<FrogDocModule> Modules,
    string? Readme)
{
    /// <summary>The model's schema name and version, provisional until frog-docs publishes its own (thread docs-frogpkg).</summary>
    public const string Schema = "frogdocs-model/0";

    /// <summary>Bounds for untrusted packages: past them the model is refused, not truncated silently.</summary>
    public const int MaxModules = 500;
    public const int MaxModuleBytes = 1024 * 1024;
    public const long MaxTotalBytes = 8L * 1024 * 1024;
    public const int MaxReadmeBytes = 512 * 1024;

    /// <summary>The model of the package in <paramref name="directory"/> (a project folder with its manifest).</summary>
    public static FrogDocModel FromDirectory(string directory)
    {
        string root = System.IO.Path.GetFullPath(directory);
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        long total = 0;
        foreach (string relative in FrogArchive.ListFiles(root))
        {
            if (!IsWanted(relative))
                continue;
            string path = System.IO.Path.Combine(root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            long length = new FileInfo(path).Length;
            total += length;
            if (length > Limit(relative) || total > MaxTotalBytes)
                throw new FrogPackageException($"'{relative}' makes the package too large to document.");
            files[relative] = File.ReadAllText(path, Encoding.UTF8);
        }
        return FromFiles(files);
    }

    /// <summary>The model of a package archive, read without unpacking it to disk.</summary>
    public static FrogDocModel FromArchive(byte[] archive)
    {
        IReadOnlyDictionary<string, string> files = FrogArchive.ReadTextEntries(archive, IsWanted, Limit, MaxTotalBytes);
        return FromFiles(files);
    }

    private static bool IsWanted(string relative) =>
        relative == FletProjectManifest.DefaultFileName || IsReadme(relative) ||
        (relative.EndsWith(".flet", StringComparison.Ordinal) && !relative.EndsWith("_test.flet", StringComparison.Ordinal));

    private static long Limit(string relative) =>
        relative == FletProjectManifest.DefaultFileName ? FrogArchive.MaxManifestBytes
        : IsReadme(relative) ? MaxReadmeBytes
        : MaxModuleBytes;

    private static bool IsReadme(string relative) =>
        !relative.Contains('/') && relative.StartsWith("README", StringComparison.OrdinalIgnoreCase) &&
        (relative.Length == 6 || relative[6] == '.');

    /// <summary>The model from a package's files: '/'-separated relative paths to their text.</summary>
    public static FrogDocModel FromFiles(IReadOnlyDictionary<string, string> files)
    {
        if (!files.TryGetValue(FletProjectManifest.DefaultFileName, out string? manifestText))
            throw new FrogPackageException($"The package has no {FletProjectManifest.DefaultFileName}.");
        FletProjectManifestResult manifest = FletProjectManifest.ParsePackageManifest(manifestText);
        if (!manifest.IsSuccess || manifest.Manifest!.Package.Name is null || manifest.Manifest.Package.Version is null)
            throw new FrogPackageException("The package manifest is invalid or has no name and version.");
        FletPackageMetadata package = manifest.Manifest.Package;
        string name = package.Name!;

        List<FrogDocModule> modules = [];
        foreach ((string path, string source) in files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            string? module = ModuleName(name, path);
            if (module is null)
                continue;
            if (modules.Count >= MaxModules)
                throw new FrogPackageException($"The package has more than {MaxModules} modules to document.");
            modules.Add(ReadModule(module, path, source));
        }
        // The package's own module first, then its sub-modules by name.
        modules.Sort((left, right) => left.Name == name ? -1 : right.Name == name ? 1 : string.CompareOrdinal(left.Name, right.Name));

        string? readme = files.Where(pair => IsReadme(pair.Key)).OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Value).FirstOrDefault();
        return new FrogDocModel(name, package.Version!.ToString(), package.Description, package.License,
            package.Keywords.ToArray(), modules, readme);
    }

    /// <summary><c>json</c> for <c>json.flet</c>, <c>json.format</c> for <c>json/format.flet</c>; null for other files.</summary>
    internal static string? ModuleName(string package, string path)
    {
        if (!path.EndsWith(".flet", StringComparison.Ordinal) || path.EndsWith("_test.flet", StringComparison.Ordinal))
            return null;
        if (path == package + ".flet")
            return package;
        if (!path.StartsWith(package + "/", StringComparison.Ordinal))
            return null;
        string[] segments = path[..^5].Split('/');
        return segments.All(FletPackageMetadata.IsValidName) ? string.Join('.', segments) : null;
    }

    private static FrogDocModule ReadModule(string module, string path, string source)
    {
        SyntaxTree tree = SyntaxTree.Parse(source, path);
        SourceText text = tree.Text;
        List<FrogDocItem> items = [];
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            bool exported = statement is ExportDeclarationSyntax;
            StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            FrogDocItem? item = Describe(text, declaration, statement.Span.Start, exported);
            if (item is not null)
                items.Add(item);
        }
        return new FrogDocModule(module, path, ModuleDoc(text), items);
    }

    private static FrogDocItem? Describe(SourceText text, StatementSyntax declaration, int anchor, bool exported)
    {
        int line = text.GetPosition(declaration.Span.Start).Line;
        string? doc = DocBefore(text, anchor);
        switch (declaration)
        {
            case FunctionDeclarationSyntax function:
                return new FrogDocItem(function.StaticKeyword is null ? "function" : "method", function.Identifier.Text,
                    Header(text, declaration.Span.Start, function.Body?.Span.Start ?? declaration.Span.End), doc, line, exported, []);
            case ClassDeclarationSyntax type:
                return new FrogDocItem("class", type.Identifier.Text, Header(text, declaration.Span.Start, type.OpenBraceToken.Span.Start),
                    doc, line, exported, Members(text, type.Members));
            case InterfaceDeclarationSyntax type:
                return new FrogDocItem("interface", type.Identifier.Text, Header(text, declaration.Span.Start, type.OpenBraceToken.Span.Start),
                    doc, line, exported, Members(text, type.Members));
            case RecordDeclarationSyntax record:
                return new FrogDocItem("record", record.Identifier.Text, Header(text, declaration.Span.Start, record.OpenBrace.Span.Start),
                    doc, line, exported, record.Fields.Select(field => new FrogDocItem("field", field.Identifier.Text,
                        OneLine(text.GetText(field.Span)), DocBefore(text, field.Span.Start), text.GetPosition(field.Span.Start).Line,
                        exported, [])).ToArray());
            case EnumDeclarationSyntax enumeration:
                return new FrogDocItem("enum", enumeration.Identifier.Text,
                    Header(text, declaration.Span.Start, enumeration.OpenBrace.Span.Start), doc, line, exported,
                    enumeration.Variants.Select(variant => new FrogDocItem("variant", variant.Identifier.Text,
                        OneLine(text.GetText(variant.Span)), DocBefore(text, variant.Span.Start), text.GetPosition(variant.Span.Start).Line,
                        exported, [])).ToArray());
            case NewtypeDeclarationSyntax newtype:
                return new FrogDocItem("type", newtype.Identifier.Text, OneLine(text.GetText(declaration.Span)), doc, line, exported, []);
            default:
                return null;
        }
    }

    private static IReadOnlyList<FrogDocItem> Members(SourceText text, IReadOnlyList<StatementSyntax> members)
    {
        List<FrogDocItem> items = [];
        foreach (StatementSyntax member in members)
        {
            if (member is FunctionDeclarationSyntax function)
            {
                items.Add(new FrogDocItem("method", function.Identifier.Text,
                    Header(text, member.Span.Start, function.Body?.Span.Start ?? member.Span.End), DocBefore(text, member.Span.Start),
                    text.GetPosition(member.Span.Start).Line, true, []));
            }
            else if (member is VariableDeclarationSyntax { IsPrivate: false } field)
            {
                string signature = OneLine(text.GetText(field.Span));
                int equals = signature.IndexOf(" = ", StringComparison.Ordinal);
                if (equals > 0)
                    signature = signature[..equals]; // the initial value is the implementation, not the contract
                items.Add(new FrogDocItem("field", signature.Split(' ', ':').FirstOrDefault(part => part.Length > 0 &&
                        part is not ("var" or "let" or "val" or "readonly" or "static")) ?? signature,
                    signature.TrimEnd(';'), DocBefore(text, member.Span.Start), text.GetPosition(member.Span.Start).Line, true, []));
            }
        }
        return items;
    }

    private static string Header(SourceText text, int start, int end) =>
        OneLine(text.GetText(TextSpan.FromBounds(start, Math.Max(start, end))));

    /// <summary>Whitespace and newlines collapsed to single spaces, so a signature reads on one line.</summary>
    private static string OneLine(string text)
    {
        StringBuilder builder = new(text.Length);
        bool space = false;
        foreach (char character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                space = builder.Length > 0;
                continue;
            }
            if (space)
                builder.Append(' ');
            space = false;
            builder.Append(character);
        }
        string result = builder.ToString();
        return result.Length > 2000 ? result[..2000] + "…" : result;
    }

    /// <summary>The <c>///</c> lines directly above the line of <paramref name="position"/>, as the language server reads them.</summary>
    private static string? DocBefore(SourceText text, int position)
    {
        int lineIndex = text.GetPosition(position).Line - 1;
        List<string> lines = [];
        for (int index = lineIndex - 1; index >= 0; index--)
        {
            string content = LineText(text, index).Trim();
            if (!content.StartsWith("///", StringComparison.Ordinal))
                break;
            lines.Add(StripOne(content[3..]));
        }
        if (lines.Count == 0)
            return null;
        lines.Reverse();
        return string.Join('\n', lines);
    }

    /// <summary>A <c>///</c> block that opens the file and is followed by a blank line: the module's own comment.</summary>
    private static string? ModuleDoc(SourceText text)
    {
        List<string> lines = [];
        int index = 0;
        for (; index < text.LineCount; index++)
        {
            string content = LineText(text, index).Trim();
            if (!content.StartsWith("///", StringComparison.Ordinal))
                break;
            lines.Add(StripOne(content[3..]));
        }
        if (lines.Count == 0 || index >= text.LineCount || LineText(text, index).Trim().Length != 0)
            return null;
        return string.Join('\n', lines);
    }

    private static string StripOne(string line) => line.StartsWith(' ') ? line[1..] : line;

    private static string LineText(SourceText text, int lineIndex) =>
        text.GetText(TextSpan.FromBounds(text.GetLineStart(lineIndex), text.GetLineEnd(lineIndex)));

    /// <summary>The model as JSON (<see cref="Schema"/>): stable key order, two-space indentation, LF, final newline.</summary>
    public byte[] ToJson()
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("schema", Schema);
            writer.WriteString("generator", "frog " + FrogVersion.Text);
            writer.WriteStartObject("package");
            writer.WriteString("kind", "froglet-library");
            writer.WriteString("name", Name);
            writer.WriteString("version", Version);
            WriteOptional(writer, "description", Description);
            WriteOptional(writer, "license", License);
            writer.WriteStartArray("keywords");
            foreach (string keyword in Keywords)
                writer.WriteStringValue(keyword);
            writer.WriteEndArray();
            WriteOptional(writer, "readme", Readme);
            writer.WriteEndObject();
            writer.WriteStartArray("modules");
            foreach (FrogDocModule module in Modules)
            {
                writer.WriteStartObject();
                writer.WriteString("name", module.Name);
                writer.WriteString("path", module.Path);
                WriteOptional(writer, "doc", module.Doc);
                WriteItems(writer, "items", module.Items);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        string json = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
        return Encoding.UTF8.GetBytes(json + "\n");
    }

    private static void WriteItems(Utf8JsonWriter writer, string property, IReadOnlyList<FrogDocItem> items)
    {
        writer.WriteStartArray(property);
        foreach (FrogDocItem item in items)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", item.Kind);
            writer.WriteString("name", item.Name);
            writer.WriteString("signature", item.Signature);
            WriteOptional(writer, "doc", item.Doc);
            writer.WriteNumber("line", item.Line);
            writer.WriteBoolean("exported", item.Exported);
            if (item.Members.Count > 0)
                WriteItems(writer, "members", item.Members);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteOptional(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
            writer.WriteString(name, value);
    }
}
