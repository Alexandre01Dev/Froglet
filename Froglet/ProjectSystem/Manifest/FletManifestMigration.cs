using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>The outcome of <see cref="FletManifestMigration.Migrate"/>.</summary>
public sealed class FletManifestMigrationResult
{
    internal FletManifestMigrationResult(string? text, bool changed, IReadOnlyList<Diagnostic> diagnostics, string? error)
    {
        Text = text;
        Changed = changed;
        Diagnostics = diagnostics;
        Error = error;
    }

    /// <summary>The project block, or the unchanged text when the file was already one; null on failure.</summary>
    public string? Text { get; }

    /// <summary>Whether <see cref="Text"/> differs from the input.</summary>
    public bool Changed { get; }

    /// <summary>Why the file could not be converted: its own errors.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>A sentence saying why nothing was converted, or null.</summary>
    public string? Error { get; }

    public bool IsSuccess => Text is not null;
}

/// <summary>
/// Converts a manifest from the line format to the project block (Docs/MANIFEST.md §6), keeping every comment and
/// blank line, and proves the conversion: the new text must give the same manifest as the old one.
/// </summary>
public static partial class FletManifestMigration
{
    public const string LineFormatCode = "FLET1523";

    /// <summary>The last day the line format is read without error (Docs/MANIFEST.md §5, QUESTIONS-OUVERTES Q23).</summary>
    public static DateOnly EndOfSupport { get; } = new(2027, 3, 31);

    private const string Indent = "    ";

    /// <summary>
    /// The warning tools show for a manifest of the old kind — written in the line format, or named
    /// <see cref="FletProjectManifest.LegacyFileName"/>, or both — at its first directive (its <c>project</c> keyword for
    /// a block); null for a <see cref="FletProjectManifest.DefaultFileName"/> holding a project block or nothing yet
    /// (<see cref="FletManifestSyntax.IsEmpty"/>). A legacy file whose folder also holds a
    /// <see cref="FletProjectManifest.DefaultFileName"/> is not read at all, and the warning says so (only for a rooted
    /// <paramref name="filePath"/>: a relative one names no folder to look in).
    /// </summary>
    public static Diagnostic? LegacyWarning(string text, string filePath)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(filePath);
        bool empty = FletManifestSyntax.IsEmpty(text);
        bool lines = !empty && !FletManifestSyntax.IsBlock(text);
        bool legacyName = FletProjectManifest.IsLegacyFileName(filePath);
        if (!lines && !legacyName)
            return null;

        SourceText source = SourceText.From(text, filePath);
        // An empty file has nothing to underline: the warning goes at its start.
        TextSpan span = new(0, 0);
        if (lines)
        {
            foreach (OldLine line in SplitLines(text))
            {
                if (line.Words is { Count: > 0 } words)
                {
                    span = TextSpan.FromBounds(words[0].Span.Start, words[^1].Span.End);
                    break;
                }
            }
        }
        else if (!empty)
        {
            // The keyword IsBlock found, after the blanks and comments: not a "project" written in a comment.
            span = new TextSpan(FletManifestSyntax.SkipBlanksAndComments(text, 0), "project".Length);
        }

