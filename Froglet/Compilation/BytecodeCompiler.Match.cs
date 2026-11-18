using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private string InferMatchExpressionType(ExpressionSyntax subject, IReadOnlyList<MatchArmSyntax> arms)
    {
        string subjectType = InferExpressionType(subject);
        string? result = FletTypeFacts.Never;
        foreach (MatchArmSyntax arm in arms)
        {
            if (arm.Value is not null)
                result = FindIfExpressionType(result!, InferMatchArmValueType(arm, subjectType));
            if (result is null)
                return FletTypeFacts.Any;
        }
        return result;
    }

    private string InferMatchArmValueType(MatchArmSyntax arm, string subjectType)
    {
        _scopes.Add(new Dictionary<string, VariableSymbol>(StringComparer.Ordinal));
        if (arm.VariantPattern is EnumVariantPatternSyntax pattern &&
            TryResolvePatternVariant(pattern, subjectType, out EnumBuilder? enumBuilder, out _,
                out FletEnumVariantDefinition? variant) && enumBuilder is not null && variant is not null)
        {
            AddPatternBindingSymbols(pattern, enumBuilder, variant, _scopes[^1], subjectType);
        }
        string type = InferExpressionType(arm.Value!);
        _scopes.RemoveAt(_scopes.Count - 1);
        return type;
    }

    private void AddPatternBindingSymbols(EnumVariantPatternSyntax pattern, EnumBuilder enumBuilder,
        FletEnumVariantDefinition variant, Dictionary<string, VariableSymbol> scope, string subjectType)
    {
        int count = Math.Min(pattern.PayloadPatterns.Count, variant.PayloadTypes.Count);
        for (int index = 0; index < count; index++)
        {
            MatchPatternSyntax child = pattern.PayloadPatterns[index];
            string type = GetResultPayloadType(enumBuilder, variant, index, subjectType);
            if (child is MatchBindingPatternSyntax binding)
            {
                scope.TryAdd(binding.Identifier.Text, new VariableSymbol(0, true, VariableStorage.Local, type, type));
            }
            else if (child is EnumVariantPatternSyntax nested &&
                     TryResolvePatternVariant(nested, type, out EnumBuilder? nestedEnum, out _,
                         out FletEnumVariantDefinition? nestedVariant) && nestedEnum is not null &&
                     nestedVariant is not null)
            {
                AddPatternBindingSymbols(nested, nestedEnum, nestedVariant, scope, type);
            }
        }
    }

    private void CompileMatch(ExpressionSyntax subject, IReadOnlyList<MatchArmSyntax> arms, TextSpan span,
        bool valueRequired, string? expectedType = null)
    {
        string subjectType = InferExpressionType(subject);
        bool hasWildcard = arms.Any(arm => arm.Wildcard is not null);
        bool hasTrue = arms.Any(arm => IsBooleanPattern(arm, SyntaxKind.TrueKeyword));
        bool hasFalse = arms.Any(arm => IsBooleanPattern(arm, SyntaxKind.FalseKeyword));
        bool exhaustiveBool = subjectType == FletTypeFacts.Bool && hasTrue && hasFalse;
        bool hasEnum = TryResolveEnum(subjectType, out EnumBuilder? enumBuilder) && enumBuilder is not null;
        HashSet<int> coveredVariants = [];
        HashSet<string> seenPatternKeys = new(StringComparer.Ordinal);
        HashSet<string> seenLiteralPatterns = new(StringComparer.Ordinal);
        bool seenBoolCoverage = false;
        bool analysisSawTrue = false;
        bool analysisSawFalse = false;
        bool seenWildcard = false;

        foreach (MatchArmSyntax arm in arms)
        {
            if (seenWildcard)
                Report("FLET1255", "This match arm is unreachable after '_'.", arm.Span);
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
                !string.Equals(patternEnum.Name, GetMatchEnumTypeName(subjectType), StringComparison.Ordinal))
            {
                Report("FLET1253", $"Enum '{patternEnum.Name}' is not the subject type '{subjectType}'.", arm.Span);
                continue;
            }
            if (variant is null)
                continue;
            string patternKey = GetPatternKey(patternEnum!, variantPattern);
            if (!seenPatternKeys.Add(patternKey) || coveredVariants.Contains(variantIndex))
                Report("FLET1255", $"Enum variant '{patternEnum!.Name}.{variant.Name}' is matched more than once or " +
                    "is unreachable after a covering arm.", arm.Span);
            if (variantPattern.PayloadPatterns.Count != variant.PayloadTypes.Count)
            {
                Report("FLET1256", $"Pattern '{variant.Name}' expects {variant.PayloadTypes.Count} payload pattern(s), " +
                    $"but received {variantPattern.PayloadPatterns.Count}.", arm.Span);
            }
            if (PatternCoversWholeVariant(variantPattern, variant))
                coveredVariants.Add(variantIndex);
        }

        bool exhaustiveEnum = hasEnum && coveredVariants.Count == enumBuilder!.Variants.Count;
        if (!hasWildcard && !exhaustiveBool && !exhaustiveEnum)
        {
            if (hasEnum)
            {
                string[] missing = enumBuilder!.Variants.Select((variant, index) => (variant, index))
                    .Where(item => !coveredVariants.Contains(item.index))
                    .Select(item => item.variant.Name).ToArray();
                Report("FLET1254", $"Match on '{enumBuilder.Name}' is not exhaustive; missing: " +
                    string.Join(", ", missing) + ".", span);
            }
            else
                Report("FLET1250", "A match requires '_' unless a Bool subject covers both true and false.", span);
        }

        string? resultType = FletTypeFacts.Never;
        if (valueRequired)
        {
            foreach (MatchArmSyntax arm in arms)
            {
                if (arm.Value is null)
                    continue;
                string armType = InferMatchArmValueType(arm, subjectType);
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
        else if (!hasWildcard && exhaustiveEnum)
            EmitTypeCheck(subjectType, subject.Span);

        List<int> endJumps = [];
        List<int> previousFailures = [];
        bool seenTrue = false;
        bool seenFalse = false;
        bool hasUnconditional = false;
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
                TryResolvePatternVariant(enumPattern, subjectType, out _, out int armVariantIndex,
                    out FletEnumVariantDefinition? armVariant) && armVariant is not null &&
                PatternCoversWholeVariant(enumPattern, armVariant))
            {
                matchedVariants.Add(armVariantIndex);
                enumFinal = exhaustiveEnum && matchedVariants.Count == enumBuilder!.Variants.Count;
            }
            bool unconditional = arm.Wildcard is not null || boolFinal || enumFinal;
            if (!unconditional)
            {
                if (arm.VariantPattern is EnumVariantPatternSyntax variantPattern && hasEnum)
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
            _scopes.RemoveAt(_scopes.Count - 1);
        }
        foreach (int failure in previousFailures)
            PatchJump(failure, _instructions.Count);

        if (!hasUnconditional && !exhaustiveEnum && !exhaustiveBool)
        {
            // Reached only for a diagnosed non-exhaustive match; keep the bytecode stack balanced.
            Emit(OpCode.Pop, span);
            if (valueRequired)
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
        }
        foreach (int jump in endJumps)
            PatchJump(jump, _instructions.Count);
    }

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

    private static bool PatternCoversWholeVariant(EnumVariantPatternSyntax pattern,
        FletEnumVariantDefinition variant) =>
        pattern.PayloadPatterns.Count == variant.PayloadTypes.Count &&
        pattern.PayloadPatterns.All(IsIrrefutablePayloadPattern);

    private static bool IsIrrefutablePayloadPattern(MatchPatternSyntax pattern) =>
        pattern is MatchWildcardPatternSyntax or MatchBindingPatternSyntax;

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
        _ => pattern.Kind.ToString()
    };

    private void CompileEnumPatternTests(EnumVariantPatternSyntax pattern, EnumBuilder enumBuilder,
        string? subjectType, IReadOnlyList<int> payloadPath, List<int> failures, TextSpan span)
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
            List<int> childPath = [.. payloadPath, index];
            if (child is MatchLiteralPatternSyntax literal)
            {
                EmitLoadMatchPath(childPath, child.Span);
                CompileExpression(literal.Expression, payloadType);
                Emit(OpCode.Equal, child.Span);
                failures.Add(EmitJump(OpCode.JumpIfFalse, child.Span));
            }
            else if (child is EnumVariantPatternSyntax nested)
            {
                if (TryResolvePatternVariant(nested, payloadType, out EnumBuilder? nestedEnum,
                        out _, out _) && nestedEnum is not null)
                    CompileEnumPatternTests(nested, nestedEnum, payloadType, childPath, failures, child.Span);
                else
                    Report("FLET1253", "Nested enum pattern does not match the payload type.", child.Span);
            }
        }
    }

    private void BindEnumPattern(EnumVariantPatternSyntax pattern, EnumBuilder enumBuilder,
        FletEnumVariantDefinition variant, string? subjectType, IReadOnlyList<int> payloadPath, TextSpan span)
    {
        int count = Math.Min(pattern.PayloadPatterns.Count, variant.PayloadTypes.Count);
        for (int index = 0; index < count; index++)
        {
            MatchPatternSyntax child = pattern.PayloadPatterns[index];
            string payloadType = GetResultPayloadType(enumBuilder, variant, index, subjectType);
            List<int> childPath = [.. payloadPath, index];
            if (child is MatchBindingPatternSyntax binding)
            {
                if (_scopes[^1].ContainsKey(binding.Identifier.Text))
                {
                    Report("FLET1201", $"Pattern binding '{binding.Identifier.Text}' is already declared.",
                        binding.Span);
                    continue;
                }
                EmitLoadMatchPath(childPath, binding.Span);
                if (_currentFunction is not null)
                {
                    int slot = _currentFunction.NextLocalSlot++;
                    _scopes[^1].Add(binding.Identifier.Text, new VariableSymbol(slot, true,
                        VariableStorage.Local, payloadType, payloadType));
                    Emit(OpCode.StoreLocal, slot, binding.Span);
                }
                else
                {
                    int slot = _globalNames.Count;
                    _globalNames.Add($"$match:{binding.Identifier.Text}:{slot}");
                    _scopes[^1].Add(binding.Identifier.Text, new VariableSymbol(slot, true,
                        VariableStorage.Global, payloadType, payloadType));
                    Emit(OpCode.StoreGlobal, slot, binding.Span);
                }
            }
            else if (child is EnumVariantPatternSyntax nested &&
                     TryResolvePatternVariant(nested, payloadType, out EnumBuilder? nestedEnum,
                         out _, out FletEnumVariantDefinition? nestedVariant) && nestedEnum is not null &&
                     nestedVariant is not null)
            {
                BindEnumPattern(nested, nestedEnum, nestedVariant, payloadType, childPath, span);
            }
        }
    }

    private void EmitLoadMatchPath(IReadOnlyList<int> payloadPath, TextSpan span)
    {
        Emit(OpCode.Duplicate, span);
        foreach (int payloadIndex in payloadPath)
            Emit(OpCode.GetEnumPayload, payloadIndex, span);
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
