using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private void RegisterBuiltInResultEnum()
    {
        EnumBuilder resultEnum = EnumBuilder.CreateResult(_enumBuilders.Count, _modules[_sourceGraph.Entry]);
        _enumBuilders.Add(resultEnum);
        foreach (ModuleState module in _modules.Values)
            module.Enums.Add(FletTypeFacts.Result, resultEnum);
    }

    private bool TryGetResultConstructorVariant(CallExpressionSyntax call, out int variantIndex)
    {
        variantIndex = -1;
        if (call.Target is not NameExpressionSyntax name ||
            name.IdentifierToken.Text is not ("Ok" or "Err") ||
            TryLookupVariable(name.IdentifierToken.Text, out _) ||
            TryResolveFunction(name.IdentifierToken.Text, out _) ||
            TryResolveClass(name.IdentifierToken.Text, out _) ||
            TryResolveRecord(name.IdentifierToken.Text, out _) ||
            TryResolveNativeFunction(name.IdentifierToken.Text, out _))
        {
            return false;
        }

        variantIndex = name.IdentifierToken.Text == "Ok" ? 0 : 1;
        return true;
    }

    private string InferResultConstructorType(CallExpressionSyntax call)
    {
        string payloadType = call.Arguments.Count == 0
            ? FletTypeFacts.Any
            : InferExpressionType(call.Arguments[0]);
        return call.Target is NameExpressionSyntax { IdentifierToken.Text: "Ok" }
            ? FletTypeFacts.MakeResultType(payloadType, FletTypeFacts.Any)
            : FletTypeFacts.MakeResultType(FletTypeFacts.Any, payloadType);
    }

    private string InferResultPropagationType(ExpressionSyntax expression) =>
        FletTypeFacts.TryGetResultTypes(InferExpressionType(expression), out string successType, out _)
            ? successType
            : FletTypeFacts.Any;

    private void CompileResultConstructor(CallExpressionSyntax call, int variantIndex, string? expectedType)
    {
        call = RejectNamedArguments(call, "Ok and Err constructors take one positional payload.");
        if (call.Arguments.Count != 1)
        {
            Report("FLET1253", $"{(variantIndex == 0 ? "Ok" : "Err")} expects exactly one payload argument, " +
                $"but received {call.Arguments.Count}.", call.Span);
        }

        string expectedPayloadType = FletTypeFacts.Any;
        string expectedSuccessType = FletTypeFacts.Any;
        string expectedErrorType = FletTypeFacts.Any;
        bool hasExpectedResult = expectedType is not null &&
            !FletTypeFacts.IsNullableType(expectedType) &&
            FletTypeFacts.TryGetResultTypes(expectedType, out expectedSuccessType, out expectedErrorType);
        if (hasExpectedResult)
            expectedPayloadType = variantIndex == 0 ? expectedSuccessType : expectedErrorType;

        if (call.Arguments.Count > 0)
        {
            ExpressionSyntax payload = call.Arguments[0];
            CompileExpression(payload, hasExpectedResult ? expectedPayloadType : null);
            string actualType = InferExpressionType(payload);
            if (hasExpectedResult)
            {
                ValidateTypeCompatibility(actualType, expectedPayloadType, "Result payload",
                    variantIndex == 0 ? "Ok" : "Err", payload.Span);
                EmitIfNumericWidening(actualType, expectedPayloadType, payload.Span);
                EmitTypeCheck(expectedPayloadType, payload.Span);
            }
            else
            {
                expectedPayloadType = actualType;
            }
            for (int index = 1; index < call.Arguments.Count; index++)
            {
                CompileValueArgument(call.Arguments[index]);
                Emit(OpCode.Pop, call.Arguments[index].Span);
            }
        }
        else
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
        }

        EnumBuilder resultEnum = _currentModule.Enums[FletTypeFacts.Result];
        EmitEnumInstruction(OpCode.MakeEnum, resultEnum.Id, variantIndex, call.Span);
    }

    private void CompileResultPropagation(ResultPropagationExpressionSyntax propagation)
    {
        string operandType = InferExpressionType(propagation.Expression);
        bool isDynamic = operandType == FletTypeFacts.Any;
        string successType = FletTypeFacts.Any;
        string errorType = FletTypeFacts.Any;
        string enclosingErrorType = FletTypeFacts.Any;
        bool hasResultType = !FletTypeFacts.IsNullableType(operandType) &&
            FletTypeFacts.TryGetResultTypes(operandType, out successType, out errorType);

        if (_currentFunction?.ReturnType is null ||
            FletTypeFacts.IsNullableType(_currentFunction.ReturnType.Name) ||
            !FletTypeFacts.TryGetResultTypes(_currentFunction.ReturnType.Name,
                out _, out enclosingErrorType))
        {
            Report("FLET1268", "Postfix '?' requires an enclosing function with an explicit Result<T, E> return type.",
                propagation.QuestionToken.Span);
        }

        if (!hasResultType && !isDynamic)
        {
            Report("FLET1268", $"Postfix '?' requires a Result<T, E> operand, but found '{operandType}'.",
                propagation.Expression.Span);
        }
        else if (hasResultType && _currentFunction?.ReturnType is not null &&
                 FletTypeFacts.TryGetResultTypes(_currentFunction.ReturnType.Name,
                     out _, out enclosingErrorType) &&
                 !IsTypeAssignableTo(errorType, enclosingErrorType))
        {
            Report("FLET1269", $"Cannot propagate error type '{errorType}' into enclosing Result error type " +
                $"'{enclosingErrorType}'.", propagation.QuestionToken.Span);
        }

        CompileExpression(propagation.Expression);
        if (hasResultType)
            EmitTypeCheck(operandType, propagation.Expression.Span);
        else if (isDynamic)
            EmitTypeCheck(FletTypeFacts.MakeResultType("Any?", "Any?"), propagation.Expression.Span);

        EnumBuilder resultEnum = _currentModule.Enums[FletTypeFacts.Result];
        Emit(OpCode.Duplicate, propagation.Span);
        EmitEnumInstruction(OpCode.IsEnumVariant, resultEnum.Id, 1, propagation.Span);
        int continueWithSuccess = EmitJump(OpCode.JumpIfFalse, propagation.Span);

        Emit(OpCode.GetEnumPayload, 0, propagation.Span);
        if (_currentFunction?.ReturnType is not null &&
            FletTypeFacts.TryGetResultTypes(_currentFunction.ReturnType.Name, out _, out enclosingErrorType))
        {
            EmitTypeCheck(enclosingErrorType, propagation.Span);
        }
        EmitEnumInstruction(OpCode.MakeEnum, resultEnum.Id, 1, propagation.Span);
        EmitDeferredScopes(0);
        EmitFinallyScopes(0);
        Emit(OpCode.Return, propagation.Span);

        PatchJump(continueWithSuccess, _instructions.Count);
        Emit(OpCode.GetEnumPayload, 0, propagation.Span);
        // The operand met its Result<T, E> contract above, so its Ok payload is a T: said in the code too, so the
        // typed tiers hold `parse(a)?` as a T rather than a dynamic value (UnboxedPayloadType).
        if (hasResultType && UnboxedPayloadType(successType) is { } success)
            EmitTypeCheck(success, propagation.Span);
    }

    private static string GetMatchEnumTypeName(string typeName) =>
        FletTypeFacts.TryGetResultTypes(typeName, out _, out _)
            ? FletTypeFacts.Result
            : GenericTypeNames.GetBaseName(typeName);

    private string GetResultPayloadType(EnumBuilder enumBuilder, FletEnumVariantDefinition variant,
        int payloadIndex, string? subjectType)
    {
        if (enumBuilder.IsBuiltInResult && subjectType is not null &&
            FletTypeFacts.TryGetResultTypes(subjectType, out string successType, out string errorType))
        {
            return variant.Name == "Ok" ? successType : errorType;
        }

        return GetEnumPayloadType(enumBuilder, variant, payloadIndex, subjectType);
    }
}
