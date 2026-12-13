using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using KdlSharp;
using Tomlyn;
using Tomlyn.Model;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using Table = System.Collections.Generic.Dictionary<string, object?>;

namespace Froglet.StandardLibrary.Data;

/// <summary>The compiler and VM share these data-only readers. No object constructors, includes or tag resolvers.</summary>
internal static partial class DataFormats
{
    private static readonly JsonSerializerOptions StrictJson = new() { AllowDuplicateProperties = false };

    internal static readonly IReadOnlyList<string> Languages = Array.AsReadOnly(new[]
    {
        "interop.csv", "interop.dataset", "interop.env", "interop.ini", "interop.json",
        "interop.kdl", "interop.toml", "interop.xml", "interop.yaml"
    });

    internal static bool IsLanguage(string name) => Languages.Contains(name, StringComparer.Ordinal);

    internal static JsonElement Read(string format, string text)
    {
        if (text.Length > 4_194_304)
            throw new FormatException("Data input exceeds four million characters.");
        object? value = format switch
        {
            "json" or "dataset" => JsonSerializer.Deserialize<JsonElement>(text, StrictJson),
            "csv" => Csv(text),
            "env" or "dotenv" => DotEnv(text),
            "ini" => Ini(text),
            "xml" => Xml(text),
            "yaml" => Yaml(text),
            "toml" => TomlSerializer.Deserialize<TomlTable>(text),
            "kdl" => Kdl(text),
            _ => throw new FormatException($"Unknown data format '{format}'.")
        };
        return value is JsonElement json ? json : JsonSerializer.SerializeToElement(value);
    }

