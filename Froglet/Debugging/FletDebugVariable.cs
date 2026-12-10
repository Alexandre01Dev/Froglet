using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Runtime;

namespace Froglet.Debugging;

/// <summary>A named value of a stopped program, expandable when it is a record, a collection or an object.</summary>
/// <remarks>
/// Rendering never runs Froglet code: an object's <c>toString</c> or <c>equals</c> could change the program, so
/// objects show their fields instead. Children are read on demand, while the program is still stopped.
/// </remarks>
public sealed class FletDebugVariable
{
    private const int PreviewLength = 96;

    internal FletDebugVariable(string name, FletValue value, string? staticTypeName, string? evaluateName,
        FletVirtualMachine? machine = null)
    {
        Name = name;
        EvaluateName = evaluateName;
        // A `ref` shows the value behind it, read without running code (a local, a global, a field, a cell), written
        // as the evaluation console writes values; a ref to a native property or an index stays "ref".
        string? referenced = null;
        if (value.Kind == FletValueKind.Reference && machine is not null &&
            machine.TryReadDebugReference(value, out FletValue target) && target.Kind != FletValueKind.Reference)
        {
            value = target;
            referenced = "ref → " + FletValuePreview.Format(FletValuePreview.FromValue(target));
        }
        RawValue = value;
        TypeName = DescribeType(value, staticTypeName);
        Value = referenced ?? FletDebugValueFormatter.Format(value, PreviewLength);
        ChildCount = FletDebugValueFormatter.CountChildren(value);
        IsIndexed = value.Kind is FletValueKind.List or FletValueKind.Set or FletValueKind.Deque or
            FletValueKind.PriorityQueue;
    }

    /// <summary>The variable's name: a local, a field, or <c>[2]</c> for an element.</summary>
    public string Name { get; }

    /// <summary>The value, rendered as Froglet would write it (strings quoted).</summary>
    public string Value { get; }

    /// <summary>The Froglet type: the declared one when the source gave it, the runtime one otherwise.</summary>
    public string TypeName { get; }

    /// <summary>An expression that reads this value again, for watches; null when none can.</summary>
    public string? EvaluateName { get; }

    /// <summary>Whether the value has fields or elements to expand.</summary>
    public bool HasChildren => ChildCount > 0;

    /// <summary>How many children the value has.</summary>
    public int ChildCount { get; }

    /// <summary>True when the children are elements (<c>[0]</c>, <c>[1]</c>…) rather than named fields.</summary>
    public bool IsIndexed { get; }

    internal FletValue RawValue { get; }

    /// <summary>The value's fields or elements, from <paramref name="start"/> for at most <paramref name="count"/>.</summary>
    public IReadOnlyList<FletDebugVariable> GetChildren(int start = 0, int count = int.MaxValue) =>
        FletDebugValueFormatter.GetChildren(this, start, count);

    private static string DescribeType(FletValue value, string? staticTypeName)
    {
        string runtime = FletDebugValueFormatter.RuntimeTypeName(value);
        if (string.IsNullOrEmpty(staticTypeName))
            return runtime;

        // A variable typed Any (or an interface, or an optional) says more by what it holds right now.
        if (staticTypeName == FletTypeFacts.Any)
            return runtime;
        if (value.Kind == FletValueKind.Null || staticTypeName == runtime)
            return staticTypeName;
        if (value.Kind is FletValueKind.Object or FletValueKind.Record or FletValueKind.Enum &&
            !staticTypeName.StartsWith(runtime, StringComparison.Ordinal))
            return $"{staticTypeName} ({runtime})";
        return staticTypeName;
    }
}

internal static class FletDebugValueFormatter
{
    public static string RuntimeTypeName(FletValue value) => value.Kind switch
    {
        FletValueKind.Function => DescribeFunctionType(value.AsClosure().Function),
        _ => FletTypeFacts.DisplayRuntimeTypeName(FletTypeFacts.GetTypeName(value))
    };

    public static string Format(FletValue value, int budget)
    {
        StringBuilder text = new();
        Append(text, value, budget, depth: 0, []);
        return text.ToString();
    }

    public static int CountChildren(FletValue value) => value.Kind switch
    {
        FletValueKind.Object => value.AsObject().ClassDefinition.Fields.Count,
        FletValueKind.Record => value.AsRecord().Count,
        FletValueKind.List => value.AsList().Count,
        FletValueKind.Map => value.AsMap().Count,
        FletValueKind.Set => value.AsSet().Count,
        FletValueKind.Deque => value.AsDeque().Count,
        FletValueKind.PriorityQueue => value.AsPriorityQueue().Count,
        FletValueKind.Enum => value.AsEnum().Payload.Count,
        FletValueKind.Error => 3,
        FletValueKind.Function => value.AsClosure().Cells.Length,
        _ => 0
    };

