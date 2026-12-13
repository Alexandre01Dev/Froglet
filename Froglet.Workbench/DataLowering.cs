using System.Globalization;
using System.Text;
using System.Text.Json;
using Froglet.Extensions;
using Froglet.Lexing;
using Froglet.Hosting;
using Froglet.StandardLibrary.Data;
using Froglet.Text;

namespace Froglet.Workbench;

/// <summary>Lower data to ordinary exports. Only checked identifiers and literal values reach Froglet source.</summary>
internal sealed class DataLowering(SourceText source)
{
    private readonly string _text = source.ToString();
    private readonly StringBuilder _output = new();
    private readonly List<FletSourceMapSegment> _segments = [];
    private readonly List<WorkbenchToken> _tokens = [];
    private readonly List<FletConstantExport> _objects = [];
    private TextSpan _location;
    private int _cursor;

    public static LoweredDocument Lower(LanguageDeclaration language, SourceText source, string format)
    {
        DataLowering writer = new(source);
        string path = WorkbenchEngine.GeneratedPathFor(language, source.FilePath);
        try
        {
            var root = DataFormats.Read(format, writer._text);
            if (format == "dataset" || root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0 &&
                root[0].ValueKind == JsonValueKind.Object)
                writer.Rows(root, requireId: format == "dataset");
            else
                writer.Properties(root, "value", 0);
            writer._tokens.Add(new("EOF", WorkbenchTokenKind.EndOfFile, new(source.Length, 0), "", null));
            return new LoweredDocument
            {
                Language = language, Source = source, GeneratedPath = path, Tokens = writer._tokens, Trivia = [], Tried = [],
                DataObjects = writer._objects, Froglet = writer._output.ToString(), Map = new FletSourceMap(path, source, writer._segments), Diagnostics = []
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new LoweredDocument
            {
                Language = language, Source = source, GeneratedPath = path, Tokens = [], Trivia = [], Tried = [],
                Diagnostics = [new(WorkbenchCodes.Syntax, $"Invalid {format} data. {ex.Message}", writer._location)]
            };
        }
    }

    private void Locate(string key, string name, HashSet<string> siblings)
    {
        int position = _text.IndexOf(key, _cursor, StringComparison.Ordinal);
        _location = position < 0 ? default : new(position, key.Length);
        if (!FletPackageNames.IsIdentifier(name) || FletCoreKeywords.IsKeyword(name) || !siblings.Add(name))
            throw new FormatException($"Invalid or duplicate Froglet field '{name}'.");
        if (position < 0)
            return;
        _cursor = _location.End;
        _tokens.Add(new(name, WorkbenchTokenKind.Declared, _location, key, "property"));
    }

    private void Emit(string text)
    {
        if (_output.Length + text.Length > Math.Max(WorkbenchEngine.MinimumOutputCap, (long)_text.Length * WorkbenchEngine.OutputFactor))
            throw new FormatException("Data expansion exceeds the workbench output limit.");
        _segments.Add(new(new(_output.Length, text.Length), _location, false));
        _output.Append(text);
    }

    private FletConstantExport Properties(JsonElement value, string name, int depth)
    {
        TextSpan span = _location;
        if (value.ValueKind == JsonValueKind.Object)
        {
            List<FletConstantExport> members = [];
            HashSet<string> siblings = new(StringComparer.Ordinal);
            foreach (var member in value.EnumerateObject())
            {
                string key = member.Name switch
                {
                    "#text" => "text",
                    ['@', ..] => "attr_" + member.Name[1..],
                    _ => member.Name
                };
                Locate(member.Name.TrimStart('@'), key, siblings);
                var child = Properties(member.Value, key, depth + 1);
                if (depth == 0 && member.Value.ValueKind == JsonValueKind.Object)
                    _objects.Add(child);
                members.Add(child);
            }
            return new(name, members.Count == 0 ? FletConstantValue.FromMap([]) : null, null, span, members);
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            if (value.GetArrayLength() == 0)
                throw new FormatException($"Cannot infer a type for empty list '{name}'.");
            string type = Literal(value[0]).Type;
            if (depth <= 1) Emit($"export fun {name}(): List<{type}> {{ List<{type}> values = [");
            int index = 0;
            foreach (var item in value.EnumerateArray())
            {
                var literal = Literal(item);
                if (literal.Type != type)
                    throw new FormatException($"Inconsistent list types for '{name}'.");
                if (depth <= 1) Emit((index++ == 0 ? "" : ", ") + literal.Code);
            }
            if (depth <= 1) Emit("]; return values; }\n");
            return new(name, FletConstantValue.FromList(value.EnumerateArray().Select(Constant)), $"List<{type}>", span);
        }
        if (depth <= 1) Emit($"export const {name} = {Literal(value).Code};\n");
        return new(name, Constant(value), null, span);
    }

    private static FletConstantValue Constant(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => FletConstantValue.FromString(value.GetString()!),
        JsonValueKind.True or JsonValueKind.False => FletConstantValue.FromBoolean(value.GetBoolean()),
        JsonValueKind.Number when value.TryGetInt64(out long n) => FletConstantValue.FromInteger(n),
        JsonValueKind.Number => FletConstantValue.FromFloat(value.GetDouble()),
        _ => throw new FormatException("Expected a scalar value.")
    };

    private void Rows(JsonElement rows, bool requireId)
    {
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() == 0 || rows[0].ValueKind != JsonValueKind.Object)
            throw new FormatException("Expected a nonempty array of rows.");
        var fields = rows[0].EnumerateObject().ToArray();
        if (fields.Length is 0 or > 128)
            throw new FormatException("Expected 1 to 128 dataset columns.");
        string[] types = fields.Select(f => Literal(f.Value).Type).ToArray();
        int id = Array.FindIndex(fields, p => p.Name == "id");
        if (requireId || id >= 0)
            StandardDatasetModule.ById(rows);
        HashSet<string> columns = new(StringComparer.Ordinal);
        Emit("export record Row { ");
        for (int i = 0; i < fields.Length; i++)
        {
            Locate(fields[i].Name, fields[i].Name, columns);
            Emit((i == 0 ? "" : ", ") + fields[i].Name + ": " + types[i]);
        }
        _location = _tokens.FirstOrDefault()?.Span ?? default;
        Emit(" }\nexport fun all(): List<Row> {\n    List<Row> rows = [\n");
        int index = 0;
        foreach (var row in rows.EnumerateArray())
        {
            index++;
            if (row.ValueKind != JsonValueKind.Object || row.EnumerateObject().Count() != fields.Length)
                throw new FormatException($"Inconsistent fields in row {index}.");
            Emit((index == 1 ? "" : ",\n") + "        Row(");
            for (int i = 0; i < fields.Length; i++)
            {
                string name = fields[i].Name;
                if (!row.TryGetProperty(name, out var item))
                    throw new FormatException($"Missing column '{name}' in row {index}.");
                var literal = Literal(item);
                if (literal.Type != types[i])
                    throw new FormatException($"Expected {types[i]} in row {index}, column '{name}'.");
                Emit((i == 0 ? "" : ", ") + name + ": " + literal.Code);
            }
            Emit(")");
        }
        Emit("\n    ];\n    return rows;\n}\n");
        if (id >= 0)
        {
            Emit($"export fun byId(key: {types[id]}): Row? {{\n    for (row in all()) {{ if (row.id == key) {{ return row; }} }}\n    return null;\n}}\n");
        }
    }

    private static (string Type, string Code) Literal(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => ("String", FletMarkupFacts.QuoteFroglet(value.GetString()!)),
        JsonValueKind.True or JsonValueKind.False => ("Bool", value.GetRawText()),
        JsonValueKind.Number when value.TryGetInt64(out long n) => ("Int", n.ToString(CultureInfo.InvariantCulture)),
        JsonValueKind.Number when value.GetRawText().IndexOfAny(['.', 'E', 'e']) >= 0 && double.IsFinite(value.GetDouble())
            => ("Float", value.GetRawText()),
        _ => throw new FormatException("Expected a finite Float, Int, Bool or String.")
    };
}
