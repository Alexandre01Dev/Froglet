namespace Froglet.Evals;

/// <summary>Finds the file a model wrote inside its reply.</summary>
public static class CodeExtraction
{
    /// <summary>
    /// The code of a reply: the last fenced block whose language is one of <paramref name="fences"/>, else the
    /// last fenced block of any language, else — when the reply has no fence at all — the reply itself. The last
    /// block wins because a model that corrects itself writes the corrected file last. Null when nothing is left.
    /// </summary>
    /// <example>
    /// <code>
    /// string? code = CodeExtraction.Extract("Here it is:\n```froglet\nprint(1)\n```", ["froglet", "flet"]);
    /// // code == "print(1)\n"
    /// </code>
    /// </example>
    public static string? Extract(string reply, IReadOnlyList<string> fences)
    {
        string text = reply.Replace("\r\n", "\n").Replace('\r', '\n');
        string? preferred = null;
        string? any = null;
        bool sawFence = false;

        string[] lines = text.Split('\n');
        int index = 0;
        while (index < lines.Length)
        {
            string line = lines[index].TrimStart();
            if (!line.StartsWith("```", StringComparison.Ordinal))
            {
                index++;
                continue;
            }

            sawFence = true;
            int ticks = line.TakeWhile(character => character == '`').Count();
            string language = line[ticks..].Trim();
            int end = index + 1;
            while (end < lines.Length && !IsClosing(lines[end], ticks))
                end++;
            // An unclosed fence still holds the file: the reply was cut, or the model forgot the last line.
            string body = string.Join('\n', lines[(index + 1)..Math.Min(end, lines.Length)]);
            if (!string.IsNullOrWhiteSpace(body))
            {
                body = body.TrimEnd('\n') + "\n";
                any = body;
                if (fences.Any(fence => string.Equals(fence, language, StringComparison.OrdinalIgnoreCase)))
                    preferred = body;
            }
            index = end + 1;
        }

        if (preferred is not null)
            return preferred;
        if (any is not null)
            return any;
        if (sawFence || string.IsNullOrWhiteSpace(text))
            return null;
        return text.Trim('\n') + "\n";
    }

    private static bool IsClosing(string line, int ticks)
    {
        string trimmed = line.Trim();
        return trimmed.Length >= ticks && trimmed.All(character => character == '`');
    }
}
