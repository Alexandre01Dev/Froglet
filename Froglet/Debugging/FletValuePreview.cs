using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Debugging;

/// <summary>What a preview node is.</summary>
public enum FletPreviewKind
{
    Null,
    Bool,
    Int,
    Float,
    String,
    List,
    Set,
    Map,
    Record,
    Object,
    Enum,
    /// <summary>Any other value, shown as its <see cref="FletPreviewNode.Text"/> (a function, an element, a ref…).</summary>
    Other
}

/// <summary>
/// A value as an evaluation console shows it, already bounded: at most <see cref="FletValuePreview.MaxElements"/>
/// elements of a collection or fields of a record, <see cref="FletValuePreview.MaxDepth"/> levels deep. The debugger
/// builds it from a <see cref="FletValue"/>, a web app in dev mode from its JavaScript values; one formatter
/// (<see cref="FletValuePreview.Format"/>) writes both, so the Studio's console shows one value the same way whichever
/// ran it.
/// </summary>
public sealed class FletPreviewNode
{
    public FletPreviewNode(FletPreviewKind kind, string? text = null, string? name = null,
        IReadOnlyList<FletPreviewEntry>? items = null, int total = 0, bool elided = false)
    {
        Kind = kind;
        Text = text ?? "";
        Name = name;
        Items = items ?? [];
        Total = Math.Max(total, Items.Count);
        Elided = elided;
    }

    public FletPreviewKind Kind { get; }

    /// <summary>A scalar's text: <c>true</c>, the Int's digits, the Float's round-trip text, the String itself.</summary>
    public string Text { get; }

    /// <summary>A record's, an object's type name; an enum value's <c>Enum.Variant</c>.</summary>
    public string? Name { get; }

    /// <summary>The first elements, entries or fields.</summary>
    public IReadOnlyList<FletPreviewEntry> Items { get; }

    /// <summary>How many elements, entries or fields there are in all.</summary>
    public int Total { get; }

    /// <summary>A container left unread: too deep, or already being shown (a cycle).</summary>
    public bool Elided { get; }
}

/// <summary>An element (no label), a field (its name as label) or a map entry (its key).</summary>
public sealed record FletPreviewEntry(string? Label, FletPreviewNode? Key, FletPreviewNode Value);

/// <summary>The evaluation console's display of a value: the shared rules of <c>frog debug</c> and web eval.</summary>
public static class FletValuePreview
{
    /// <summary>The longest display, in characters; longer ends with an ellipsis.</summary>
    public const int MaxLength = 4096;

    /// <summary>The elements of a collection (or fields of a record) shown; the rest are counted: <c>… (+N)</c>.</summary>
    public const int MaxElements = 20;

    /// <summary>The nesting shown; deeper containers are written <c>[…]</c>, <c>Name(…)</c>.</summary>
    public const int MaxDepth = 4;

    /// <summary>The display of <paramref name="node"/>, at most <see cref="MaxLength"/> characters.</summary>
    public static string Format(FletPreviewNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        StringBuilder text = new();
        Append(text, node);
        if (text.Length > MaxLength)
        {
            text.Length = MaxLength - 1;
            text.Append('…');
        }
        return text.ToString();
    }

    /// <summary>
    /// The preview of a value of the virtual machine. <paramref name="readReference"/> reads through a <c>ref</c>
    /// (null, or false returned: shown as <c>ref</c>).
    /// </summary>
    public static FletPreviewNode FromValue(FletValue value, FletReferenceReader? readReference = null) =>
        FromValue(value, readReference, depth: 0, []);

    /// <summary>Reads the value behind a <c>ref</c> without running code; false when it cannot.</summary>
    public delegate bool FletReferenceReader(FletValue reference, out FletValue value);

    /// <summary>A double as the preview writes a Float: shortest round trip, <c>.0</c> when integral.</summary>
    public static string FormatFloat(double value)
    {
        if (double.IsNaN(value))
            return "NaN";
        if (double.IsInfinity(value))
            return value > 0 ? "Infinity" : "-Infinity";
        string text = FletFloatText.Shortest(value);
        return text.Contains('.') || text.Contains('E') || text.Contains("Infinity", StringComparison.Ordinal) ||
            text == "NaN"
            ? text
            : text + ".0";
    }

