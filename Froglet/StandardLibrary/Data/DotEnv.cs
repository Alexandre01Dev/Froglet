using System.Text;
using System.Text.Json;

namespace Froglet.StandardLibrary.Data;

internal static partial class DataFormats
{
    // Parse text only. Never expand process variables, run a command, or include input values in errors.
    private static Dictionary<string, string> DotEnv(string text)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        using var lines = new StringReader(text);
        int number = 0;
        while (lines.ReadLine() is { } line)
        {
            number++;
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;
            if (line.StartsWith("export ", StringComparison.Ordinal) || line.StartsWith("export\t", StringComparison.Ordinal))
                line = line[6..].TrimStart();
            int equals = line.IndexOf('=');
            if (equals < 1 || !EnvName(line[..equals].TrimEnd()))
                throw new FormatException($"Expected NAME=value on line {number}.");
            string name = line[..equals].TrimEnd();
            string raw = line[(equals + 1)..].TrimStart();
            string value;
            if (raw.Length > 0 && raw[0] is '"' or '\'')
            {
                int end = 1;
                while (end < raw.Length && raw[end] != raw[0])
                {
                    if (raw[0] == '"' && raw[end] == '\\')
                        end++;
                    end++;
                }
                if (end >= raw.Length || raw[(end + 1)..].TrimStart() is { Length: > 0 } tail && tail[0] != '#')
                    throw new FormatException($"Invalid quoted value on line {number}.");
                try
                {
                    value = raw[0] == '\'' ? raw[1..end] : JsonSerializer.Deserialize<string>(raw[..(end + 1)])!;
                }
                catch (JsonException)
                {
                    throw new FormatException($"Invalid escape on line {number}.");
                }
            }
            else
            {
                int comment = raw.IndexOf('#');
                value = comment < 0 ? raw : raw[..comment].TrimEnd();
            }
            if (!values.TryAdd(name, value))
                throw new FormatException($"Duplicate variable on line {number}.");
        }
        return values;
    }

    private static bool EnvName(string name) =>
        name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static string WriteDotEnv(JsonElement value)
    {
        StringBuilder text = new();
        foreach (var p in value.EnumerateObject())
        {
            if (!EnvName(p.Name))
                throw new FormatException("Invalid variable name.");
            text.Append(p.Name).Append('=').AppendLine(JsonSerializer.Serialize(Field(p.Value)));
        }
        return text.ToString();
    }
}
