using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    /// <summary>
    /// One step from a match subject to a nested value: an enum payload slot, or a record field.
    /// </summary>
    private readonly record struct MatchPathStep(bool IsRecordField, int Index, int RecordId)
    {
        public static MatchPathStep Payload(int index) => new(false, index, -1);
        public static MatchPathStep Field(int index, int recordId) => new(true, index, recordId);
    }

    private string InferMatchExpressionType(ExpressionSyntax subject, IReadOnlyList<MatchArmSyntax> arms)
    {
        string subjectType = InferExpressionType(subject);
        string? result = FletTypeFacts.Never;
        for (int index = 0; index < arms.Count; index++)
        {
            MatchArmSyntax arm = arms[index];
            if (arm.Value is not null)
                result = FindIfExpressionType(result!, InferMatchArmValueType(subject, arms, index, subjectType));
            if (result is null)
                return FletTypeFacts.Any;
        }
        return result;
    }

    private string InferMatchArmValueType(ExpressionSyntax subject, IReadOnlyList<MatchArmSyntax> arms, int armIndex,
        string subjectType)
    {
        MatchArmSyntax arm = arms[armIndex];
        Dictionary<string, VariableSymbol>? narrowing = CreateMatchNarrowingScope(subject, subjectType, arms, armIndex);
        if (narrowing is not null)
            _scopes.Add(narrowing);
        _scopes.Add(new Dictionary<string, VariableSymbol>(StringComparer.Ordinal));
        if (arm.VariantPattern is not null)
            AddPatternBindingSymbols(arm.VariantPattern, GetPatternSubjectType(subjectType, arms), _scopes[^1]);
        string type = InferExpressionType(arm.Value!);
        PopScope();
        if (narrowing is not null)
            PopScope();
        return type;
    }

    /// <summary>Adds the static symbols a pattern binds, for type inference of the arm's value.</summary>
    private void AddPatternBindingSymbols(MatchPatternSyntax pattern, string? staticType,
        Dictionary<string, VariableSymbol> scope)
    {
        switch (pattern)
        {
            case MatchBindingPatternSyntax binding:
            {
                string type = staticType ?? FletTypeFacts.Any;
                scope.TryAdd(binding.Identifier.Text, new VariableSymbol(0, true, VariableStorage.Local, type, type));
                break;
            }
            case EnumVariantPatternSyntax variantPattern
                when TryResolvePatternVariant(variantPattern, staticType, out EnumBuilder? enumBuilder, out _,
                    out FletEnumVariantDefinition? variant) && enumBuilder is not null && variant is not null:
            {
                int count = Math.Min(variantPattern.PayloadPatterns.Count, variant.PayloadTypes.Count);
                for (int index = 0; index < count; index++)
                {
                    AddPatternBindingSymbols(variantPattern.PayloadPatterns[index],
                        GetResultPayloadType(enumBuilder, variant, index, staticType), scope);
                }
                break;
            }
            case TypePatternSyntax typePattern when !typePattern.Discards:
            {
                string type = typePattern.Type.Name;
                scope.TryAdd(typePattern.Identifier.Text, new VariableSymbol(0, true, VariableStorage.Local, type, type));
                break;
            }
            case RecordPatternSyntax recordPattern
                when TryResolveRecord(recordPattern.TypeName, out RecordBuilder? record) && record is not null:
            {
                string recordType = GetRecordPatternValueType(record, staticType);
                foreach (RecordFieldPatternSyntax field in recordPattern.Fields)
                {
                    if (!TryGetRecordField(record, field.FieldName.Text, out int fieldIndex))
                        continue;
                    string fieldType = GetRecordFieldType(record, fieldIndex, recordType);
                    if (field.Pattern is null)
                    {
                        scope.TryAdd(field.FieldName.Text,
                            new VariableSymbol(0, true, VariableStorage.Local, fieldType, fieldType));
                    }
                    else
                    {
                        AddPatternBindingSymbols(field.Pattern, fieldType, scope);
                    }
                }
                break;
            }
        }
    }

    private void CompileMatch(ExpressionSyntax subject, IReadOnlyList<MatchArmSyntax> arms, TextSpan span,
        bool valueRequired, string? expectedType = null)
    {
        string declaredSubjectType = InferExpressionType(subject);
        // Patterns are resolved against the value type; absence is covered separately, by a `null` arm or `_`, so a
        // nullable enum or record subject can be exhaustive once its null case is handled.
        string subjectType = GetPatternSubjectType(declaredSubjectType, arms);
        bool subjectIsNullable = FletTypeFacts.IsNullableType(declaredSubjectType);
        bool hasWildcard = arms.Any(arm => arm.Wildcard is not null);
        bool hasTrue = arms.Any(arm => IsBooleanPattern(arm, SyntaxKind.TrueKeyword));
        bool hasFalse = arms.Any(arm => IsBooleanPattern(arm, SyntaxKind.FalseKeyword));
        bool exhaustiveBool = declaredSubjectType == FletTypeFacts.Bool && hasTrue && hasFalse;
        bool hasEnum = TryResolveEnum(subjectType, out EnumBuilder? enumBuilder) && enumBuilder is not null;
        HashSet<int> coveredVariants = [];
        HashSet<string> seenPatternKeys = new(StringComparer.Ordinal);
        HashSet<string> seenLiteralPatterns = new(StringComparer.Ordinal);
        bool seenBoolCoverage = false;
        bool analysisSawTrue = false;
        bool analysisSawFalse = false;
        bool seenWildcard = false;
        bool coveredByRecordPattern = false;
        bool coveredByTypePattern = false;
        List<string> seenTypePatterns = [];

        foreach (MatchArmSyntax arm in arms)
        {
            if (seenWildcard)
                Report("FLET1255", "This match arm is unreachable after '_'.", arm.Span);
            else if (coveredByRecordPattern)
                Report("FLET1255", "This match arm is unreachable after a record pattern that matches every value.",
                    arm.Span);
            else if (coveredByTypePattern)
                Report("FLET1255", "This match arm is unreachable after a type pattern that matches every value.",
                    arm.Span);
            if (arm.Wildcard is not null)
            {
                if (seenWildcard)
                    Report("FLET1255", "Duplicate wildcard match arm.", arm.Span);
                seenWildcard = true;
                continue;
            }
            if (arm.Pattern is not null && GetLiteralPatternKey(arm) is string literalKey)
            {
                if (seenBoolCoverage)
                    Report("FLET1255", "This literal arm is unreachable after complete Bool coverage.", arm.Span);
                if (!seenLiteralPatterns.Add(literalKey))
                    Report("FLET1255", "Duplicate literal match arm.", arm.Span);
                analysisSawTrue |= IsBooleanPattern(arm, SyntaxKind.TrueKeyword);
                analysisSawFalse |= IsBooleanPattern(arm, SyntaxKind.FalseKeyword);
                seenBoolCoverage |= analysisSawTrue && analysisSawFalse;
                continue;
            }
            if (arm.VariantPattern is RecordPatternSyntax recordPattern)
            {
                if (ValidateRecordPattern(recordPattern, subjectType, topLevel: true))
                {
                    if (!seenPatternKeys.Add(GetNestedPatternKey(recordPattern)))
                        Report("FLET1255", "Duplicate record pattern match arm.", arm.Span);
                    coveredByRecordPattern |= IsIrrefutablePattern(recordPattern, subjectType);
                }
                continue;
            }
            if (arm.VariantPattern is TypePatternSyntax typePattern)
            {
                if (ValidateTypePattern(typePattern, subjectType, topLevel: true))
                {
                    string patternType = typePattern.Type.Name;
                    // A later type the earlier one already accepts can never reach its arm: Boss after Enemy.
                    if (seenTypePatterns.FirstOrDefault(earlier => IsTypeAssignableTo(patternType, earlier)) is
                        { } covering)
                    {
                        Report("FLET1255", covering == patternType
                            ? $"Type '{patternType}' is matched by an earlier arm already."
                            : $"This arm is unreachable: every '{patternType}' is a '{covering}', which an earlier " +
                              "arm matches. Put the more specific type first.",
                            arm.Span);
                    }
                    seenTypePatterns.Add(patternType);
                    coveredByTypePattern |= IsIrrefutableTypePattern(typePattern, subjectType);
                }
                continue;
            }
            if (arm.VariantPattern is not EnumVariantPatternSyntax variantPattern)
                continue;
            if (!TryResolvePatternVariant(variantPattern, subjectType, out EnumBuilder? patternEnum,
                    out int variantIndex, out FletEnumVariantDefinition? variant))
            {
                if (variantPattern.EnumName is null && !hasEnum)
                    Report("FLET1111", "A bare identifier is not a match pattern for this subject type.", arm.Span);
                else
                    Report("FLET1253", "The match pattern does not name a variant of the subject enum.", arm.Span);
                continue;
            }
            if (patternEnum is not null && subjectType != FletTypeFacts.Any &&
                !(TryResolveEnum(GetMatchEnumTypeName(subjectType), out EnumBuilder? subjectEnum) &&
                  ReferenceEquals(subjectEnum, patternEnum)))
            {
                Report("FLET1253", $"Enum '{patternEnum.Name}' is not the subject type '{subjectType}'.", arm.Span);
                continue;
            }
            if (variant is null)
                continue;
            ValidateNestedPatterns(variantPattern, patternEnum!, variant, subjectType);
            string patternKey = GetPatternKey(patternEnum!, variantPattern);
            if (!seenPatternKeys.Add(patternKey) || coveredVariants.Contains(variantIndex))
                Report("FLET1255", $"Enum variant '{patternEnum!.Name}.{variant.Name}' is matched more than once or " +
                    "is unreachable after a covering arm.", arm.Span);
            if (variantPattern.PayloadPatterns.Count != variant.PayloadTypes.Count)
            {
                Report("FLET1256", $"Pattern '{variant.Name}' expects {variant.PayloadTypes.Count} payload pattern(s), " +
                    $"but received {variantPattern.PayloadPatterns.Count}.", arm.Span);
            }
            if (PatternCoversWholeVariant(variantPattern, patternEnum!, variant, subjectType))
                coveredVariants.Add(variantIndex);
        }

        bool nullCovered = !subjectIsNullable || arms.Any(IsNullPattern);
        bool exhaustiveEnum = hasEnum && nullCovered && coveredVariants.Count == enumBuilder!.Variants.Count;
        bool exhaustiveRecord = coveredByRecordPattern && nullCovered;
        bool exhaustiveType = coveredByTypePattern && nullCovered;
        if (!hasWildcard && !exhaustiveBool && !exhaustiveEnum && !exhaustiveRecord && !exhaustiveType)
        {
            if (hasEnum)
            {
                string[] missing = enumBuilder!.Variants.Select((variant, index) => (variant, index))
                    .Where(item => !coveredVariants.Contains(item.index))
                    .Select(item => item.variant.Name)
                    .Concat(nullCovered ? [] : ["null"]).ToArray();
                Report("FLET1254", $"Match on '{declaredSubjectType}' is not exhaustive; missing: " +
                    string.Join(", ", missing) + ".", span);
            }
            else if (coveredByRecordPattern || coveredByTypePattern)
                Report("FLET1254", $"Match on '{declaredSubjectType}' is not exhaustive; missing: null.", span);
            else if (seenTypePatterns.Count > 0)
                Report("FLET1250", "A match on types requires '_': Froglet classes are open, with no sealed " +
                    "hierarchy, so arms cannot list every subclass. Add a '_' arm, or use an enum for a closed set " +
                    "of cases.", span);
            else
                Report("FLET1250", "A match requires '_' unless a Bool subject covers both true and false.", span);
        }

        string? resultType = FletTypeFacts.Never;
        if (valueRequired)
        {
            for (int armIndex = 0; armIndex < arms.Count; armIndex++)
            {
                MatchArmSyntax arm = arms[armIndex];
                if (arm.Value is null)
                    continue;
                string armType = InferMatchArmValueType(subject, arms, armIndex, declaredSubjectType);
                string? joined = FindIfExpressionType(resultType!, armType);
                if (joined is null)
                {
                    Report("FLET1251", $"Match expression arms have incompatible types '{resultType}' and '{armType}'.",
                        arm.Span);
                    resultType = FletTypeFacts.Any;
                }
                else
                    resultType = joined;
            }
        }

        CompileExpression(subject);
        if (!hasWildcard && exhaustiveBool)
            EmitTypeCheck(FletTypeFacts.Bool, subject.Span);
        else if (!hasWildcard && (exhaustiveEnum || exhaustiveRecord || exhaustiveType))
            EmitTypeCheck(declaredSubjectType, subject.Span);

        List<int> endJumps = [];
        List<int> previousFailures = [];
        bool seenTrue = false;
        bool seenFalse = false;
        bool hasUnconditional = false;
        bool nullHandled = !subjectIsNullable;
        HashSet<int> matchedVariants = [];
        for (int armIndex = 0; armIndex < arms.Count; armIndex++)
        {
            MatchArmSyntax arm = arms[armIndex];
            foreach (int failure in previousFailures)
                PatchJump(failure, _instructions.Count);
            previousFailures.Clear();

            seenTrue |= IsBooleanPattern(arm, SyntaxKind.TrueKeyword);
            seenFalse |= IsBooleanPattern(arm, SyntaxKind.FalseKeyword);
            bool boolFinal = !hasWildcard && exhaustiveBool && seenTrue && seenFalse &&
                (IsBooleanPattern(arm, SyntaxKind.TrueKeyword) || IsBooleanPattern(arm, SyntaxKind.FalseKeyword));
            bool enumFinal = false;
            if (hasEnum && arm.VariantPattern is EnumVariantPatternSyntax enumPattern &&
                TryResolvePatternVariant(enumPattern, subjectType, out EnumBuilder? armEnum, out int armVariantIndex,
                    out FletEnumVariantDefinition? armVariant) && armEnum is not null && armVariant is not null &&
                PatternCoversWholeVariant(enumPattern, armEnum, armVariant, subjectType))
            {
                matchedVariants.Add(armVariantIndex);
                // Only once absence has been ruled out can covering every variant stand in for a test.
                enumFinal = exhaustiveEnum && nullHandled && matchedVariants.Count == enumBuilder!.Variants.Count;
            }
            bool recordFinal = exhaustiveRecord && nullHandled && arm.VariantPattern is RecordPatternSyntax armRecord &&
                IsIrrefutablePattern(armRecord, subjectType);
            bool typeFinal = exhaustiveType && nullHandled && arm.VariantPattern is TypePatternSyntax armType &&
                IsIrrefutableTypePattern(armType, subjectType);
            bool unconditional = arm.Wildcard is not null || boolFinal || enumFinal || recordFinal || typeFinal;
            if (!unconditional)
            {
                if (arm.VariantPattern is TypePatternSyntax typePattern)
                {
                    CompilePatternTests(typePattern, subjectIsNullable ? declaredSubjectType : subjectType, [],
                        previousFailures);
                }
                else if (arm.VariantPattern is RecordPatternSyntax recordPattern)
                {
                    CompilePatternTests(recordPattern, subjectIsNullable ? declaredSubjectType : subjectType, [],
                        previousFailures);
                }
                else if (arm.VariantPattern is EnumVariantPatternSyntax variantPattern && hasEnum)
                {
                    CompileEnumPatternTests(variantPattern, enumBuilder!, subjectType, [], previousFailures, arm.Span);
                }
                else if (arm.VariantPattern is EnumVariantPatternSyntax openSubjectPattern)
                {
                    // An open/Any subject has no closed enum metadata. Variant patterns still resolve
                    // from their explicit type and are checked at runtime.
                    if (TryResolvePatternVariant(openSubjectPattern, null,
                            out EnumBuilder? explicitEnum, out _, out _) && explicitEnum is not null)
                        CompileEnumPatternTests(openSubjectPattern, explicitEnum, null, [], previousFailures, arm.Span);
                    else
                    {
                        Report("FLET1253", "A variant pattern requires an explicit or inferred enum type.", arm.Span);
                        Emit(OpCode.Duplicate, arm.Span);
                        Emit(OpCode.Pop, arm.Span);
                        previousFailures.Add(EmitJump(OpCode.Jump, arm.Span));
                    }
                }
                else if (arm.Wildcard is null)
                {
                    Emit(OpCode.Duplicate, arm.Span);
                    CompileExpression(arm.Pattern!);
                    Emit(OpCode.Equal, arm.Span);
                    previousFailures.Add(EmitJump(OpCode.JumpIfFalse, arm.Span));
                }
            }
            else
            {
                hasUnconditional = true;
            }

            Dictionary<string, VariableSymbol>? narrowing =
                CreateMatchNarrowingScope(subject, declaredSubjectType, arms, armIndex);
            if (narrowing is not null)
                _scopes.Add(narrowing);
            _scopes.Add(new Dictionary<string, VariableSymbol>(StringComparer.Ordinal));
            if (arm.VariantPattern is EnumVariantPatternSyntax bindingPattern &&
                TryResolvePatternVariant(bindingPattern, hasEnum ? subjectType : null, out EnumBuilder? bindingEnum,
                    out _, out FletEnumVariantDefinition? bindingVariant) && bindingEnum is not null &&
                bindingVariant is not null)
            {
                if (!unconditional && !hasEnum)
                    CompileEnumPatternTests(bindingPattern, bindingEnum, subjectType, [], [], arm.Span);
                BindEnumPattern(bindingPattern, bindingEnum, bindingVariant, subjectType, [], arm.Span);
            }
            else if (arm.VariantPattern is RecordPatternSyntax bindingRecord)
            {
                BindPattern(bindingRecord, subjectType, []);
            }
            else if (arm.VariantPattern is TypePatternSyntax bindingType)
            {
                BindPattern(bindingType, subjectType, []);
            }
            Emit(OpCode.Pop, arm.Span);
            if (arm.Body is not null)
                CompileBlockStatement(arm.Body);
            else if (valueRequired && arm.Value is not null)
            {
                CompileExpression(arm.Value, expectedType ?? resultType);
                EmitIfNumericWidening(InferExpressionType(arm.Value), resultType, arm.Value.Span);
            }
            else if (!valueRequired && arm.Value is not null)
                CompileExpressionStatement(new ExpressionStatementSyntax(arm.Value));
            endJumps.Add(EmitJump(OpCode.Jump, arm.Span));
            PopScope();
            if (narrowing is not null)
                PopScope();
            nullHandled |= IsNullPattern(arm);
        }
        foreach (int failure in previousFailures)
            PatchJump(failure, _instructions.Count);

        if (!hasUnconditional && !exhaustiveEnum && !exhaustiveBool && !exhaustiveRecord)
        {
            // Reached only for a diagnosed non-exhaustive match; keep the bytecode stack balanced.
            Emit(OpCode.Pop, span);
            if (valueRequired)
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
        }
        foreach (int jump in endJumps)
            PatchJump(jump, _instructions.Count);
    }

    private static string GetPatternSubjectType(string subjectType, IReadOnlyList<MatchArmSyntax> arms) =>
        FletTypeFacts.GetNonNullableTypeName(subjectType);

    private static bool IsNullPattern(MatchArmSyntax arm) =>
        arm.Pattern is LiteralExpressionSyntax { LiteralToken.Kind: SyntaxKind.NullKeyword };

    private bool TryResolvePatternVariant(EnumVariantPatternSyntax pattern, string? inferredEnumName,
        out EnumBuilder? enumBuilder, out int variantIndex, out FletEnumVariantDefinition? variant)
    {
        enumBuilder = null;
        string? enumName = pattern.EnumName?.Text ?? inferredEnumName;
        if (enumName is null || !TryResolveEnum(enumName, out enumBuilder) || enumBuilder is null)
        {
            variantIndex = -1;
            variant = null;
            return false;
        }
        variantIndex = enumBuilder.Variants.FindIndex(candidate => candidate.Name == pattern.VariantName.Text);
        variant = variantIndex >= 0 ? enumBuilder.Variants[variantIndex] : null;
        return variant is not null;
    }

    private bool PatternCoversWholeVariant(EnumVariantPatternSyntax pattern, EnumBuilder enumBuilder,
        FletEnumVariantDefinition variant, string? subjectType)
    {
        if (pattern.PayloadPatterns.Count != variant.PayloadTypes.Count)
            return false;
        for (int index = 0; index < pattern.PayloadPatterns.Count; index++)
        {
            if (!IsIrrefutablePattern(pattern.PayloadPatterns[index],
                    GetResultPayloadType(enumBuilder, variant, index, subjectType)))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Whether a pattern matches every value of its static type: a binding, <c>_</c>, or a record pattern on a value
    /// statically of that record whose field patterns all do too.
    /// </summary>
    private bool IsIrrefutablePattern(MatchPatternSyntax pattern, string? staticType)
    {
        if (pattern is MatchWildcardPatternSyntax or MatchBindingPatternSyntax)
            return true;
        if (pattern is TypePatternSyntax typePattern)
            return IsIrrefutableTypePattern(typePattern, staticType);
        if (pattern is not RecordPatternSyntax recordPattern ||
            !TryResolveRecord(recordPattern.TypeName, out RecordBuilder? record) || record is null ||
            !IsStaticallyRecord(staticType, record))
        {
            return false;
        }
        string recordType = GetRecordPatternValueType(record, staticType);
        foreach (RecordFieldPatternSyntax field in recordPattern.Fields)
        {
            if (field.Pattern is null)
                continue;
            if (!TryGetRecordField(record, field.FieldName.Text, out int fieldIndex) ||
                !IsIrrefutablePattern(field.Pattern, GetRecordFieldType(record, fieldIndex, recordType)))
                return false;
        }
        return true;
    }

    private static string GetPatternKey(EnumBuilder enumBuilder, EnumVariantPatternSyntax pattern) =>
        enumBuilder.Name + "." + pattern.VariantName.Text + "(" +
        string.Join(",", pattern.PayloadPatterns.Select(GetNestedPatternKey)) + ")";

    private static string GetNestedPatternKey(MatchPatternSyntax pattern) => pattern switch
    {
        MatchWildcardPatternSyntax or MatchBindingPatternSyntax => "_",
        MatchLiteralPatternSyntax literal => "literal:" + (literal.Expression switch
        {
            LiteralExpressionSyntax value => value.LiteralToken.Text,
            UnaryExpressionSyntax unary => unary.OperatorToken.Text +
                (unary.Operand is LiteralExpressionSyntax operand ? operand.LiteralToken.Text : string.Empty),
            _ => literal.Expression.Kind.ToString()
        }),
        EnumVariantPatternSyntax variant => (variant.EnumName?.Text ?? string.Empty) + "." +
            variant.VariantName.Text + "(" + string.Join(",", variant.PayloadPatterns.Select(GetNestedPatternKey)) + ")",
        TypePatternSyntax type => "type:" + type.Type.Name,
        RecordPatternSyntax record => "record:" + record.TypeName + "{" + string.Join(",", record.Fields
            .OrderBy(field => field.FieldName.Text, StringComparer.Ordinal)
            .Select(field => field.FieldName.Text + ":" +
                (field.Pattern is null ? "_" : GetNestedPatternKey(field.Pattern)))) + "}",
        _ => pattern.Kind.ToString()
    };

    /// <summary>Validates the record patterns nested in an enum variant pattern's payload.</summary>
    private void ValidateNestedPatterns(EnumVariantPatternSyntax pattern, EnumBuilder enumBuilder,
        FletEnumVariantDefinition variant, string? subjectType)
    {
        int count = Math.Min(pattern.PayloadPatterns.Count, variant.PayloadTypes.Count);
        for (int index = 0; index < count; index++)
            ValidateNestedPattern(pattern.PayloadPatterns[index], GetResultPayloadType(enumBuilder, variant, index,
                subjectType));
    }

    private void ValidateNestedPattern(MatchPatternSyntax pattern, string? staticType)
    {
        switch (pattern)
        {
            case RecordPatternSyntax record:
                ValidateRecordPattern(record, staticType, topLevel: false);
                break;
            case TypePatternSyntax typePattern:
                ValidateTypePattern(typePattern, staticType, topLevel: false);
                break;
            case EnumVariantPatternSyntax variantPattern
                when TryResolvePatternVariant(variantPattern, staticType, out EnumBuilder? nestedEnum, out _,
                    out FletEnumVariantDefinition? nestedVariant) &&
                    nestedEnum is not null && nestedVariant is not null:
                ValidateNestedPatterns(variantPattern, nestedEnum, nestedVariant, staticType);
                break;
        }
    }

    private void CompileEnumPatternTests(EnumVariantPatternSyntax pattern, EnumBuilder enumBuilder,
        string? subjectType, IReadOnlyList<MatchPathStep> payloadPath, List<int> failures, TextSpan span)
    {
        int variantIndex = enumBuilder.Variants.FindIndex(variant => variant.Name == pattern.VariantName.Text);
        if (variantIndex < 0)
        {
            Report("FLET1253", $"Enum '{enumBuilder.Name}' has no variant '{pattern.VariantName.Text}'.", pattern.Span);
            return;
        }
        EmitLoadMatchPath(payloadPath, pattern.Span);
        EmitEnumInstruction(OpCode.IsEnumVariant, enumBuilder.Id, variantIndex, pattern.Span);
        failures.Add(EmitJump(OpCode.JumpIfFalse, pattern.Span));
        FletEnumVariantDefinition variant = enumBuilder.Variants[variantIndex];
        int count = Math.Min(pattern.PayloadPatterns.Count, variant.PayloadTypes.Count);
        for (int index = 0; index < count; index++)
        {
            MatchPatternSyntax child = pattern.PayloadPatterns[index];
            string payloadType = GetResultPayloadType(enumBuilder, variant, index, subjectType);
            CompilePatternTests(child, payloadType, [.. payloadPath, MatchPathStep.Payload(index)], failures);
        }
    }

    /// <summary>Emits the tests a nested pattern makes on the value at <paramref name="path"/>.</summary>
    private void CompilePatternTests(MatchPatternSyntax pattern, string? staticType,
        IReadOnlyList<MatchPathStep> path, List<int> failures)
    {
        switch (pattern)
        {
            case MatchLiteralPatternSyntax literal:
                EmitLoadMatchPath(path, literal.Span);
                CompileExpression(literal.Expression, staticType);
                Emit(OpCode.Equal, literal.Span);
                failures.Add(EmitJump(OpCode.JumpIfFalse, literal.Span));
                break;
            case EnumVariantPatternSyntax nested:
                if (TryResolvePatternVariant(nested, staticType, out EnumBuilder? nestedEnum, out _, out _) &&
                    nestedEnum is not null)
                    CompileEnumPatternTests(nested, nestedEnum, staticType, path, failures, nested.Span);
                else
                    Report("FLET1253", "Nested enum pattern does not match the payload type.", nested.Span);
                break;
            case RecordPatternSyntax record:
                CompileRecordPatternTests(record, staticType, path, failures);
                break;
            case TypePatternSyntax typePattern when !IsIrrefutableTypePattern(typePattern, staticType):
                EmitLoadMatchPath(path, typePattern.Span);
                Emit(OpCode.TypeIs,
                    AddConstant(FletValue.FromString(EncodeRuntimeTypeName(_currentModule, typePattern.Type.Name))),
                    typePattern.Span);
                failures.Add(EmitJump(OpCode.JumpIfFalse, typePattern.Span));
                break;
        }
    }

    private void BindEnumPattern(EnumVariantPatternSyntax pattern, EnumBuilder enumBuilder,
        FletEnumVariantDefinition variant, string? subjectType, IReadOnlyList<MatchPathStep> payloadPath,
        TextSpan span)
    {
        int count = Math.Min(pattern.PayloadPatterns.Count, variant.PayloadTypes.Count);
        for (int index = 0; index < count; index++)
        {
            BindPattern(pattern.PayloadPatterns[index], GetResultPayloadType(enumBuilder, variant, index, subjectType),
                [.. payloadPath, MatchPathStep.Payload(index)]);
        }
    }

    /// <summary>Binds the names a nested pattern introduces to the values at <paramref name="path"/>.</summary>
    private void BindPattern(MatchPatternSyntax pattern, string? staticType, IReadOnlyList<MatchPathStep> path)
    {
        switch (pattern)
        {
            case MatchBindingPatternSyntax binding:
                BindMatchName(binding.Identifier, staticType ?? FletTypeFacts.Any, path);
                break;
            case EnumVariantPatternSyntax nested
                when TryResolvePatternVariant(nested, staticType, out EnumBuilder? nestedEnum, out _,
                    out FletEnumVariantDefinition? nestedVariant) &&
                    nestedEnum is not null && nestedVariant is not null:
                BindEnumPattern(nested, nestedEnum, nestedVariant, staticType, path, nested.Span);
                break;
            case RecordPatternSyntax record:
                BindRecordPattern(record, staticType, path);
                break;
            case TypePatternSyntax typePattern when !typePattern.Discards:
                BindMatchName(typePattern.Identifier, typePattern.Type.Name, path);
                break;
        }
    }

    private void BindMatchName(SyntaxToken identifier, string type, IReadOnlyList<MatchPathStep> path)
    {
        if (_scopes[^1].ContainsKey(identifier.Text))
        {
            Report("FLET1201", $"Pattern binding '{identifier.Text}' is already declared.", identifier.Span);
            return;
        }
        EmitLoadMatchPath(path, identifier.Span);
        // A payload read is dynamic to the typed tiers — GetEnumPayload names no variant — while the pattern knows
        // the variant and so the payload's type: `Ok(value)` of a Result<Int, String> binds an Int. Said with a check
        // (one that cannot fail on a well-typed value), the binding is an Int on typed IL and in C too.
        if (path.Count > 0 && !path[^1].IsRecordField && UnboxedPayloadType(type) is { } payloadType)
            EmitTypeCheck(payloadType, identifier.Span);
        if (_currentFunction is not null)
        {
            int slot = _currentFunction.NextLocalSlot++;
            _scopes[^1].Add(identifier.Text, new VariableSymbol(slot, true, VariableStorage.Local, type, type));
            Emit(OpCode.StoreLocal, slot, identifier.Span);
        }
        else
        {
            int slot = _globalNames.Count;
            _globalNames.Add($"$match:{identifier.Text}:{slot}");
            _scopes[^1].Add(identifier.Text, new VariableSymbol(slot, true, VariableStorage.Global, type, type));
            Emit(OpCode.StoreGlobal, slot, identifier.Span);
        }
    }

    private void EmitLoadMatchPath(IReadOnlyList<MatchPathStep> path, TextSpan span)
    {
        Emit(OpCode.Duplicate, span);
        foreach (MatchPathStep step in path)
        {
            if (step.IsRecordField)
                EmitRecordInstruction(OpCode.GetRecordField, step.Index, step.RecordId, span);
            else
                Emit(OpCode.GetEnumPayload, step.Index, span);
        }
    }

    private void ValidateRealTimeMatch(ExpressionSyntax subject, IReadOnlyList<MatchArmSyntax> arms,
        HashSet<int> visitedFunctions)
    {
        ValidateRealTimeExpression(subject, visitedFunctions);
        if (arms.Any(arm => arm.Pattern is not null) &&
            TryResolveReceiverClass(subject, out ClassBuilder? equalityClass) && equalityClass is not null &&
            equalityClass.Methods.TryGetValue("equals", out MethodBuilder? equalsMethod) &&
            equalsMethod.Implementation is not null)
        {
            ValidateRealTimeFunction(equalsMethod.Implementation, visitedFunctions);
        }
        foreach (MatchArmSyntax arm in arms)
        {
            if (arm.Value is not null)
                ValidateRealTimeExpression(arm.Value, visitedFunctions);
            if (arm.Body is not null)
                ValidateRealTimeStatement(arm.Body, visitedFunctions);
        }
    }

    private static string? GetLiteralPatternKey(MatchArmSyntax arm) => arm.Pattern switch
    {
        LiteralExpressionSyntax literal => $"{literal.LiteralToken.Kind}:{literal.LiteralToken.Value}",
        UnaryExpressionSyntax unary when unary.Operand is LiteralExpressionSyntax literal =>
            $"{unary.OperatorToken.Kind}:{literal.LiteralToken.Value}",
        _ => null
    };

    private static bool IsBooleanPattern(MatchArmSyntax arm, SyntaxKind kind) =>
        arm.Pattern is LiteralExpressionSyntax literal && literal.LiteralToken.Kind == kind;
}