    public static IReadOnlyList<FletDebugVariable> GetChildren(FletDebugVariable parent, int start, int count)
    {
        FletValue value = parent.RawValue;
        List<FletDebugVariable> children = [];
        start = Math.Max(0, start);
        int end = (int)Math.Min((long)start + Math.Max(0, count), CountChildren(value));
        string? path = parent.EvaluateName;
        string? elementType = ElementType(parent.TypeName);

        switch (value.Kind)
        {
            case FletValueKind.Object:
            {
                FletObject target = value.AsObject();
                IReadOnlyList<FletField> fields = target.ClassDefinition.Fields;
                for (int index = start; index < end; index++)
                {
                    children.Add(new FletDebugVariable(fields[index].Name, target.GetField(index), fields[index].TypeName,
                        Member(path, fields[index].Name)));
                }
                break;
            }
            case FletValueKind.Record:
            {
                FletRecordValue record = value.AsRecord();
                IReadOnlyList<FletRecordFieldDefinition> fields = record.Definition.Fields;
                for (int index = start; index < end; index++)
                {
                    string name = index < fields.Count ? fields[index].Name : index.ToString(CultureInfo.InvariantCulture);
                    string? type = index < fields.Count ? fields[index].TypeName : null;
                    children.Add(new FletDebugVariable(name, record.GetField(index), type, Member(path, name)));
                }
                break;
            }
            case FletValueKind.List:
            {
                FletList list = value.AsList();
                for (int index = start; index < end; index++)
                    children.Add(Element(index, list[index], elementType, path));
                break;
            }
            case FletValueKind.Set:
                AddSequence(children, value.AsSet().Values, start, end, elementType, path: null);
                break;
            case FletValueKind.Deque:
                AddSequence(children, value.AsDeque().Values, start, end, elementType, path);
                break;
            case FletValueKind.PriorityQueue:
            {
                int index = 0;
                foreach ((FletValue item, double priority) in value.AsPriorityQueue().InPopOrder())
                {
                    if (index >= end)
                        break;
                    if (index >= start)
                    {
                        string name = $"[{index}] priority {Froglet.Runtime.FletFloatText.Shortest(priority)}";
                        children.Add(new FletDebugVariable(name, item, elementType, null));
                    }
                    index++;
                }
                break;
            }
            case FletValueKind.Map:
            {
                string? valueType = MapValueType(parent.TypeName);
                int index = 0;
                foreach (KeyValuePair<FletValue, FletValue> entry in value.AsMap().Entries)
                {
                    if (index >= end)
                        break;
                    if (index >= start)
                    {
                        string key = Format(entry.Key, 48);
                        string? evaluate = path is not null && entry.Key.Kind is FletValueKind.String or FletValueKind.Integer
                            ? $"{path}[{key}]"
                            : null;
                        children.Add(new FletDebugVariable(key, entry.Value, valueType, evaluate));
                    }
                    index++;
                }
                break;
            }
            case FletValueKind.Enum:
            {
                FletEnumValue enumValue = value.AsEnum();
                for (int index = start; index < end; index++)
                {
                    children.Add(new FletDebugVariable($"[{index}]", enumValue.Payload[index], null, null));
                }
                break;
            }
            case FletValueKind.Error:
            {
                FletRuntimeError error = value.AsError();
                FletValue[] parts =
                [
                    FletValue.FromString(error.Code),
                    FletValue.FromString(error.Message),
                    FletValue.FromString($"{error.FilePath}:{error.Position.Line}:{error.Position.Column}")
                ];
                string[] names = ["code", "message", "position"];
                for (int index = start; index < end; index++)
                    children.Add(new FletDebugVariable(names[index], parts[index], FletTypeFacts.String, null));
                break;
            }
            case FletValueKind.Function:
            {
                FletClosure closure = value.AsClosure();
                FletVirtualMachine? owner = closure.Owner;
                IReadOnlyList<string?> names = owner?.DebugModule.DebugInfo.GetUpvalueNames(closure.FunctionId) ?? [];
                for (int index = start; index < end; index++)
                {
                    string name = index < names.Count && names[index] is { } captured ? captured : $"capture {index}";
                    children.Add(new FletDebugVariable(name, closure.Cells[index].Value, null, null));
                }
                break;
            }
        }

        return children;
    }

