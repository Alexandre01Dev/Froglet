using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// Records held inline in other records: a body holding a position and a velocity is one struct with two
/// structs in it, never three cells.
/// </summary>
internal sealed partial class CFunctionEmitter
{
    /// <summary>The record a typed field holds inline, or null for a scalar field or an untyped record.</summary>
    private int? InlineFieldRecord(int recordId, int fieldIndex)
    {
        if ((uint)recordId >= (uint)module.Records.Count ||
            CValueModel.TryGetTypedFieldCTypes(module, module.Records[recordId]) is not { } fieldTypes ||
            (uint)fieldIndex >= (uint)fieldTypes.Length)
            return null;
        int inner = CValueModel.InlineRecordOf(fieldTypes[fieldIndex]);
        return inner >= 0 ? inner : null;
    }

    /// <summary>
    /// The inline record at <paramref name="structExpression"/>, pushed as a virtual of its own: its fields
    /// are copied into variables named after this instruction, so the virtual stays valid whatever becomes of
    /// the struct it was read from — a cell released, a join variable rewritten on the next edge.
    /// </summary>
    private void PushInlineRecord(int index, int depth, int recordId, string structExpression)
    {
        string[] fieldTypes = CValueModel.TryGetTypedFieldCTypes(module, module.Records[recordId])!;
        string[] variables = new string[fieldTypes.Length];
        for (int field = 0; field < fieldTypes.Length; field++)
        {
            variables[field] = $"r{index}_i{field}";
            Declare(variables[field], fieldTypes[field], owned: false);
            _body.Append("    ").Append(variables[field]).Append(" = ").Append(structExpression).Append('.')
                .Append(CValueModel.RecordFieldName(field)).AppendLine(";");
        }
        _usedRecords.Add(recordId);
        SetVirtualSlot(depth, new VirtualRecord(recordId, variables, DeclaredFieldTypes(recordId)));
    }

    /// <summary>
    /// Writes an inline record field from the value at <paramref name="valueDepth"/>, as its value struct.
    /// A value whose type is not known statically is checked against the field's contract first, with the
    /// interpreter's FLET2005; then a virtual is taken apart and a cell is read by its typed members.
    /// </summary>
    private bool TryEmitInlineFieldWrite(int recordId, int fieldIndex, int inlineRecord, string target,
        FlowState state, int valueDepth, out FletCFallbackReason? reason)
    {
        reason = null;
        bool isVirtual = _virtualSlots.TryGetValue(valueDepth, out VirtualRecord? source) &&
            source.RecordId == inlineRecord;
        if (!isVirtual && CValueModel.TryGetByValueRecord(module, Effective(state, valueDepth)) != inlineRecord)
        {
            if (!TryPeek(state, valueDepth, out string? value, out reason))
                return false;
            _body.Append("    if (!froglet_check_accepts(&").Append(CValueModel.RecordDefinitionName(recordId))
                .Append("_fields[").Append(fieldIndex).Append("], ").Append(value).AppendLine(")) {");
            _body.AppendLine("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"A record field rejected a value.\");");
            _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
            _body.AppendLine("    }");
        }

        if (!TryEmitByValue(state, valueDepth, inlineRecord, out string? byValue, out reason))
            return false;
        _body.Append("    ").Append(target).Append(" = ").Append(byValue).AppendLine(";");
        return true;
    }

    /// <summary>
    /// A value struct as a compound literal with designated initialisers: a narrow field sits in an anonymous
    /// union, and a positional initialiser would rely on brace elision that -Wall rightly questions.
    /// </summary>
    private static string ByValueLiteral(int recordId, IReadOnlyList<string> fields)
    {
        IEnumerable<string> members = fields.Select((field, index) => $".{CValueModel.RecordFieldName(index)} = {field}");
        return $"({CValueModel.RecordValueName(recordId)}){{ {string.Join(", ", members)} }}";
    }
}
