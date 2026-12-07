using Froglet.ProjectSystem;

namespace Froglet.Packages.Projects;

/// <summary>
/// The settings of one project, read from and written to its manifest: the one model behind <c>frog new</c>'s
/// wizard, <c>frog config</c> and the project window. Reading never runs anything (the manifest is data); writing goes
/// through <see cref="FrogManifestTreeEditor"/>, which changes only the entries a setting owns, so comments and
/// layout written by hand stay. A written manifest is read back by the compiler's own reader before it is kept:
/// a change the manifest's checks refuse is refused here with their message.
/// </summary>
public static class FrogProjectSettings
{
    // ───────────────────────────── reading ─────────────────────────────

    /// <summary>The value of every setting in <paramref name="text"/>, unset ones included (empty).</summary>
    /// <param name="text">The manifest's text, in the block format.</param>
    /// <param name="projectDirectory">The project's folder, for the settings kept as files; null to skip them.</param>
    public static IReadOnlyDictionary<string, FrogProjectValue> Read(string text, string? projectDirectory = null)
    {
        FletManifestDocument document = FrogManifestTreeEditor.Parse(text, FletProjectManifest.DefaultFileName);
        Dictionary<string, FrogProjectValue> values = new(StringComparer.Ordinal);
        foreach (FrogProjectSetting setting in FrogProjectSchema.Every)
            values[setting.Id] = ReadOne(document, setting, projectDirectory);
        return values;
    }

    /// <summary>The value of one setting.</summary>
    public static FrogProjectValue Get(string text, string id, string? projectDirectory = null)
    {
        FrogProjectSetting setting = Require(id);
        return ReadOne(FrogManifestTreeEditor.Parse(text, FletProjectManifest.DefaultFileName), setting, projectDirectory);
    }

    private static FrogProjectValue ReadOne(FletManifestDocument document, FrogProjectSetting setting, string? directory)
    {
        switch (setting.Storage)
        {
            case FrogProjectStorage.Header:
                return document.Name is { } name ? FrogProjectValue.OfText(name.Text) : FrogProjectValue.Empty;

            case FrogProjectStorage.Property:
            case FrogProjectStorage.OwnedProperty:
            {
                IReadOnlyList<FletManifestEntrySyntax> entries = document.Entries;
                if (setting.Owner is { } owner)
                {
                    if (FrogManifestTreeEditor.Block(document.Entries, owner) is not { } block)
                        return FrogProjectValue.Empty;
                    entries = block.Entries;
                }
                if (FrogManifestTreeEditor.Property(entries, setting.Key)?.Value is not { } value)
                    return FrogProjectValue.Empty;
                return IsSingle(setting)
                    ? FrogProjectValue.OfText(FrogManifestTreeEditor.Words(value).FirstOrDefault() ?? "")
                    : FrogProjectValue.OfItems(FrogManifestTreeEditor.Words(value));
            }

            case FrogProjectStorage.Statement:
            {
                (string keyword, string? prefix) = StatementOf(setting);
                List<string> items = [];
                foreach (FletManifestEntrySyntax statement in FrogManifestTreeEditor.Statements(document.Entries, keyword)
                             .Where(statement => Selects(statement, prefix)))
                {
                    IEnumerable<FletManifestValue> arguments = prefix is null ? statement.Arguments : statement.Arguments.Skip(1);
                    if (setting.Id == "grant")
                    {
                        // One name a statement: capability env HOME, "FROG_*" reads as env HOME, "FROG_*".
                        List<string> words = arguments.Select(argument =>
                            argument.Kind == FletManifestValueKind.String ? FrogManifestTreeEditor.Quote(argument.Text) : argument.Text).ToList();
                        if (words.Count > 0)
                            items.Add(words.Count == 1 ? words[0] : words[0] + " " + string.Join(", ", words.Skip(1)));
                        continue;
                    }
                    foreach (FletManifestValue argument in arguments)
                    {
                        if (!items.Contains(argument.Text, StringComparer.Ordinal))
                            items.Add(argument.Text);
                    }
                }
                return items.Count == 0 ? FrogProjectValue.Empty : FrogProjectValue.OfItems(items);
            }

            case FrogProjectStorage.Block:
            {
                if (FrogManifestTreeEditor.Block(document.Entries, setting.Id) is not { } block)
                    return FrogProjectValue.Empty;
                return FrogProjectValue.OfEntries(block.Entries
                    .Where(entry => entry.Shape == FletManifestEntryShape.Property && entry.Value is not null)
                    .Select(entry => new KeyValuePair<string, string>(entry.Key.Text, entry.Value!.Text)));
            }

            case FrogProjectStorage.Files:
                return directory is null ? FrogProjectValue.Empty : FrogProjectValue.OfItems(Languages(directory));

            default:
                return FrogProjectValue.Empty;
        }
    }