    private static FletPreviewNode FromValue(FletValue value, FletReferenceReader? read, int depth, HashSet<object> showing)
    {
        switch (value.Kind)
        {
            case FletValueKind.Null:
                return new FletPreviewNode(FletPreviewKind.Null);
            case FletValueKind.Bool:
                return new FletPreviewNode(FletPreviewKind.Bool, value.AsBoolean() ? "true" : "false");
            case FletValueKind.Integer:
                return new FletPreviewNode(FletPreviewKind.Int, value.AsInteger().ToString(CultureInfo.InvariantCulture));
            case FletValueKind.Float:
                return new FletPreviewNode(FletPreviewKind.Float, value.AsFloat().ToString("R", CultureInfo.InvariantCulture));
            case FletValueKind.String:
            {
                string text = value.AsString();
                return new FletPreviewNode(FletPreviewKind.String, text.Length > MaxLength ? text[..MaxLength] : text);
            }
            case FletValueKind.Reference:
                return read is not null && read(value, out FletValue target) && target.Kind != FletValueKind.Reference
                    ? FromValue(target, read, depth, showing)
                    : new FletPreviewNode(FletPreviewKind.Other, "ref");
            case FletValueKind.List:
            {
                FletList list = value.AsList();
                return Sequence(FletPreviewKind.List, null, list, list.Count, list, read, depth, showing);
            }
            case FletValueKind.Set:
                return Sequence(FletPreviewKind.Set, null, value.AsSet(), value.AsSet().Count, value.AsSet().Values, read,
                    depth, showing);
            case FletValueKind.Map:
            {
                FletMap map = value.AsMap();
                if (map.Count > 0 && (depth >= MaxDepth || showing.Contains(map)))
                    return new FletPreviewNode(FletPreviewKind.Map, total: map.Count, elided: true);
                showing.Add(map);
                List<FletPreviewEntry> entries = [];
                foreach (KeyValuePair<FletValue, FletValue> entry in map.Entries)
                {
                    if (entries.Count == MaxElements)
                        break;
                    entries.Add(new FletPreviewEntry(null, FromValue(entry.Key, read, depth + 1, showing),
                        FromValue(entry.Value, read, depth + 1, showing)));
                }
                showing.Remove(map);
                return new FletPreviewNode(FletPreviewKind.Map, items: entries, total: map.Count);
            }
            case FletValueKind.Record:
            {
                FletRecordValue record = value.AsRecord();
                IReadOnlyList<FletRecordFieldDefinition> fields = record.Definition.Fields;
                return Fields(FletPreviewKind.Record, record.RecordName, record, record.Count,
                    index => index < fields.Count ? fields[index].Name : index.ToString(CultureInfo.InvariantCulture),
                    record.GetField, read, depth, showing);
            }
            case FletValueKind.Object:
            {
                FletObject instance = value.AsObject();
                IReadOnlyList<FletField> fields = instance.ClassDefinition.Fields;
                return Fields(FletPreviewKind.Object, instance.ClassDefinition.Name, instance, fields.Count,
                    index => fields[index].Name, instance.GetField, read, depth, showing);
            }
            case FletValueKind.Enum:
            {
                FletEnumValue enumValue = value.AsEnum();
                return Fields(FletPreviewKind.Enum, enumValue.EnumName + "." + enumValue.VariantName, enumValue,
                    enumValue.Payload.Count, _ => null, index => enumValue.Payload[index], read, depth, showing);
            }
            default:
                return new FletPreviewNode(FletPreviewKind.Other, FletDebugValueFormatter.Format(value, 256));
        }
    }

