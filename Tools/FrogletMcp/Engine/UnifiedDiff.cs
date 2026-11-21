using System.Text;

namespace Froglet.LanguageServer.Mcp.Engine;

/// <summary>A unified diff between two versions of a file, with three lines of context: what frog_fix previews.</summary>
internal static class UnifiedDiff
{
    private const int Context = 3;

    /// <summary>Past this many line pairs the middle is shown as one replacement instead of being aligned.</summary>
    private const long AlignmentLimit = 4_000_000;

    public static string Create(string path, string before, string after)
    {
        if (before == after)
            return "";
        string[] oldLines = Split(before);
        string[] newLines = Split(after);

        int prefix = 0;
        while (prefix < oldLines.Length && prefix < newLines.Length && oldLines[prefix] == newLines[prefix])
            prefix++;
        int suffix = 0;
        while (suffix < oldLines.Length - prefix && suffix < newLines.Length - prefix &&
               oldLines[^(suffix + 1)] == newLines[^(suffix + 1)])
        {
            suffix++;
        }

        // The script of the whole file: unchanged lines around an aligned middle.
        List<(char Kind, string Text)> script = [];
        for (int index = 0; index < prefix; index++)
            script.Add((' ', oldLines[index]));
        script.AddRange(Align(oldLines[prefix..^suffix], newLines[prefix..^suffix]));
        for (int index = oldLines.Length - suffix; index < oldLines.Length; index++)
            script.Add((' ', oldLines[index]));

        StringBuilder diff = new();
        diff.Append("--- a/").Append(Path.GetFileName(path)).Append('\n');
        diff.Append("+++ b/").Append(Path.GetFileName(path)).Append('\n');

        int position = 0;
        int oldLine = 1;
        int newLine = 1;
        while (position < script.Count)
        {
            int change = script.FindIndex(position, entry => entry.Kind != ' ');
            if (change < 0)
                break;
            int start = Math.Max(position, change - Context);
            for (int skipped = position; skipped < start; skipped++)
            {
                oldLine++;
                newLine++;
            }

            // Extend the hunk while the next change is within twice the context.
            int end = change;
            while (true)
            {
                while (end < script.Count && script[end].Kind != ' ')
                    end++;
                int next = script.FindIndex(end, entry => entry.Kind != ' ');
                if (next < 0 || next - end > 2 * Context)
                    break;
                end = next;
            }
            int stop = Math.Min(script.Count, end + Context);

            List<(char Kind, string Text)> hunk = script.GetRange(start, stop - start);
            int oldCount = hunk.Count(entry => entry.Kind != '+');
            int newCount = hunk.Count(entry => entry.Kind != '-');
            diff.Append($"@@ -{(oldCount == 0 ? oldLine - 1 : oldLine)},{oldCount} +{(newCount == 0 ? newLine - 1 : newLine)},{newCount} @@\n");
            foreach ((char kind, string text) in hunk)
                diff.Append(kind).Append(text).Append('\n');

            oldLine += oldCount;
            newLine += newCount;
            position = stop;
        }
        return diff.ToString();
    }

    private static string[] Split(string text)
    {
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.EndsWith('\n'))
            normalized = normalized[..^1];
        return normalized.Length == 0 ? [] : normalized.Split('\n');
    }

    /// <summary>Removed and added lines of the middle, aligned on their longest common subsequence.</summary>
    private static IEnumerable<(char Kind, string Text)> Align(string[] removed, string[] added)
    {
        if ((long)removed.Length * added.Length > AlignmentLimit)
            return removed.Select(line => ('-', line)).Concat(added.Select(line => ('+', line))).ToArray();

        int[,] common = new int[removed.Length + 1, added.Length + 1];
        for (int i = removed.Length - 1; i >= 0; i--)
        for (int j = added.Length - 1; j >= 0; j--)
            common[i, j] = removed[i] == added[j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);

        List<(char, string)> script = [];
        int a = 0;
        int b = 0;
        while (a < removed.Length && b < added.Length)
        {
            if (removed[a] == added[b])
            {
                script.Add((' ', removed[a]));
                a++;
                b++;
            }
            else if (common[a + 1, b] >= common[a, b + 1])
            {
                script.Add(('-', removed[a++]));
            }
            else
            {
                script.Add(('+', added[b++]));
            }
        }
        while (a < removed.Length)
            script.Add(('-', removed[a++]));
        while (b < added.Length)
            script.Add(('+', added[b++]));
        return script;
    }
}