    /// <summary>The language packages of a project: the folders of <c>.froglet/languages</c> holding a language.json.</summary>
    public static IReadOnlyList<string> Languages(string projectDirectory)
    {
        string root = Path.Combine(projectDirectory, ".froglet", "languages");
        if (!Directory.Exists(root))
            return [];
        return Directory.EnumerateDirectories(root)
            .Where(folder => File.Exists(Path.Combine(folder, "language.json")))
            .Select(folder => Path.GetFileName(folder)!)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    // ───────────────────────────── checking ─────────────────────────────

    /// <summary>
    /// Why <paramref name="value"/> cannot be <paramref name="setting"/>'s value, or null when it can. The manifest's
    /// own checks run again on the written file; this one answers at once, field by field, with the setting's words.
    /// </summary>
    public static string? Check(FrogProjectSetting setting, FrogProjectValue value)
    {
        if (value.IsEmpty)
            return setting.Storage == FrogProjectStorage.Header ? "a project needs a name." : null;
        switch (setting.Kind)
        {
            case FrogProjectValueKind.Text:
            case FrogProjectValueKind.Choice:
            {
                if (value.Text is not { } text || value.Items.Count > 0 || value.Entries.Count > 0)
                    return $"{setting.Label} takes one value.";
                return CheckWord(setting, text);
            }
            case FrogProjectValueKind.List:
            case FrogProjectValueKind.Choices:
            {
                if (value.Text is not null || value.Entries.Count > 0)
                    return $"{setting.Label} takes a list.";
                foreach (string item in value.Items)
                {
                    if (CheckWord(setting, item) is { } error)
                        return error;
                }
                if (value.Items.Distinct(StringComparer.Ordinal).Count() != value.Items.Count)
                    return $"{setting.Label} lists a value twice.";
                if (setting.Id == "grant" &&
                    value.Items.GroupBy(item => item.Trim().Split(' ')[0], StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice)
                    return $"one capability statement for each name: '{twice.Key}' is given twice (list its values in one: env HOME, \"FROG_*\").";
                return null;
            }
            case FrogProjectValueKind.Map:
            {
                if (value.Text is not null || value.Items.Count > 0)
                    return $"{setting.Label} takes names and values.";
                foreach ((string name, string text) in value.Entries)
                {
                    if (FletPackageNaming.Refusal(name) is { } refusal)
                        return refusal;
                    if (CheckWord(setting, text) is { } error)
                        return error;
                }
                if (value.Entries.Select(entry => entry.Key).Distinct(StringComparer.Ordinal).Count() != value.Entries.Count)
                    return $"{setting.Label} names a package twice.";
                return null;
            }
            default:
                return null;
        }
    }

    /// <summary>The longest text a setting takes (a manifest string may hold 64 KiB; a setting never needs that).</summary>
    public const int MaxTextLength = 2000;

    private static string? CheckWord(FrogProjectSetting setting, string word)
    {
        if (word.Length > MaxTextLength)
            return $"{setting.Label} is longer than {MaxTextLength} characters.";
        if (setting.Choices is not null && !setting.OpenChoices && !setting.IsChoice(word))
        {
            return $"'{word}' is not a choice of {setting.Label}: " +
                   string.Join(", ", setting.Choices.Select(choice => choice.Value)) + ".";
        }
        if (setting.Id == "name")
            return FletPackageNaming.Refusal(word);
        if (setting.Id == "grant")
        {
            return GrantStatement(word) is null
                ? $"'{word}' is not a grant: {string.Join(", ", FrogProjectSchema.GrantCapabilities)}, then what it is limited to " +
                  "(net \"api.example.org:443\", env HOME, \"FROG_*\")."
                : null;
        }
        if (setting.Pattern is { } pattern && !(setting.IsChoice(word)) && !pattern.IsMatch(word))
            return $"'{word}' is not a valid {setting.Label.ToLowerInvariant()}.";
        return null;
    }

    // ───────────────────────────── writing ─────────────────────────────

    /// <summary>
    /// Applies <paramref name="changes"/> in order to the manifest's <paramref name="text"/> and returns the new text.
    /// Nothing is half-applied: the first refused change throws, and the caller keeps the old text. Settings kept as
    /// files (<see cref="FrogProjectStorage.Files"/>) are not changed here: see <see cref="FileChanges"/>.
    /// </summary>
    public static string Apply(string text, IEnumerable<FrogProjectChange> changes, string? projectDirectory = null)
    {
        foreach (FrogProjectChange change in changes)
        {
            FrogProjectSetting setting = Require(change.Id);
            if (setting.Storage == FrogProjectStorage.Files)
                continue;
            FrogProjectValue current = Get(text, setting.Id, projectDirectory);
            FrogProjectValue next = Next(setting, current, change);
            if (Check(setting, next) is { } error)
                throw new FrogProjectException(error, setting.Help);
            if (next.Equals(current))
                continue;
            if (!setting.IsAvailable)
            {
                throw new FrogProjectException(
                    setting.Pending is { } pending
                        ? $"{setting.Id} is not written yet: this frog's compiler does not give it its meaning ({pending})."
                        : $"this frog's compiler does not read '{setting.TopKey}' yet: writing {setting.Id} would break the build.",
                    "It comes with a newer frog; frog config list shows the settings this one reads.");
            }
            text = Write(text, setting, next);
        }
        CheckWritten(text);
        return text;
    }

    /// <summary>The changes of <paramref name="changes"/> that touch files instead of the manifest (language packages).</summary>
    public static IReadOnlyList<FrogProjectChange> FileChanges(IEnumerable<FrogProjectChange> changes) =>
        changes.Where(change => Require(change.Id).Storage == FrogProjectStorage.Files).ToList();

    /// <summary>The value a change leaves.</summary>
    public static FrogProjectValue Next(FrogProjectSetting setting, FrogProjectValue current, FrogProjectChange change)
    {
        switch (change.Operation)
        {
            case FrogProjectOperation.Set:
                return change.Value ?? throw new FrogProjectException($"set {setting.Id} needs a value.");
            case FrogProjectOperation.Unset:
                if (setting.Storage == FrogProjectStorage.Header)
                    throw new FrogProjectException("a project keeps its name: give it another one instead.");
                return FrogProjectValue.Empty;
            case FrogProjectOperation.Add:
            {
                string item = change.Item ?? throw new FrogProjectException($"add to {setting.Id} needs a value.");
                if (setting.Kind == FrogProjectValueKind.Map)
                {
                    (string name, string text) = SplitEntry(item);
                    List<KeyValuePair<string, string>> entries = current.Entries.Where(entry => entry.Key != name).ToList();
                    int at = current.Entries.ToList().FindIndex(entry => entry.Key == name);
                    entries.Insert(at < 0 ? entries.Count : at, new(name, text));
                    return FrogProjectValue.OfEntries(entries);
                }
                if (setting.Kind is not (FrogProjectValueKind.List or FrogProjectValueKind.Choices))
                    throw new FrogProjectException($"{setting.Label} takes one value: frog config set {setting.Id} <value>.");
                return current.Items.Contains(item, StringComparer.Ordinal)
                    ? current
                    : FrogProjectValue.OfItems([.. current.Items, item]);
            }
            case FrogProjectOperation.Remove:
            {
                string item = change.Item ?? throw new FrogProjectException($"remove from {setting.Id} needs a value.");
                if (setting.Kind == FrogProjectValueKind.Map)
                    return FrogProjectValue.OfEntries(current.Entries.Where(entry => entry.Key != item));
                if (setting.Kind is not (FrogProjectValueKind.List or FrogProjectValueKind.Choices))
                    throw new FrogProjectException($"{setting.Label} takes one value: frog config unset {setting.Id}.");
                return FrogProjectValue.OfItems(current.Items.Where(existing => existing != item));
            }
            default:
                throw new FrogProjectException($"unknown operation on {setting.Id}.");
        }
    }

    /// <summary><c>json=^1.2.0</c> or <c>json@^1.2.0</c> → (json, ^1.2.0).</summary>
    public static (string Name, string Text) SplitEntry(string item)
    {
        int at = item.IndexOfAny(['=', '@']);
        if (at <= 0 || at == item.Length - 1)
            throw new FrogProjectException($"'{item}' needs a name and a value: json=^1.2.0.");
        return (item[..at].Trim(), item[(at + 1)..].Trim());
    }

    private static string Write(string text, FrogProjectSetting setting, FrogProjectValue value)
    {
        FletManifestDocument document = FrogManifestTreeEditor.Parse(text, FletProjectManifest.DefaultFileName);
        switch (setting.Storage)
        {
            case FrogProjectStorage.Header:
                return FrogManifestTreeEditor.SetName(text, document, value.Text!);

            case FrogProjectStorage.Property:
            case FrogProjectStorage.OwnedProperty:
                return value.IsEmpty
                    ? FrogManifestTreeEditor.RemoveProperty(text, document, setting.Owner, setting.Key)
                    : FrogManifestTreeEditor.SetProperty(text, document, setting.Owner, setting.Key, Literal(setting, value));

            case FrogProjectStorage.Statement:
            {
                (string keyword, string? prefix) = StatementOf(setting);
                IReadOnlyList<string> statements;
                if (value.IsEmpty)
                    statements = [];
                else if (setting.Id == "grant")
                    statements = value.Items.Select(item => GrantStatement(item)!).ToList();
                else
                    statements = [(prefix is null ? "" : prefix + " ") + string.Join(", ", value.Items.Select(Word))];
                return FrogManifestTreeEditor.ReplaceStatements(text, document, keyword,
                    statement => Selects(statement, prefix), statements);
            }

            case FrogProjectStorage.Block:
            {
                // Entry by entry, so that the ones kept keep their comments and their place.
                IReadOnlyDictionary<string, string> wanted = value.Entries.ToDictionary(entry => entry.Key, entry => entry.Value);
                FrogProjectValue current = ReadOne(document, setting, null);
                foreach (KeyValuePair<string, string> gone in current.Entries.Where(entry => !wanted.ContainsKey(entry.Key)))
                {
                    text = FrogManifestTreeEditor.RemoveProperty(text, document, setting.Id, gone.Key);
                    document = FrogManifestTreeEditor.Parse(text, FletProjectManifest.DefaultFileName);
                }
                foreach ((string name, string entryText) in value.Entries)
                {
                    if (current.Entries.Any(entry => entry.Key == name && entry.Value == entryText))
                        continue;
                    text = FrogManifestTreeEditor.SetEntry(text, document, setting.Id, name, FrogManifestTreeEditor.Quote(entryText));
                    document = FrogManifestTreeEditor.Parse(text, FletProjectManifest.DefaultFileName);
                }
                return text;
            }

            default:
                return text;
        }
    }

    /// <summary>How a value is written after <c>=</c>: a string, a name for a choice, a list.</summary>
    private static string Literal(FrogProjectSetting setting, FrogProjectValue value) => setting.Kind switch
    {
        // A bare setting is written as a name or a number: game = ecole_ace, files = 4096, allow = [game.world].
        FrogProjectValueKind.Text when setting.Bare => value.Text!,
        FrogProjectValueKind.List when setting.Bare => FrogManifestTreeEditor.List(value.Items, names: true),
        FrogProjectValueKind.Choice when !setting.OpenChoices => value.Text!,
        FrogProjectValueKind.Text or FrogProjectValueKind.Choice => FrogManifestTreeEditor.Quote(value.Text!),
        FrogProjectValueKind.Choices => FrogManifestTreeEditor.List(value.Items, names: true),
        _ => FrogManifestTreeEditor.List(value.Items, names: false)
    };

    /// <summary>A statement's argument: bare when it is a name, quoted otherwise (a path, a library file).</summary>
    private static string Word(string item) =>
        IsName(item) ? item : FrogManifestTreeEditor.Quote(item);

    /// <summary>Whether <paramref name="word"/> reads as a name of the manifest (words joined by - or .).</summary>
    public static bool IsName(string word)
    {
        if (word.Length == 0)
            return false;
        foreach (string part in word.Split('-', '.'))
        {
            if (part.Length == 0 || !(char.IsAsciiLetter(part[0]) || part[0] == '_' || char.IsAsciiDigit(part[0])) ||
                !part.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
                return false;
        }
        return true;
    }

    /// <summary>
    /// A grant as its <c>capability</c> statement's arguments: <c>env HOME, FROG_*</c> → <c>env HOME, "FROG_*"</c> (a
    /// variable that is not a name is quoted, a server or a folder always is); <c>net</c> alone grants every endpoint
    /// (fs: the manifest's folder, env: every variable). Null when it is not a grant: one of
    /// <see cref="FrogProjectSchema.GrantCapabilities"/>, then values separated by commas, each on one line.
    /// </summary>
    internal static string? GrantStatement(string item)
    {
        string trimmed = item.Trim();
        int space = trimmed.IndexOf(' ');
        string capability = space < 0 ? trimmed : trimmed[..space];
        if (!FrogProjectSchema.GrantCapabilities.Contains(capability, StringComparer.Ordinal))
            return null;
        if (space < 0)
            return capability;
        List<string> values = [];
        foreach (string part in SplitOutsideQuotes(trimmed[(space + 1)..]))
        {
            string target = part.Trim();
            if (target.Length >= 2 && target[0] == '"' && target[^1] == '"')
                target = target[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);
            // No server, folder or variable holds a quote: one left is a value that is not one string ("a" b).
            if (target.Length == 0 || target.Contains('"') || !FrogProjectSchema.OneLine.IsMatch(target))
                return null;
            // A variable may be a name (HOME); a server or a folder is always a string.
            values.Add(capability == "env" ? Word(target) : FrogManifestTreeEditor.Quote(target));
        }
        return capability + " " + string.Join(", ", values);
    }

    /// <summary>Splits on commas that are not inside a quoted string.</summary>
    private static IEnumerable<string> SplitOutsideQuotes(string text)
    {
        int start = 0;
        bool quoted = false;
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (quoted && character == '\\')
                index++;
            else if (character == '"')
                quoted = !quoted;
            else if (character == ',' && !quoted)
            {
                yield return text[start..index];
                start = index + 1;
            }
        }
        yield return text[start..];
    }

    /// <summary>The keyword of a statement setting and the first word that selects its statements (forbid module …).</summary>
    private static (string Keyword, string? Prefix) StatementOf(FrogProjectSetting setting) => setting.Id switch
    {
        "forbid.module" => ("forbid", "module"),
        "forbid.package" => ("forbid", "package"),
        // Fine grants are capability statements of FROGLET_SPEC.md §15.4.8 naming net, fs, fs-read or env.
        "grant" => ("capability", null),
        _ => (setting.Id, null)
    };

    /// <summary>Whether <paramref name="statement"/> belongs to the setting with <paramref name="prefix"/>.</summary>
    private static bool Selects(FletManifestEntrySyntax statement, string? prefix)
    {
        string? first = statement.Arguments.Count > 0 ? statement.Arguments[0].Text : null;
        if (prefix is not null)
            return first == prefix;
        // capability net "…": a grant; capability camera "Why.": an application's device capability, not ours.
        if (statement.Key.Text == "capability")
            return first is not null && FrogProjectSchema.GrantCapabilities.Contains(first, StringComparer.Ordinal);
        // forbid net, process: the capability statements, not forbid module / forbid package.
        return statement.Key.Text != "forbid" || first is not ("module" or "package");
    }

    private static bool IsSingle(FrogProjectSetting setting) =>
        setting.Kind is FrogProjectValueKind.Text or FrogProjectValueKind.Choice;

    /// <summary>The setting <paramref name="id"/>, or a refusal naming the nearest one.</summary>
    public static FrogProjectSetting Require(string id)
    {
        if (FrogProjectSchema.Find(id) is { } setting)
            return setting;
        string? close = FrogProjectSchema.Every.Select(candidate => candidate.Id)
            .FirstOrDefault(candidate => candidate.StartsWith(id, StringComparison.Ordinal) || id.StartsWith(candidate, StringComparison.Ordinal));
        throw new FrogProjectException($"unknown setting '{id}'.",
            close is null ? "frog config list shows every setting." : $"Did you mean '{close}'? frog config list shows every setting.");
    }

    /// <summary>
    /// The written text read again by the compiler's reader: a setting its checks refuse (a platform name, a version
    /// range) is refused here, before anything is saved.
    /// </summary>
    private static void CheckWritten(string text)
    {
        FrogManifestTreeEditor.Parse(text, FletProjectManifest.DefaultFileName);
        FletProjectManifestResult result = FletProjectManifest.Parse(text);
        if (result.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == Diagnostics.FletDiagnosticSeverity.Error) is { } error)
        {
            throw new FrogProjectException(
                $"the manifest would not read: line {error.Position.Line}, {error.Code}: {error.Message}",
                error.Help);
        }
    }
}
