using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Tomlyn;
using Tomlyn.Model;
using YamlDotNet.Serialization;

namespace Froglet.StandardLibrary.Data;

internal static partial class DataFormats
{
    internal static string Write(string format, JsonElement value) => format switch
    {
        "csv" => WriteCsv(value),
        "dotenv" => WriteDotEnv(value),
        "ini" => WriteIni(value),
        "yaml" => new SerializerBuilder().WithQuotingNecessaryStrings().Build().Serialize(Model(value)),
        "toml" => TomlSerializer.Serialize((TomlTable)Toml(value)),
        "kdl" => WriteKdl(value),
        "xml" => WriteXml(value.EnumerateObject().Single()).ToString(),
        _ => throw new FormatException($"Unknown data format '{format}'.")
    };

    private static object Toml(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            TomlTable table = new();
            foreach (var member in value.EnumerateObject())
                table.Add(member.Name, Toml(member.Value));
            return table;
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            TomlArray array = new();
            foreach (var item in value.EnumerateArray())
                array.Add(Toml(item));
            return array;
        }
        return Model(value) ?? throw new FormatException("TOML cannot encode null.");
    }

    private static object? Model(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().ToDictionary(p => p.Name, p => Model(p.Value)),
        JsonValueKind.Array => value.EnumerateArray().Select(Model).ToList(),
        JsonValueKind.Number => value.TryGetInt64(out long n) ? (object)n : value.GetDouble(),
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Null => null,
        _ => value.GetBoolean()
    };

    private static string Field(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
        _ => throw new FormatException("Expected a string, number or boolean.")
    };

    private static string WriteCsv(JsonElement rows)
    {
        static string Escape(string value) => value.IndexOfAny([',', '"', '\r', '\n']) < 0
            ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
        string[] fields = rows[0].EnumerateObject().Select(p => p.Name).ToArray();
        StringBuilder text = new(string.Join(",", fields.Select(Escape)));
        foreach (var row in rows.EnumerateArray())
        {
            if (row.EnumerateObject().Count() != fields.Length)
                throw new FormatException("Inconsistent CSV fields.");
            text.Append('\n').AppendJoin(",", fields.Select(key => Escape(Field(row.GetProperty(key)))));
        }
        return text.ToString();
    }

    private static string WriteIni(JsonElement root)
    {
        StringBuilder text = new();
        foreach (var p in root.EnumerateObject().OrderBy(p => p.Value.ValueKind == JsonValueKind.Object))
        {
            if (p.Value.ValueKind == JsonValueKind.Object)
            {
                text.Append('[').Append(Clean(p.Name)).AppendLine("]");
                foreach (var child in p.Value.EnumerateObject())
                    Emit(child);
            }
            else
                Emit(p);
        }
        return text.ToString();

        void Emit(JsonProperty p)
        {
            string key = Clean(p.Name);
            if (key.Length == 0 || key[0] is ';' or '#' or '[' || key.Contains('='))
                throw new FormatException("Invalid INI key.");
            text.Append(key).Append('=').AppendLine(Clean(Field(p.Value)));
        }

        static string Clean(string s) => s.Trim() != s || s.Contains('\n') || s.Contains('\r')
            ? throw new FormatException("INI strings cannot contain line breaks or outer whitespace.") : s;
    }

    private static XElement WriteXml(JsonProperty root)
    {
        return Element(root.Name, root.Value);

        static XElement Element(string name, JsonElement value)
        {
            XElement result = new(name);
            if (value.ValueKind != JsonValueKind.Object)
                return new XElement(name, Field(value));
            foreach (var p in value.EnumerateObject().OrderBy(p => !p.Name.StartsWith('@')))
            {
                if (p.Name.StartsWith('@'))
                    result.Add(new XAttribute(p.Name[1..], Field(p.Value)));
                else if (p.Name == "#text")
                    result.Add(Field(p.Value));
                else if (p.Value.ValueKind == JsonValueKind.Array)
                    foreach (var item in p.Value.EnumerateArray())
                        result.Add(Element(p.Name, item));
                else
                    result.Add(Element(p.Name, p.Value));
            }
            return result;
        }
    }

    private static string WriteKdl(JsonElement root)
    {
        StringBuilder text = new();
        Emit(root);
        return text.ToString();

        void Emit(JsonElement node)
        {
            foreach (var p in node.EnumerateObject())
            {
                if (p.Name == "$args")
                    continue;
                text.Append(Quote(p.Name));
                if (p.Value.ValueKind == JsonValueKind.Object)
                {
                    if (p.Value.TryGetProperty("$args", out var args))
                        foreach (var arg in args.EnumerateArray())
                            Argument(arg);
                    text.AppendLine(" {");
                    Emit(p.Value);
                    text.Append('}');
                }
                else if (p.Value.ValueKind == JsonValueKind.Array)
                    foreach (var arg in p.Value.EnumerateArray())
                        Argument(arg);
                else
                    Argument(p.Value);
                text.AppendLine();
            }
        }

        void Argument(JsonElement value) => text.Append(' ').Append(value.ValueKind switch
        {
            JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null => "#" + value.GetRawText(),
            JsonValueKind.String => Quote(Field(value)),
            JsonValueKind.Number => Field(value),
            _ => throw new FormatException("KDL arguments must be scalar.")
        });

        static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t") + "\"";
    }
}