    private static void AddSequence(
        List<FletDebugVariable> children,
        IEnumerable<FletValue> values,
        int start,
        int end,
        string? elementType,
        string? path)
    {
        int index = 0;
        foreach (FletValue item in values)
        {
            if (index >= end)
                break;
            if (index >= start)
                children.Add(Element(index, item, elementType, path));
            index++;
        }
    }

    private static FletDebugVariable Element(int index, FletValue value, string? type, string? path) =>
        new($"[{index}]", value, type, path is null ? null : $"{path}[{index}]");

    private static string? Member(string? path, string member) => path is null ? null : $"{path}.{member}";

    private static string? ElementType(string typeName)
    {
        int open = typeName.IndexOf('<');
        if (open < 0 || !typeName.EndsWith('>'))
            return null;
        string arguments = typeName[(open + 1)..^1];
        return SplitTopLevel(arguments) is [var single] ? single : null;
    }

    private static string? MapValueType(string typeName)
    {
        int open = typeName.IndexOf('<');
        if (open < 0 || !typeName.EndsWith('>') || !typeName.StartsWith(FletTypeFacts.Map, StringComparison.Ordinal))
            return null;
        return SplitTopLevel(typeName[(open + 1)..^1]) is [_, var valueType] ? valueType : null;
    }

