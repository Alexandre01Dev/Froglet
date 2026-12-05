namespace Froglet.Packages.Projects;

/// <summary>
/// The value of one setting: a text (a <see cref="FrogProjectValueKind.Text"/> or a choice), items (a list or several
/// choices) or entries (a map). An empty value means the manifest does not say.
/// </summary>
public sealed record FrogProjectValue
{
    public static FrogProjectValue Empty { get; } = new();

    /// <summary>The text of a text or a choice; null for the other kinds or when unset.</summary>
    public string? Text { get; init; }

    /// <summary>A list's items or the choices taken, in manifest order.</summary>
    public IReadOnlyList<string> Items { get; init; } = [];

    /// <summary>A map's entries, in manifest order.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Entries { get; init; } = [];

    public bool IsEmpty => Text is null && Items.Count == 0 && Entries.Count == 0;

    public static FrogProjectValue OfText(string text) => new() { Text = text };

    public static FrogProjectValue OfItems(IEnumerable<string> items) => new() { Items = items.ToList() };

    public static FrogProjectValue OfEntries(IEnumerable<KeyValuePair<string, string>> entries) =>
        new() { Entries = entries.ToList() };

    /// <summary>The value as one line, for a terminal: <c>net, process</c>, <c>json ^1.2.0, text ^0.3.0</c>.</summary>
    public string Display() =>
        Text ?? (Items.Count > 0
            ? string.Join(", ", Items)
            : string.Join(", ", Entries.Select(entry => $"{entry.Key} {entry.Value}")));

    public bool Equals(FrogProjectValue? other) =>
        other is not null && Text == other.Text && Items.SequenceEqual(other.Items) && Entries.SequenceEqual(other.Entries);

    public override int GetHashCode() => HashCode.Combine(Text, Items.Count, Entries.Count);
}

/// <summary>What a change does to a setting.</summary>
public enum FrogProjectOperation
{
    /// <summary>Replaces the whole value.</summary>
    Set,

    /// <summary>Removes the setting from the manifest: what applies is the default.</summary>
    Unset,

    /// <summary>Adds one item (a list, choices) or one entry (a map: <c>name=text</c>).</summary>
    Add,

    /// <summary>Removes one item, or the entry of that name.</summary>
    Remove
}

/// <summary>
/// One change to a project's settings, as the three faces send it: <c>frog config set license MIT</c>, a wizard's
/// answer, the window's field. Changes are data, so they travel as JSON between the window and <c>frog config apply</c>.
/// </summary>
/// <param name="Id">The setting (<see cref="FrogProjectSchema"/>).</param>
/// <param name="Operation">What to do.</param>
/// <param name="Value">For <see cref="FrogProjectOperation.Set"/>: the new value.</param>
/// <param name="Item">For <see cref="FrogProjectOperation.Add"/> and <see cref="FrogProjectOperation.Remove"/>: the
/// item, or for a map <c>name=text</c> to add and <c>name</c> to remove.</param>
public sealed record FrogProjectChange(string Id, FrogProjectOperation Operation, FrogProjectValue? Value = null, string? Item = null)
{
    public static FrogProjectChange Set(string id, FrogProjectValue value) => new(id, FrogProjectOperation.Set, value);

    public static FrogProjectChange SetText(string id, string text) => Set(id, FrogProjectValue.OfText(text));

    public static FrogProjectChange SetItems(string id, IEnumerable<string> items) => Set(id, FrogProjectValue.OfItems(items));

    public static FrogProjectChange Unset(string id) => new(id, FrogProjectOperation.Unset);

    public static FrogProjectChange Add(string id, string item) => new(id, FrogProjectOperation.Add, Item: item);

    public static FrogProjectChange Remove(string id, string item) => new(id, FrogProjectOperation.Remove, Item: item);
}

/// <summary>A setting refused, or a manifest that cannot be read: the message is shown as it is.</summary>
public sealed class FrogProjectException(string message, string? help = null) : Exception(message)
{
    public string? Help { get; } = help;
}
