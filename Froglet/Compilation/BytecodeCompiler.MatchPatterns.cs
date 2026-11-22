using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation;

/// <summary>
/// Record field patterns and match narrowing (Froglet 0.2, phase A7).
/// </summary>
/// <remarks>
/// <para>
/// <c>Person { name, age: 37 }</c> matches a value of the record type whose listed fields match; a field written
/// alone binds a variable of the same name, <c>field: pattern</c> matches the field against any nested pattern, and
/// fields not listed are not tested. A record pattern can stand for a whole arm or sit inside an enum payload or
/// another record's field.
/// </para>
/// <para>
/// When the subject is a variable, each arm sees it narrowed to what its pattern established, the way the then-branch
/// of <c>if (x != null)</c> does: a variant or record pattern narrows an <c>Any</c> subject to that enum or record and
/// a nullable one to its value type, a non-null literal removes absence, and every arm after a <c>null</c> arm sees
/// the value type. The narrowing lasts for the arm only.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    /// <summary>Checks a record pattern against the static type it matches; false when its record is unknown.</summary>
    private bool ValidateRecordPattern(RecordPatternSyntax pattern, string? staticType, bool topLevel)
    {
        if (!TryResolveRecord(pattern.TypeName, out RecordBuilder? record) || record is null)
        {
            Report("FLET1248", $"'{pattern.TypeName}' is not a record type, so it cannot be a record pattern.",
                pattern.TypePath[0].Span);
            return false;
        }
        if (staticType is not null && !CanMatchRecord(staticType, record))
        {
            Report("FLET1248",
                $"Record pattern '{pattern.TypeName}' cannot match a {(topLevel ? "subject" : "value")} of type " +
                $"'{staticType}'.",
                pattern.Span);
            return false;
        }

        string recordType = GetRecordPatternValueType(record, staticType);
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (RecordFieldPatternSyntax field in pattern.Fields)
        {
            if (!TryGetRecordField(record, field.FieldName.Text, out int fieldIndex))
            {
                Report("FLET1248", $"Record '{record.Name}' has no field '{field.FieldName.Text}'.",
                    field.FieldName.Span);
                continue;
            }
            if (!seen.Add(field.FieldName.Text))
            {
                Report("FLET1248", $"Record pattern field '{field.FieldName.Text}' is listed more than once.",
                    field.FieldName.Span);
                continue;
            }
            if (field.Pattern is not null)
                ValidateNestedPattern(field.Pattern, GetRecordFieldType(record, fieldIndex, recordType));
        }
        return true;
    }

    /// <summary>
    /// Whether a value of <paramref name="staticType"/> may be this record: the record itself or its nullable form,
    /// a dynamic value, or an opaque type parameter.
    /// </summary>
    private bool CanMatchRecord(string staticType, RecordBuilder record)
    {
        string valueType = FletTypeFacts.GetNonNullableTypeName(staticType);
        return valueType == FletTypeFacts.Any || IsTypeParameterInScope(valueType) ||
            TryResolveRecord(valueType, out RecordBuilder? candidate) && ReferenceEquals(candidate, record);
    }

    /// <summary>Whether the value is statically, and certainly, this record (no runtime test needed).</summary>
    private bool IsStaticallyRecord(string? staticType, RecordBuilder record) =>
        staticType is not null && !FletTypeFacts.IsNullableType(staticType) &&
        TryResolveRecord(staticType, out RecordBuilder? candidate) && ReferenceEquals(candidate, record);

    /// <summary>The record type whose fields a pattern reads: the subject's own instance when it has one.</summary>
    private string GetRecordPatternValueType(RecordBuilder record, string? staticType)
    {
        if (staticType is not null)
        {
            string valueType = FletTypeFacts.GetNonNullableTypeName(staticType);
            if (TryResolveRecord(valueType, out RecordBuilder? candidate) && ReferenceEquals(candidate, record))
                return valueType;
        }
        return GetVisibleRecordTypeName(record);
    }

    private void CompileRecordPatternTests(RecordPatternSyntax pattern, string? staticType,
        IReadOnlyList<MatchPathStep> path, List<int> failures)
    {
        if (!TryResolveRecord(pattern.TypeName, out RecordBuilder? record) || record is null)
            return;
        if (!IsStaticallyRecord(staticType, record))
        {
            EmitLoadMatchPath(path, pattern.Span);
            Emit(OpCode.TypeIs,
                AddConstant(FletValue.FromString(
                    EncodeRuntimeTypeName(_currentModule, GetVisibleRecordTypeName(record)))),
                pattern.Span);
            failures.Add(EmitJump(OpCode.JumpIfFalse, pattern.Span));
        }

        string recordType = GetRecordPatternValueType(record, staticType);
        foreach (RecordFieldPatternSyntax field in pattern.Fields)
        {
            if (field.Pattern is null || !TryGetRecordField(record, field.FieldName.Text, out int fieldIndex))
                continue;
            CompilePatternTests(field.Pattern, GetRecordFieldType(record, fieldIndex, recordType),
                [.. path, MatchPathStep.Field(fieldIndex, record.Id)], failures);
        }
    }

    private void BindRecordPattern(RecordPatternSyntax pattern, string? staticType, IReadOnlyList<MatchPathStep> path)
    {
        if (!TryResolveRecord(pattern.TypeName, out RecordBuilder? record) || record is null)
            return;
        string recordType = GetRecordPatternValueType(record, staticType);
        HashSet<string> bound = new(StringComparer.Ordinal);
        foreach (RecordFieldPatternSyntax field in pattern.Fields)
        {
            if (!TryGetRecordField(record, field.FieldName.Text, out int fieldIndex) ||
                !bound.Add(field.FieldName.Text))
                continue;
            string fieldType = GetRecordFieldType(record, fieldIndex, recordType);
            IReadOnlyList<MatchPathStep> fieldPath = [.. path, MatchPathStep.Field(fieldIndex, record.Id)];
            if (field.Pattern is null)
                BindMatchName(field.FieldName, fieldType, fieldPath);
            else
                BindPattern(field.Pattern, fieldType, fieldPath);
        }
    }

    // ---------------------------------------------------------------- type patterns

    /// <summary>
    /// Checks a type pattern (<c>Enemy e</c>) against the static type of the value it tests: the type must exist and
    /// be testable at run time (FLET1279), and a value of the static type must be able to have it (FLET1470).
    /// </summary>
    private bool ValidateTypePattern(TypePatternSyntax pattern, string? staticType, bool topLevel)
    {
        int before = _diagnostics.Count;
        ValidateTypeReference(pattern.Type);
        if (_diagnostics.Count != before || ValidateRuntimeTypeTest(pattern.Type, "A type pattern"))
            return false;
        if (staticType is null)
            return true;
        string valueType = FletTypeFacts.GetNonNullableTypeName(staticType);
        if (ClassifyCast(valueType, pattern.Type.Name) is CastKind.Impossible or CastKind.Numeric)
        {
            Report("FLET1470",
                $"Type pattern '{pattern.Type.Name}' can never match a {(topLevel ? "subject" : "value")} of type " +
                $"'{staticType}': {Quote(valueType)} is never {Quote(pattern.Type.Name)}.",
                pattern.Span);
            return false;
        }
        return true;
    }

    /// <summary>Whether every non-null value of <paramref name="staticType"/> is of the pattern's type.</summary>
    private bool IsIrrefutableTypePattern(TypePatternSyntax pattern, string? staticType) =>
        staticType is not null && !FletTypeFacts.IsNullableType(staticType) &&
        ClassifyCast(staticType, pattern.Type.Name) == CastKind.Redundant;

    // ---------------------------------------------------------------- narrowing

    /// <summary>
    /// The scope that re-types the subject variable for one arm, or null when the subject is not a variable or the
    /// arm establishes nothing about it.
    /// </summary>
    private Dictionary<string, VariableSymbol>? CreateMatchNarrowingScope(ExpressionSyntax subject,
        string subjectType, IReadOnlyList<MatchArmSyntax> arms, int armIndex)
    {
        if (subject is not NameExpressionSyntax name ||
            !TryLookupVariable(name.IdentifierToken.Text, out VariableSymbol? symbol) || symbol is null ||
            symbol.IsReference)
        {
            return null;
        }
        bool nullHandledBefore = false;
        for (int index = 0; index < armIndex; index++)
            nullHandledBefore |= IsNullPattern(arms[index]);
        string? narrowed = GetArmNarrowedType(arms[armIndex], subjectType, nullHandledBefore);
        if (narrowed is null || string.Equals(narrowed, subjectType, StringComparison.Ordinal))
            return null;
        return new Dictionary<string, VariableSymbol>(StringComparer.Ordinal)
        {
            [name.IdentifierToken.Text] = symbol with { TypeName = narrowed, InferredTypeName = narrowed }
        };
    }

    private string? GetArmNarrowedType(MatchArmSyntax arm, string subjectType, bool nullHandledBefore)
    {
        bool nullable = FletTypeFacts.IsNullableType(subjectType);
        string valueType = FletTypeFacts.GetNonNullableTypeName(subjectType);
        bool dynamic = valueType == FletTypeFacts.Any;
        if (arm.Wildcard is not null)
            return nullable && nullHandledBefore ? valueType : null;
        if (arm.Pattern is not null)
            return !IsNullPattern(arm) && nullable ? valueType : null;

        switch (arm.VariantPattern)
        {
            case EnumVariantPatternSyntax variant
                when TryResolvePatternVariant(variant, dynamic ? null : valueType, out EnumBuilder? enumBuilder,
                    out _, out _) && enumBuilder is not null:
                if (dynamic)
                {
                    return enumBuilder.IsBuiltInResult
                        ? FletTypeFacts.MakeResultType(FletTypeFacts.Any, FletTypeFacts.Any)
                        : MakeDynamicInstanceName(GetVisibleEnumName(enumBuilder), enumBuilder.TypeParameters);
                }
                return nullable ? valueType : null;
            case RecordPatternSyntax recordPattern
                when TryResolveRecord(recordPattern.TypeName, out RecordBuilder? record) && record is not null:
                if (dynamic)
                    return MakeDynamicInstanceName(GetVisibleRecordTypeName(record), record.TypeParameters);
                return nullable && IsStaticallyRecord(valueType, record) ? valueType : null;
            case TypePatternSyntax typePattern:
            {
                // The arm sees the subject as the tested type when it is narrower, as an `is` test narrows it:
                // `Base b` on an Enemy only removes absence, `Hittable h` on a Base keeps the Base.
                string narrowed = ApplyNarrowing(subjectType, typePattern.Type.Name);
                return narrowed == subjectType ? null : narrowed;
            }
            default:
                return null;
        }
    }

    private static string MakeDynamicInstanceName(string baseName, IReadOnlyList<string> parameters) =>
        parameters.Count == 0
            ? baseName
            : $"{baseName}<{string.Join(", ", parameters.Select(_ => FletTypeFacts.Any))}>";
}