        string name = Path.GetFileName(filePath);
        string until = EndOfSupport.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string message = (lines, legacyName) switch
        {
            (_, true) when IsShadowed(filePath) =>
                $"{name} is not read: the {FletProjectManifest.DefaultFileName} beside it is the project's manifest. " +
                $"Delete {name} once {FletProjectManifest.DefaultFileName} says all it says.",
            (true, true) =>
                $"{name} is the old manifest: its name and its line format are read until {until}. 'frog migrate' " +
                $"converts it to the project block in {FletProjectManifest.DefaultFileName} (Docs/MANIFEST.md).",
            (true, false) =>
                $"{name} is written in the line format, which is read until {until}. Convert it to the project block " +
                "with 'frog migrate' (Docs/MANIFEST.md).",
            _ =>
                $"{name} is the manifest's old name, read until {until}. Rename it " +
                $"{FletProjectManifest.DefaultFileName} ('frog migrate' does it).",
        };
        return new Diagnostic(LineFormatCode, message, filePath, span, source.GetPosition(span.Start))
        {
            Severity = FletDiagnosticSeverity.Warning
        };
    }

    /// <summary>
    /// Whether the legacy manifest at <paramref name="filePath"/> has a <see cref="FletProjectManifest.DefaultFileName"/>
    /// beside it, which discovery takes instead (<see cref="FletProjectManifest.FindIn"/>).
    /// </summary>
    public static bool IsShadowed(string filePath)
    {
        ArgumentNullException.ThrowIfNull(filePath);
        return FletProjectManifest.IsLegacyFileName(filePath) &&
               Path.IsPathRooted(filePath) &&
               Path.GetDirectoryName(filePath) is { Length: > 0 } folder &&
               File.Exists(Path.Combine(folder, FletProjectManifest.DefaultFileName));
    }

    /// <summary>
    /// Converts <paramref name="text"/>. A project block is returned unchanged, and so is a text of blanks and comments
    /// only, which the loader reads as an empty block (<see cref="FletManifestSyntax.IsEmpty"/>): there is nothing in it
    /// to convert, and its comments may be of either format.
    /// </summary>
    public static FletManifestMigrationResult Migrate(string text, string filePath = FletProjectManifest.DefaultFileName)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (FletManifestSyntax.IsBlock(text) || FletManifestSyntax.IsEmpty(text))
            return new FletManifestMigrationResult(text, false, [], null);

        List<OldLine> lines = SplitLines(text);
        RecordingProvider[] hosts = HostKeywords(lines).Select(keyword => new RecordingProvider(keyword)).ToArray();
        FletProjectManifestResult before = FletProjectManifestLoader.Parse(text, filePath, hosts);
        if (!before.IsSuccess)
        {
            return new FletManifestMigrationResult(null, false, before.Diagnostics,
                "The manifest has errors; fix them, then migrate it.");
        }
        string[] hostBefore = hosts.Select(host => host.Recorded()).ToArray();

        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string converted = Render(lines, newline);

        RecordingProvider[] hostsAfter = hosts.Select(host => new RecordingProvider(host.Keyword)).ToArray();
        FletProjectManifestResult after = FletProjectManifestLoader.Parse(converted, filePath, hostsAfter);
        if (!after.IsSuccess)
        {
            return new FletManifestMigrationResult(null, false, after.Diagnostics,
                "The converted manifest does not read back; nothing was written. This is a bug of frog migrate.");
        }
        string expected = Fingerprint(before.Manifest!) + string.Join("\n", hostBefore);
        string actual = Fingerprint(after.Manifest!) + string.Join("\n", hostsAfter.Select(host => host.Recorded()));
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            return new FletManifestMigrationResult(null, false, [],
                "The converted manifest does not say the same as the original; nothing was written. This is a bug " +
                $"of frog migrate.\n--- before\n{expected}\n--- after\n{actual}");
        }
        return new FletManifestMigrationResult(converted, !string.Equals(converted, text, StringComparison.Ordinal), [], null);
    }

    private static IEnumerable<string> HostKeywords(IEnumerable<OldLine> lines) =>
        lines.Where(line => line.Words is { Count: > 0 })
            .Select(line => line.Words![0].Text)
            .Where(FletProjectManifestLoader.IsClaimableKeyword)
            .Distinct(StringComparer.Ordinal);

    // ---------------------------------------------------------------- reading the line format

    /// <summary>One line of the line format: its words (null for a blank or comment line), its comment.</summary>
    private sealed record OldLine(IReadOnlyList<FletManifestWord>? Words, string? Comment, string Rest)
    {
        public string Keyword => Words![0].Text;
    }

    private static List<OldLine> SplitLines(string text)
    {
        List<OldLine> lines = [];
        // A byte order mark is not part of the first word, as for the loader. An empty text has no line, not one blank
        // line that would open the converted block.
        int lineStart = text.StartsWith('﻿') ? 1 : 0;
        if (lineStart == text.Length)
            return lines;
        while (lineStart <= text.Length)
        {
            int lineEnd = text.IndexOfAny(['\r', '\n'], lineStart);
            if (lineEnd < 0)
                lineEnd = text.Length;
            lines.Add(ReadLine(text.Substring(lineStart, lineEnd - lineStart), lineStart));
            if (lineEnd == text.Length)
                break;
            lineStart = lineEnd + 1;
            if (text[lineEnd] == '\r' && lineStart < text.Length && text[lineStart] == '\n')
                lineStart++;
        }
        // The text's last newline makes no line of its own.
        if (lines.Count > 1 && lines[^1].Words is null && lines[^1].Comment is null && text.EndsWith('\n'))
            lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>As the loader splits a line: platform lines know quoted words, the others end at '#'.</summary>
    private static OldLine ReadLine(string line, int offset)
    {
        string first = FirstWord(line);
        bool quoted = FletProjectPlatformsReader.Keywords.Contains(first);
        List<FletManifestWord> words = [];
        string? comment = null;
        int index = 0;
        while (index < line.Length)
        {
            while (index < line.Length && char.IsWhiteSpace(line[index]))
                index++;
            if (index >= line.Length)
                break;
            if (line[index] == '#')
            {
                comment = line[(index + 1)..];
                break;
            }
            int start = index;
            if (quoted && line[index] == '"')
            {
                StringBuilder value = new();
                index++;
                while (index < line.Length)
                {
                    if (line[index] == '\\' && index + 1 < line.Length && line[index + 1] is '"' or '\\')
                    {
                        value.Append(line[index + 1]);
                        index += 2;
                        continue;
                    }
                    if (line[index] == '"')
                    {
                        index++;
                        break;
                    }
                    value.Append(line[index++]);
                }
                words.Add(new FletManifestWord(value.ToString(), new TextSpan(offset + start, index - start), true));
                continue;
            }
            while (index < line.Length && !char.IsWhiteSpace(line[index]) && line[index] != '#')
                index++;
            words.Add(new FletManifestWord(line[start..index], new TextSpan(offset + start, index - start), false));
        }

        if (words.Count > 0 && words[^1] is { Quoted: false } last && last.Text.EndsWith(';'))
        {
            if (last.Text.Length == 1)
                words.RemoveAt(words.Count - 1);
            else
                words[^1] = last with { Text = last.Text[..^1] };
        }
        if (words.Count == 0)
            return new OldLine(null, comment, "");

        string content = comment is null ? line : line[..line.IndexOf('#', StringComparison.Ordinal)];
        string declaration = content.Trim();
        if (declaration.EndsWith(';'))
            declaration = declaration[..^1].TrimEnd();
        string rest = declaration.Length >= words[0].Text.Length ? declaration[words[0].Text.Length..].Trim() : "";
        return new OldLine(words, comment, rest);
    }

    private static string FirstWord(string line)
    {
        int start = 0;
        while (start < line.Length && char.IsWhiteSpace(line[start]))
            start++;
        int end = start;
        while (end < line.Length && !char.IsWhiteSpace(line[end]) && line[end] is not '#' and not ';')
            end++;
        return line[start..end];
    }

    // ---------------------------------------------------------------- writing the block

    /// <summary>A line of the output: a property (aligned with its neighbours), any other text, or a blank.</summary>
    private sealed record OutLine(int Depth, string? Key, string Text, string? Comment)
    {
        public static OutLine Blank { get; } = new(0, null, "", null);
    }

    private static string Render(List<OldLine> lines, string newline)
    {
        List<OutLine> output = [];
        int first = lines.FindIndex(line => line.Words is not null);
        if (first < 0)
            first = lines.Count;
        for (int index = 0; index < first; index++)
            output.Add(Raw(lines[index], 0));

        int nameIndex = lines.FindIndex(line => line.Words is not null && line.Keyword == "name");
        string header = nameIndex >= 0 && lines[nameIndex].Words!.Count > 1
            ? $"project {Bare(lines[nameIndex].Words![1].Text)} {{"
            : "project {";
        output.Add(new OutLine(0, null, header, nameIndex >= 0 ? lines[nameIndex].Comment : null));

        List<OutLine> body = [];
        int position = first;
        while (position < lines.Count)
        {
            OldLine line = lines[position];
            if (line.Words is null)
            {
                body.Add(Raw(line, 1));
                position++;
                continue;
            }
            if (position == nameIndex)
            {
                position++;
                continue;
            }
            string? group = GroupOf(line);
            if (group is null)
            {
                body.AddRange(Standalone(line));
                position++;
                continue;
            }

            // The members of a group: this line and every line of the same group that follows it with only blank
            // or comment lines in between; those lines move inside the block.
            List<OldLine> members = [line];
            int last = position;
            while (true)
            {
                int next = last + 1;
                while (next < lines.Count && lines[next].Words is null)
                    next++;
                if (next >= lines.Count || next == nameIndex || GroupOf(lines[next]) != group)
                    break;
                for (int between = last + 1; between <= next; between++)
                    members.Add(lines[between]);
                last = next;
            }
            body.AddRange(Group(group, members));
            position = last + 1;
        }

        while (body.Count > 0 && body[^1].Text.Length == 0 && body[^1].Comment is null)
            body.RemoveAt(body.Count - 1);
        output.AddRange(body);
        output.Add(new OutLine(0, null, "}", null));

        return string.Join(newline, Align(output)) + newline;
    }

    private static OutLine Raw(OldLine line, int depth) =>
        line.Comment is null ? OutLine.Blank : new OutLine(depth, null, "//" + line.Comment, null);

    private static string? GroupOf(OldLine line)
    {
        IReadOnlyList<FletManifestWord> words = line.Words!;
        return line.Keyword switch
        {
            "author" => "authors",
            "dependency" => "dependencies",
            "registry" when words.Count == 3 => "registries",
            "tool" => "tools",
            "command" => "commands",
            "sandbox" => "sandbox",
            "feature" => "features",
            "package" => "extensions",
            "native" when words.Count > 2 => "native " + words[1].Text,
            _ when FletAppSettingsSchema.Owners.Contains(line.Keyword, StringComparer.Ordinal) => "settings " + line.Keyword,
            _ => null
        };
    }

    /// <summary>A directive that is not part of a group.</summary>
    private static IEnumerable<OutLine> Standalone(OldLine line)
    {
        IReadOnlyList<FletManifestWord> words = line.Words!;
        string keyword = line.Keyword;
        string? comment = line.Comment;
        switch (keyword)
        {
            case "version" or "froglet" or "description" or "license" or "repository" or "homepage" or "registry" or "sources"
                or "site" or "public":
                yield return new OutLine(1, keyword, Quote(line.Rest), comment);
                yield break;
            case "edition" or FletProjectManifestLoader.AllocatorKeyword or FletProjectManifestLoader.HybridKeyword
                or FletProjectManifestLoader.ParallelKeyword:
                yield return new OutLine(1, keyword, Bare(words[1].Text), comment);
                yield break;
            case "keywords":
                yield return new OutLine(1, keyword, "[" + string.Join(", ", words.Skip(1).Select(word => Quote(word.Text))) + "]",
                    comment);
                yield break;
            case "capabilities" or "platforms":
                yield return new OutLine(1, null, keyword + " " + string.Join(", ", words.Skip(1).Select(word => Bare(word.Text))),
                    comment);
                yield break;
            case "native":
            {
                string library = words[1].Text;
                if (library.Length >= 2 && library[0] == '"' && library[^1] == '"')
                    library = library[1..^1];
                yield return new OutLine(1, null, "native " + Bare(library), comment);
                yield break;
            }
            case "startup":
                yield return words.Count == 3 && words[2].Text == "root"
                    ? new OutLine(1, keyword, Quote(words[1].Text), comment)
                    : new OutLine(1, null,
                        $"startup {{ file = {Quote(words[1].Text)}, {words[2].Text} = {Bare(words[3].Text)} }}", comment);
                yield break;
            case "upstream":
                yield return new OutLine(1, null,
                    $"upstream {{ url = {Quote(words[1].Text)}, version = {Quote(words[2].Text)} }}", comment);
                yield break;
            case "blackbox":
            {
                if (FletProjectManifestLoader.TryParseBlackbox(words.Select(word => word.Text).ToArray()) is not { } setting)
                {
                    yield return new OutLine(1, null,
                        "// ignored by Froglet (FLET1521): " + string.Join(' ', words.Select(word => word.Text)), comment);
                    yield break;
                }
                string text = "blackbox { enabled = " + (setting.Enabled ? "true" : "false");
                if (words.Count == 4)
                {
                    string hitch = words[3].Text.EndsWith("ms", StringComparison.Ordinal) ? words[3].Text[..^2] : words[3].Text;
                    text += ", hitch = " + (SimpleNumber().IsMatch(hitch) ? hitch : Quote(hitch));
                }
                yield return new OutLine(1, null, text + " }", comment);
                yield break;
            }
            default:
                // include, capability, a host's word: a statement, word for word.
                yield return new OutLine(1, null, keyword + Arguments(words.Skip(1)), comment);
                yield break;
        }
    }

    private static string Arguments(IEnumerable<FletManifestWord> words)
    {
        StringBuilder text = new();
        foreach (FletManifestWord word in words)
            text.Append(' ').Append(word.Quoted ? Quote(word.Text) : Word(word.Text));
        return text.ToString();
    }

    /// <summary>The lines of one group, its blank and comment lines included.</summary>
    private static IEnumerable<OutLine> Group(string group, List<OldLine> members)
    {
        int directives = members.Count(member => member.Words is not null);
        if (group is "authors" or "extensions")
        {
            List<OldLine> items = members.Where(member => member.Words is not null).ToList();
            Func<OldLine, string> item = group == "authors"
                ? member => Quote(member.Rest)
                : member => Quote(member.Words![1].Text);
            if (members.Count == 1 && items[0].Comment is null)
            {
                yield return new OutLine(1, group, "[" + item(items[0]) + "]", null);
                yield break;
            }
            if (members.All(member => member.Words is not null && member.Comment is null))
            {
                yield return new OutLine(1, group, "[" + string.Join(", ", items.Select(item)) + "]", null);
                yield break;
            }
            yield return new OutLine(1, null, group + " = [", null);
            foreach (OldLine member in members)
                yield return member.Words is null ? Raw(member, 2) : new OutLine(2, null, item(member) + ",", member.Comment);
            yield return new OutLine(1, null, "]", null);
            yield break;
        }

        string opener;
        Func<OldLine, IEnumerable<OutLine>> children;
        if (group == "dependencies")
        {
            opener = "dependencies";
            children = member => [Dependency(member)];
        }
        else if (group == "registries")
        {
            opener = "registries";
            children = member => [new OutLine(2, Bare(member.Words![1].Text), Quote(member.Words[2].Text), member.Comment)];
        }
        else if (group == "tools")
        {
            opener = group;
            children = member => [new OutLine(2, Bare(member.Words![1].Text),
                Quote(string.Join(' ', member.Words.Skip(2).Select(word => word.Text))), member.Comment)];
        }
        else if (group == "commands")
        {
            opener = "commands";
            children = member => [member.Words!.Count == 4
                ? new OutLine(2, null, $"{Bare(member.Words[1].Text)} {{ function = {Bare(member.Words[2].Text)}, " +
                                       $"description = {Quote(member.Words[3].Text)} }}", member.Comment)
                : new OutLine(2, Bare(member.Words[1].Text), Bare(member.Words[2].Text), member.Comment)];
        }
        else if (group == "sandbox")
        {
            opener = "sandbox";
            children = member => [new OutLine(2, Bare(member.Words![1].Text),
                "[" + string.Join(", ", member.Words.Skip(2).Select(word => word.Quoted ? Quote(word.Text) : Word(word.Text))) + "]",
                member.Comment)];
        }
        else if (group == "features")
        {
            opener = "features";
            children = member => [new OutLine(2, Bare(member.Words![1].Text),
                "[" + string.Join(", ", member.Words.Skip(2).Select(word => Bare(word.Text))) + "]", member.Comment)];
        }
        else if (group.StartsWith("native ", StringComparison.Ordinal))
        {
            opener = "native " + Bare(group["native ".Length..]);
            children = NativeChildren;
        }
        else
        {
            string owner = group["settings ".Length..];
            opener = owner;
            children = member => [Setting(owner, member)];
        }

        if (directives == 1 && members.Count == 1 && members[0].Comment is null)
        {
            List<OutLine> only = children(members[0]).ToList();
            if (only.Count == 1)
            {
                OutLine child = only[0];
                string inner = child.Key is null ? child.Text : $"{child.Key} = {child.Text}";
                yield return new OutLine(1, null, $"{opener} {{ {inner} }}", null);
                yield break;
            }
        }

        yield return new OutLine(1, null, opener + " {", null);
        foreach (OldLine member in members)
        {
            if (member.Words is null)
            {
                yield return Raw(member, 2);
                continue;
            }
            foreach (OutLine child in children(member))
                yield return child;
        }
        yield return new OutLine(1, null, "}", null);
    }

    /// <summary>
    /// One dependency line: <c>dependency json ^1.2</c> → <c>json = "^1.2"</c>; <c>dependency x ^1 registry work</c> →
    /// <c>x { version = "^1", registry = work }</c>; <c>dependency x path ../x</c> → <c>x { path = "../x" }</c>.
    /// </summary>
    private static OutLine Dependency(OldLine member)
    {
        IReadOnlyList<FletManifestWord> words = member.Words!;
        string name = Bare(words[1].Text);
        if (words.Count == 4 && words[2].Text == "path")
            return new OutLine(2, null, $"{name} {{ path = {Quote(words[3].Text)} }}", member.Comment);
        if (words.Count == 5 && words[3].Text == "registry")
            return new OutLine(2, null, $"{name} {{ version = {Quote(words[2].Text)}, registry = {Bare(words[4].Text)} }}", member.Comment);
        return new OutLine(2, name, Quote(string.Join(' ', words.Skip(2).Select(word => word.Text))), member.Comment);
    }

    private static IEnumerable<OutLine> NativeChildren(OldLine member)
    {
        IReadOnlyList<FletManifestWord> words = member.Words!;
        string form = words[2].Text;
        if (form == "cargo")
        {
            yield return new OutLine(2, "cargo", Quote(words[3].Text), member.Comment);
            yield break;
        }
        if (form == "source")
        {
            yield return new OutLine(2, "source", Quote(words[3].Text), member.Comment);
            string[] files = words.Skip(4).Select(word => word.Text).Where(word => !word.StartsWith("-D", StringComparison.Ordinal)).ToArray();
            string[] defines = words.Skip(4).Select(word => word.Text).Where(word => word.StartsWith("-D", StringComparison.Ordinal))
                .Select(word => word[2..]).ToArray();
            if (files.Length > 0)
                yield return new OutLine(2, "files", "[" + string.Join(", ", files.Select(Quote)) + "]", null);
            if (defines.Length > 0)
                yield return new OutLine(2, "defines", "[" + string.Join(", ", defines.Select(Quote)) + "]", null);
            yield break;
        }
        if (words.Count == 5)
        {
            string hash = words[4].Text.StartsWith("sha256:", StringComparison.Ordinal) ? words[4].Text["sha256:".Length..] : words[4].Text;
            yield return new OutLine(2, null,
                $"{Bare(form)} {{ url = {Quote(words[3].Text)}, sha256 = {Quote(hash)} }}", member.Comment);
            yield break;
        }
        yield return new OutLine(2, Bare(form), Quote(words[3].Text), member.Comment);
    }

    private static OutLine Setting(string owner, OldLine member)
    {
        IReadOnlyList<FletManifestWord> words = member.Words!;
        FletSettingKey? schema = FletAppSettingsSchema.Find(owner, words[1].Text);
        List<string> values = words.Skip(2).Select(word =>
            !word.Quoted && schema?.Choices is not null && IsBareName(word.Text) ? word.Text
            : !word.Quoted && Integer().IsMatch(word.Text) ? word.Text
            : Quote(word.Text)).ToList();
        string value = values.Count == 1 ? values[0] : "[" + string.Join(", ", values) + "]";
        return new OutLine(2, Bare(words[1].Text), value, member.Comment);
    }

    /// <summary>Pads the keys of consecutive properties of one depth so that their '=' line up.</summary>
    private static IEnumerable<string> Align(List<OutLine> lines)
    {
        int index = 0;
        while (index < lines.Count)
        {
            if (lines[index].Key is null)
            {
                yield return Write(lines[index], 0);
                index++;
                continue;
            }
            int end = index;
            while (end < lines.Count && lines[end].Key is not null && lines[end].Depth == lines[index].Depth)
                end++;
            int width = lines.Skip(index).Take(end - index).Max(line => line.Key!.Length);
            for (; index < end; index++)
                yield return Write(lines[index], width);
        }
    }

    private static string Write(OutLine line, int width)
    {
        if (line.Text.Length == 0 && line.Key is null)
            return line.Comment is null ? "" : string.Concat(Enumerable.Repeat(Indent, line.Depth)) + "//" + line.Comment;
        string indent = string.Concat(Enumerable.Repeat(Indent, line.Depth));
        string text = line.Key is null ? line.Text : line.Key.PadRight(width) + " = " + line.Text;
        return indent + text + (line.Comment is null ? "" : "  //" + line.Comment);
    }

    // ---------------------------------------------------------------- spelling values

    // Linear patterns: the timeout only bounds what a manifest could make them cost.
    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SimpleNumber();

    [GeneratedRegex(@"^[0-9]+$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Integer();

    /// <summary>Whether <paramref name="text"/> reads back as one name of the block (Docs/MANIFEST.md §2).</summary>
    public static bool IsBareName(string text)
    {
        if (text.Length == 0 || text is "true" or "false")
            return false;
        string[] parts = text.Split('-', '.');
        if (parts[0].Length == 0 || !(char.IsLetter(parts[0][0]) || parts[0][0] == '_'))
            return false;
        foreach (string part in parts)
        {
            if (part.Length == 0 || !part.All(character => char.IsLetterOrDigit(character) || character == '_'))
                return false;
            if (!(char.IsLetter(part[0]) || part[0] == '_') && !part.All(char.IsAsciiDigit))
                return false;
        }
        return true;
    }

    /// <summary>A name as written, or a string when it is not one.</summary>
    private static string Bare(string text) => IsBareName(text) ? text : Quote(text);

    /// <summary>A statement's word: a name, an integer, or a string.</summary>
    private static string Word(string text) => IsBareName(text) || Integer().IsMatch(text) ? text : Quote(text);

    /// <summary>A Froglet string literal holding exactly <paramref name="text"/>.</summary>
    public static string Quote(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder quoted = new("\"");
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            switch (character)
            {
                case '\\':
                    quoted.Append("\\\\");
                    break;
                case '"':
                    quoted.Append("\\\"");
                    break;
                case '\t':
                    quoted.Append("\\t");
                    break;
                case '$' when index + 1 < text.Length && text[index + 1] == '{':
                    quoted.Append("\\$");
                    break;
                default:
                    quoted.Append(character);
                    break;
            }
        }
        return quoted.Append('"').ToString();
    }

    // ---------------------------------------------------------------- proving the conversion

    /// <summary>Everything a manifest says, in order, without positions.</summary>
    internal static string Fingerprint(FletProjectManifest manifest)
    {
        StringBuilder text = new();
        void Line(string name, object? value) => text.Append(name).Append(": ").Append(value).Append('\n');
        string Join<T>(IEnumerable<T> values, Func<T, string> format) => "[" + string.Join(" | ", values.Select(format)) + "]";

        Line("includes", Join(manifest.AutoIncludes, include => include));
        Line("features", Join(manifest.AuthorizedFeatures, feature => $"{feature.Name} {feature.Permissions}"));
        Line("startup", manifest.Startup is { } startup ? $"{startup.FilePath} {startup.Kind} {startup.Target}" : "-");
        Line("packages", Join(manifest.PackageReferences, reference => reference));
        Line("edition", manifest.Edition);
        Line("allocator", manifest.Allocator);
        Line("hybrid", manifest.Hybrid);
        Line("parallel", manifest.ParallelEnabled);
        Line("blackbox", $"{manifest.Blackbox.Enabled} {manifest.Blackbox.HitchMs?.ToString(CultureInfo.InvariantCulture)}");

        FletPackageMetadata package = manifest.Package;
        Line("name", package.Name);
        Line("version", package.Version);
        Line("froglet", package.FrogletVersion);
        Line("description", package.Description);
        Line("license", package.License);
        Line("authors", Join(package.Authors, author => author));
        Line("repository", package.Repository);
        if (package.Homepage is not null) // only when there is one: the fingerprints of manifests without stay as they were
            Line("homepage", package.Homepage);
        Line("keywords", Join(package.Keywords, keyword => keyword));
        Line("registry", package.Registry);
        if (package.Registries.Count > 0) // only when there are: the fingerprints of manifests without any stay as they were
            Line("registries", Join(package.Registries.OrderBy(pair => pair.Key, StringComparer.Ordinal), pair => $"{pair.Key}={pair.Value}"));
        Line("folders", $"{manifest.SourcesFolder} {manifest.SiteFolder} {manifest.PublicFolder}");
        Line("capabilities", $"{package.DeclaresCapabilities} " + Join(package.Capabilities, capability => capability));
        Line("dependencies", Join(package.Dependencies, dependency =>
            $"{dependency.Name} {dependency.Range.Text} {dependency.Git?.Url} {dependency.Git?.Ref}" +
            (dependency.Registry is null ? "" : " registry=" + dependency.Registry) + (dependency.Path is null ? "" : " path=" + dependency.Path)));
        Line("natives", Join(package.NativeLibraryNames, name => name));
        Line("files", Join(package.NativeLibraries, library => $"{library.Name} {library.Platform} {library.Path}"));
        Line("downloads", Join(package.NativeDownloads, download =>
            $"{download.Name} {download.Platform} {download.Url} {download.Sha256}"));
        Line("sources", Join(package.NativeSources, source =>
            $"{source.Name} {source.Kind} {source.Folder} {string.Join(',', source.Files)} {string.Join(',', source.Defines)}"));
        Line("upstreams", Join(package.Upstreams, upstream => $"{upstream.Url} {upstream.Version}"));

        FletProjectPlatforms platforms = manifest.Platforms;
        Line("platforms", platforms.Targeted?.ToString() ?? "-");
        Line("capability", Join(platforms.Capabilities, request =>
            $"{request.Name} reason={request.Reason} options={string.Join(',', request.Options)} " +
            string.Join(',', request.Words.Select(word => word.Text))));
        Line("settings", Join(platforms.Settings, setting => $"{setting.Owner} {setting.Key} {string.Join(',', setting.Words)}"));
        Line("warnings", Join(platforms.Warnings, warning => warning.Code));
        return text.ToString();
    }

    /// <summary>Records what a host word's lines say, to compare them before and after.</summary>
    private sealed class RecordingProvider(string keyword) : IFletManifestDirectiveProvider
    {
        private readonly List<string> _lines = [];

        public string Keyword { get; } = keyword;

        public FletManifestDirectiveResult Parse(FletManifestDirectiveContext context, IReadOnlyList<FletManifestDirective> directives)
        {
            foreach (FletManifestDirective directive in directives)
                _lines.Add(string.Join(' ', directive.Tokens.Select(token => token.Text)));
            return new FletManifestDirectiveResult(null);
        }

        public string Recorded() => Keyword + ": " + string.Join(" | ", _lines);
    }
}