    private static object? Scalar(string text)
    {
        if (text is "true" or "false")
            return text == "true";
        if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer)
            && integer.ToString(CultureInfo.InvariantCulture) == text)
            return integer;
        if (text.IndexOfAny(['.', 'e', 'E']) >= 0
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
            return number;
        return text;
    }

    private static Table Ini(string text)
    {
        Table root = new(), current = root;
        using StringReader reader = new(text);
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
                continue;
            if (line is ['[', .., ']'] && line[1..^1].Trim() is { Length: > 0 } section)
                root.Add(section, current = new());
            else if (line.IndexOf('=') is int equals && equals > 0)
                current.Add(line[..equals].Trim(), Scalar(line[(equals + 1)..].Trim()));
            else
                throw new FormatException("Expected an INI section or key=value.");
        }
        return root;
    }

    private static object? Yaml(string text)
    {
        Parser parser = new(new StringReader(text));
        parser.Consume<StreamStart>();
        parser.Consume<DocumentStart>();
        object? result = ReadNode(0);
        parser.Consume<DocumentEnd>();
        parser.Consume<StreamEnd>();
        return result;

        object? ReadNode(int depth)
        {
            if (depth > 60 || parser.Current is not NodeEvent node || !node.Tag.IsEmpty || !node.Anchor.IsEmpty)
                throw new FormatException("Expected plain YAML data, at most 60 levels deep, without tags, anchors or aliases.");
            if (parser.TryConsume<Scalar>(out var scalar))
                return scalar.Style != ScalarStyle.Plain ? scalar.Value
                    : scalar.Value is "null" or "~" or "" ? null : Scalar(scalar.Value);
            if (parser.TryConsume<SequenceStart>(out _))
            {
                List<object?> items = [];
                while (!parser.TryConsume<SequenceEnd>(out _))
                    items.Add(ReadNode(depth + 1));
                return items;
            }
            parser.Consume<MappingStart>();
            Table table = new();
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var key = parser.Consume<Scalar>();
                if (!key.Tag.IsEmpty || !key.Anchor.IsEmpty)
                    throw new FormatException("Tagged or anchored YAML keys are unsupported.");
                table.Add(key.Value, ReadNode(depth + 1));
            }
            return table;
        }
    }

    private static Table Xml(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        XElement root = XElement.Load(reader);
        return new() { [root.Name.ToString()] = Element(root, 0) };

        static object? Element(XElement node, int depth)
        {
            if (depth > 60)
                throw new FormatException("XML nesting exceeds 60 levels.");
            if (!node.HasAttributes && !node.HasElements)
                return Scalar(node.Value);
            Table table = new();
            foreach (var attribute in node.Attributes())
                table.Add("@" + attribute.Name, Scalar(attribute.Value));
            if (!node.HasElements)
                table.Add("#text", Scalar(node.Value));
            else if (node.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
                throw new FormatException("Mixed XML content is unsupported.");
            foreach (var group in node.Elements().GroupBy(child => child.Name))
            {
                var children = group.Select(child => Element(child, depth + 1)).ToArray();
                table.Add(group.Key.ToString(), children.Length == 1 ? children[0] : children);
            }
            return table;
        }
    }

    private static Table Kdl(string text)
    {
        // Bound recursive descent before entering the external reader, even for malformed input.
        if (text.Count(c => c == '{') > 128 || text.Split("/*").Length > 129)
            throw new FormatException("Too many KDL blocks or comments.");
        return Nodes(KdlDocument.Parse(text).Nodes);

        static Table Nodes(IEnumerable<KdlNode> nodes)
        {
            Table result = new();
            foreach (KdlNode node in nodes)
            {
                Table fields = Nodes(node.Children);
                foreach (var property in node.Properties)
                    fields.Add(property.Key, Value(property.Value));
                var args = node.Arguments.Select(Value).ToArray();
                if (args.Length != 0 && fields.Count != 0)
                    fields.Add("$args", args);
                result.Add(node.Name, fields.Count > 0 ? fields : args.Length == 1 ? args[0] : args);
            }
            return result;
        }

        static object? Value(KdlValue value) => value.ValueType switch
        {
            KdlValueType.String => value.AsString(),
            KdlValueType.Boolean => value.AsBoolean(),
            KdlValueType.Number => value.AsNumber(),
            _ => null
        };
    }

    private static List<Table> Csv(string text)
    {
        List<Table> rows = [];
        string[]? header = null;
        int offset = 0;
        while (offset < text.Length)
        {
            List<string> cells = [];
            while (true)
            {
                int start = offset;
                if (offset < text.Length && text[offset] == '"')
                {
                    offset++;
                    while (true)
                    {
                        offset = text.IndexOf('"', offset);
                        if (offset < 0)
                            throw new FormatException("Unclosed CSV quote.");
                        offset++;
                        if (offset >= text.Length || text[offset] != '"')
                            break;
                        offset++;
                    }
                    cells.Add(text[(start + 1)..(offset - 1)].Replace("\"\"", "\""));
                }
                else
                {
                    while (offset < text.Length && text[offset] is not (',' or '\r' or '\n' or '"'))
                        offset++;
                    cells.Add(text[start..offset]);
                }
                if (offset >= text.Length)
                    break;
                char separator = text[offset++];
                if (separator == ',')
                    continue;
                if (separator is not ('\r' or '\n'))
                    throw new FormatException("Unexpected character in CSV field.");
                if (separator == '\r' && offset < text.Length && text[offset] == '\n')
                    offset++;
                break;
            }
            if (header is null)
            {
                if (cells.Any(string.IsNullOrWhiteSpace) || cells.Distinct().Count() != cells.Count)
                    throw new FormatException("CSV headers must be nonempty and unique.");
                header = cells.ToArray();
                continue;
            }
            if (cells.Count != header.Length)
                throw new FormatException($"Wrong number of fields in CSV row {rows.Count + 2}.");
            Table row = new();
            for (int i = 0; i < cells.Count; i++)
                row.Add(header[i], Scalar(cells[i]));
            rows.Add(row);
        }
        if (header is null)
            throw new FormatException("Missing CSV header.");
        return rows;
    }
}