    private static List<string> SplitTopLevel(string arguments)
    {
        List<string> parts = [];
        int depth = 0;
        int start = 0;
        for (int index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case '<' or '(':
                    depth++;
                    break;
                case '>' or ')':
                    depth--;
                    break;
                case ',' when depth == 0:
                    parts.Add(arguments[start..index].Trim());
                    start = index + 1;
                    break;
            }
        }
        parts.Add(arguments[start..].Trim());
        return parts;
    }

    private static string DescribeFunctionType(FletFunction function)
    {
        string parameters = string.Join(", ", function.Parameters
            .Where(parameter => parameter.Name != "this")
            .Select(parameter => parameter.TypeName ?? FletTypeFacts.Any));
        return $"fun({parameters}): {function.ReturnTypeName ?? FletTypeFacts.Void}";
    }

    // Writes at most `budget` characters, then an ellipsis. The visited set breaks cycles (a list that contains
    // itself, an object whose field points back to it).
    private static void Append(StringBuilder text, FletValue value, int budget, int depth, HashSet<object> visiting)
    {
        if (text.Length >= budget)
            return;

        switch (value.Kind)
        {
            case FletValueKind.Null:
                text.Append("null");
                break;
            case FletValueKind.Bool:
                text.Append(value.AsBoolean() ? "true" : "false");
                break;
            case FletValueKind.Integer:
                text.Append(value.AsInteger().ToString(CultureInfo.InvariantCulture));
                break;
            case FletValueKind.Float:
                text.Append(FormatFloat(value.AsFloat()));
                break;
            case FletValueKind.String:
                AppendString(text, value.AsString(), budget);
                break;
            case FletValueKind.Length:
            case FletValueKind.LengthUnit:
            case FletValueKind.NativeObject:
                text.Append(value.ToDisplayString());
                break;
            case FletValueKind.Reference:
                text.Append("ref");
                break;
            case FletValueKind.Future:
                text.Append("Future");
                break;
            case FletValueKind.Shared:
                text.Append(value.ToDisplayString());
                break;
            case FletValueKind.Function:
            {
                FletFunction function = value.AsClosure().Function;
                string name = FletDebugFrame.DisplayFunctionName(function.Name);
                text.Append(name == "anonymous function" ? "fun" : $"fun {name}");
                text.Append('(');
                text.Append(string.Join(", ", function.Parameters
                    .Where(parameter => parameter.Name != "this")
                    .Select(parameter => parameter.TypeName is null ? parameter.Name : $"{parameter.Name}: {parameter.TypeName}")));
                text.Append(')');
                break;
            }
            case FletValueKind.Error:
            {
                FletRuntimeError error = value.AsError();
                text.Append(error.Code).Append(" : ").Append(error.Message);
                break;
            }
            case FletValueKind.Object:
            {
                FletObject target = value.AsObject();
                if (!visiting.Add(target))
                {
                    text.Append(target.ClassDefinition.Name).Append(" {…}");
                    break;
                }
                text.Append(target.ClassDefinition.Name);
                if (depth > 0)
                {
                    text.Append(" {…}");
                    visiting.Remove(target);
                    break;
                }
                text.Append(" {");
                IReadOnlyList<FletField> fields = target.ClassDefinition.Fields;
                for (int index = 0; index < fields.Count && text.Length < budget; index++)
                {
                    text.Append(index == 0 ? "" : ", ").Append(fields[index].Name).Append(": ");
                    Append(text, target.GetField(index), budget, depth + 1, visiting);
                }
                text.Append('}');
                visiting.Remove(target);
                break;
            }
            case FletValueKind.Record:
            {
                FletRecordValue record = value.AsRecord();
                if (!visiting.Add(record))
                {
                    text.Append(record.RecordName).Append("(…)");
                    break;
                }
                text.Append(record.RecordName).Append('(');
                IReadOnlyList<FletRecordFieldDefinition> fields = record.Definition.Fields;
                for (int index = 0; index < record.Count && text.Length < budget; index++)
                {
                    text.Append(index == 0 ? "" : ", ");
                    if (index < fields.Count)
                        text.Append(fields[index].Name).Append(": ");
                    Append(text, record.GetField(index), budget, depth + 1, visiting);
                }
                text.Append(')');
                visiting.Remove(record);
                break;
            }
            case FletValueKind.Enum:
            {
                FletEnumValue enumValue = value.AsEnum();
                text.Append(enumValue.EnumName).Append('.').Append(enumValue.VariantName);
                if (enumValue.Payload.Count > 0)
                {
                    text.Append('(');
                    for (int index = 0; index < enumValue.Payload.Count && text.Length < budget; index++)
                    {
                        text.Append(index == 0 ? "" : ", ");
                        Append(text, enumValue.Payload[index], budget, depth + 1, visiting);
                    }
                    text.Append(')');
                }
                break;
            }
            case FletValueKind.List:
                AppendSequence(text, value.AsList(), value.AsList().Count, "[", "]", budget, depth, visiting);
                break;
            case FletValueKind.Set:
                AppendSequence(text, value.AsSet(), value.AsSet().Count, "Set{", "}", budget, depth, visiting,
                    value.AsSet().Values);
                break;
            case FletValueKind.Deque:
                AppendSequence(text, value.AsDeque(), value.AsDeque().Count, "Deque[", "]", budget, depth, visiting,
                    value.AsDeque().Values);
                break;
            case FletValueKind.PriorityQueue:
                AppendSequence(text, value.AsPriorityQueue(), value.AsPriorityQueue().Count, "PriorityQueue[", "]",
                    budget, depth, visiting, value.AsPriorityQueue().InPopOrder().Select(entry => entry.Item));
                break;
            case FletValueKind.Map:
            {
                FletMap map = value.AsMap();
                if (!visiting.Add(map))
                {
                    text.Append("{…}");
                    break;
                }
                text.Append('{');
                bool first = true;
                foreach (KeyValuePair<FletValue, FletValue> entry in map.Entries)
                {
                    if (text.Length >= budget)
                        break;
                    text.Append(first ? "" : ", ");
                    first = false;
                    Append(text, entry.Key, budget, depth + 1, visiting);
                    text.Append(": ");
                    Append(text, entry.Value, budget, depth + 1, visiting);
                }
                text.Append('}');
                visiting.Remove(map);
                break;
            }
            default:
                text.Append(value.Kind.ToString());
                break;
        }

        if (depth == 0 && text.Length > budget)
        {
            text.Length = budget;
            text.Append('…');
        }
    }

    private static void AppendSequence(
        StringBuilder text,
        object identity,
        int count,
        string open,
        string close,
        int budget,
        int depth,
        HashSet<object> visiting,
        IEnumerable<FletValue>? items = null)
    {
        if (!visiting.Add(identity))
        {
            text.Append(open).Append('…').Append(close);
            return;
        }

        if (count > 3 && depth == 0)
            text.Append('(').Append(count.ToString(CultureInfo.InvariantCulture)).Append(") ");
        text.Append(open);
        int index = 0;
        foreach (FletValue item in items ?? (IEnumerable<FletValue>)identity)
        {
            if (text.Length >= budget)
                break;
            text.Append(index == 0 ? "" : ", ");
            Append(text, item, budget, depth + 1, visiting);
            index++;
        }
        text.Append(close);
        visiting.Remove(identity);
    }

    private static string FormatFloat(double value)
    {
        if (double.IsNaN(value))
            return "NaN";
        if (double.IsInfinity(value))
            return value > 0 ? "Infinity" : "-Infinity";
        string text = Froglet.Runtime.FletFloatText.Shortest(value);
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }

    private static void AppendString(StringBuilder text, string value, int budget)
    {
        text.Append('"');
        foreach (char character in value)
        {
            if (text.Length >= budget)
                break;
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