    private static FletPreviewNode Sequence(FletPreviewKind kind, string? name, object identity, int count,
        IEnumerable<FletValue> items, FletReferenceReader? read, int depth, HashSet<object> showing)
    {
        if (count > 0 && (depth >= MaxDepth || showing.Contains(identity)))
            return new FletPreviewNode(kind, name: name, total: count, elided: true);
        showing.Add(identity);
        List<FletPreviewEntry> entries = [];
        foreach (FletValue item in items)
        {
            if (entries.Count == MaxElements)
                break;
            entries.Add(new FletPreviewEntry(null, null, FromValue(item, read, depth + 1, showing)));
        }
        showing.Remove(identity);
        return new FletPreviewNode(kind, name: name, items: entries, total: count);
    }

    private static FletPreviewNode Fields(FletPreviewKind kind, string name, object identity, int count,
        Func<int, string?> label, Func<int, FletValue> field, FletReferenceReader? read, int depth, HashSet<object> showing)
    {
        if (count > 0 && (depth >= MaxDepth || showing.Contains(identity)))
            return new FletPreviewNode(kind, name: name, total: count, elided: true);
        showing.Add(identity);
        List<FletPreviewEntry> entries = [];
        for (int index = 0; index < count && index < MaxElements; index++)
            entries.Add(new FletPreviewEntry(label(index), null, FromValue(field(index), read, depth + 1, showing)));
        showing.Remove(identity);
        return new FletPreviewNode(kind, name: name, items: entries, total: count);
    }

    private static void Append(StringBuilder text, FletPreviewNode node)
    {
        // Past the cap the rest is cut anyway: stop early on huge values.
        if (text.Length > MaxLength)
            return;
        switch (node.Kind)
        {
            case FletPreviewKind.Null:
                text.Append("null");
                return;
            case FletPreviewKind.Float:
                text.Append(double.TryParse(node.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                    ? FormatFloat(value)
                    : node.Text);
                return;
            case FletPreviewKind.String:
                AppendString(text, node.Text);
                return;
            case FletPreviewKind.List:
                Container(text, node, "[", "]");
                return;
            case FletPreviewKind.Set:
                Container(text, node, "Set{", "}");
                return;
            case FletPreviewKind.Map:
                Container(text, node, "{", "}");
                return;
            case FletPreviewKind.Record:
                Container(text, node, node.Name + "(", ")");
                return;
            case FletPreviewKind.Object:
                Container(text, node, node.Name + " {", "}");
                return;
            case FletPreviewKind.Enum:
                text.Append(node.Name);
                if (node.Total > 0)
                    Container(text, node, "(", ")");
                return;
            default:
                text.Append(node.Text);
                return;
        }
    }

    private static void Container(StringBuilder text, FletPreviewNode node, string open, string close)
    {
        text.Append(open);
        if (node.Elided)
        {
            text.Append('…').Append(close);
            return;
        }
        for (int index = 0; index < node.Items.Count; index++)
        {
            if (index > 0)
                text.Append(", ");
            FletPreviewEntry entry = node.Items[index];
            if (entry.Key is not null)
            {
                Append(text, entry.Key);
                text.Append(": ");
            }
            else if (entry.Label is not null)
            {
                text.Append(entry.Label).Append(": ");
            }
            Append(text, entry.Value);
            if (text.Length > MaxLength)
                return;
        }
        if (node.Total > node.Items.Count)
        {
            if (node.Items.Count > 0)
                text.Append(", ");
            text.Append("… (+").Append((node.Total - node.Items.Count).ToString(CultureInfo.InvariantCulture)).Append(')');
        }
        text.Append(close);
    }

    private static void AppendString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (char character in value)
        {
            if (text.Length > MaxLength)
                return;
            switch (character)
            {
                case '"':
                    text.Append("\\\"");
                    break;
                case '\\':
                    text.Append("\\\\");
                    break;
                case '\n':
                    text.Append("\\n");
                    break;
                case '\r':
                    text.Append("\\r");
                    break;
                case '\t':
                    text.Append("\\t");
                    break;
                default:
                    text.Append(character);
                    break;
            }
        }
        text.Append('"');
    }
}
