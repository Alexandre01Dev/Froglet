using Froglet.Bytecode;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private readonly FletEdition _edition;

    private void CompileIfExpression(IfExpressionSyntax conditional)
    {
        bool isStrict = _edition == FletEdition.Strict || _currentModule.Source.SyntaxTree.IsStrict;
        if (isStrict)
        {
            ValidateIfExpressionCondition(conditional.Condition);
        }
        ConditionBinding? binding = CompileCondition(conditional.Condition);
        if (isStrict)
        {
            EmitTypeCheck(FletTypeFacts.Bool, conditional.Condition.Span);
        }
        string thenType = InferIfThenType(conditional, binding);
        string elseType = InferExpressionType(conditional.ElseExpression);
        string? resultType = FindIfExpressionType(thenType, elseType);
        if (resultType is null)
        {
            Report("FLET1299", $"If expression branches have incompatible types '{thenType}' and '{elseType}'. " +
                "Both branches must produce a common type.", conditional.Span);
        }

        int jumpToElse = EmitJump(OpCode.JumpIfFalse, conditional.Condition.Span);
        PushIfThenScope(binding);
        CompileExpression(conditional.ThenExpression);
        PopIfThenScope(binding);
        EmitIfNumericWidening(thenType, resultType, conditional.ThenExpression.Span);
        int jumpToEnd = EmitJump(OpCode.Jump, conditional.Span);

        PatchJump(jumpToElse, _instructions.Count);
        CompileExpression(conditional.ElseExpression);
        EmitIfNumericWidening(elseType, resultType, conditional.ElseExpression.Span);
        // The branches can leave values the typed tiers hold in different representations — a class and null, an
        // Int and an Int?, or one String read from a String? local behind a null test and one typed String — which
        // they unify by converting on each edge into the join. A fall-through has no edge of its own to convert on,
        // so the else branch jumps to the join too. The Froglet types alone cannot tell when the representations
        // differ (a smart cast gives both branches the type String), so it always does, unless it never ends.
        if (thenType != FletTypeFacts.Never && elseType != FletTypeFacts.Never)
            PatchJump(EmitJump(OpCode.Jump, conditional.Span), _instructions.Count);
        PatchJump(jumpToEnd, _instructions.Count);
    }

    private void ValidateIfExpressionCondition(ExpressionSyntax condition)
    {
        string type = InferExpressionType(condition);
        if (type is not (FletTypeFacts.Bool or FletTypeFacts.Never))
        {
            Report("FLET1801", $"An if expression condition must be Bool in strict code, but found '{type}'.",
                condition.Span);
        }
    }

    private string InferIfExpressionType(IfExpressionSyntax conditional)
    {
        ConditionBinding? binding = GetNonNullConditionBinding(conditional.Condition);
        if (conditional.Condition is IsExpressionSyntax { BindingIdentifier: { } identifier } typeTest)
        {
            // Inference needs the type of the binding but does not allocate its eventual bytecode slot.
            binding = new ConditionBinding(identifier.Text,
                new VariableSymbol(0, false, VariableStorage.Local, null, typeTest.Type.Name));
        }
        string thenType = InferIfThenType(conditional, binding);
        string elseType = InferExpressionType(conditional.ElseExpression);
        return FindIfExpressionType(thenType, elseType) ?? FletTypeFacts.Any;
    }

    private string InferIfThenType(IfExpressionSyntax conditional, ConditionBinding? binding)
    {
        PushIfThenScope(binding);
        string type = InferExpressionType(conditional.ThenExpression);
        PopIfThenScope(binding);
        return type;
    }

    private void PushIfThenScope(ConditionBinding? binding)
    {
        if (binding is not null)
        {
            _scopes.Add(new Dictionary<string, VariableSymbol>(StringComparer.Ordinal)
            {
                [binding.Name] = binding.Symbol
            });
        }
    }

    private void PopIfThenScope(ConditionBinding? binding)
    {
        if (binding is not null)
        {
            PopScope();
        }
    }

    private static string? FindIfExpressionType(string thenType, string elseType)
    {
        if (thenType == elseType || elseType == FletTypeFacts.Never)
        {
            return thenType;
        }
        if (thenType == FletTypeFacts.Never)
        {
            return elseType;
        }
        if (thenType == FletTypeFacts.Void || elseType == FletTypeFacts.Void)
        {
            return null;
        }
        if (thenType == FletTypeFacts.Null || elseType == FletTypeFacts.Null)
        {
            string valueType = thenType == FletTypeFacts.Null ? elseType : thenType;
            return FletTypeFacts.IsNullableType(valueType) ? valueType : $"{valueType}?";
        }

        string thenValue = FletTypeFacts.GetNonNullableTypeName(thenType);
        string elseValue = FletTypeFacts.GetNonNullableTypeName(elseType);
        string? commonValue = FindIfBranchValueType(thenValue, elseValue);
        return commonValue is not null && (thenType != thenValue || elseType != elseValue)
            ? $"{commonValue}?"
            : commonValue;
    }

    private static string? FindIfBranchValueType(string left, string right)
    {
        if (left == right)
        {
            return left;
        }
        if (FletTypeFacts.TryGetResultTypes(left, out string leftSuccessType, out string leftErrorType) &&
            FletTypeFacts.TryGetResultTypes(right, out string rightSuccessType, out string rightErrorType))
        {
            string? successType = FindIfBranchValueType(leftSuccessType, rightSuccessType);
            string? errorType = FindIfBranchValueType(leftErrorType, rightErrorType);
            return successType is not null && errorType is not null
                ? FletTypeFacts.MakeResultType(successType, errorType)
                : null;
        }
        if (TryJoinCovariantInstances(left, right, out string? joinedInstance))
        {
            return joinedInstance;
        }
        if (left == FletTypeFacts.Any || right == FletTypeFacts.Any)
        {
            return FletTypeFacts.Any;
        }
        if (FletTypeFacts.IsNumericType(left) && FletTypeFacts.IsNumericType(right))
        {
            if (left == FletTypeFacts.Number || right == FletTypeFacts.Number)
            {
                return FletTypeFacts.Number;
            }
            if (FletTypeFacts.TryPromoteNumericTypes(left, right, out FletNumericType? numericType))
            {
                string target = FletTypeFacts.GetPromotedTypeName(left, right, numericType!);
                if (FletTypeFacts.IsTypeAssignableTo(left, target) && FletTypeFacts.IsTypeAssignableTo(right, target))
                {
                    return target;
                }
            }
        }
        return null;
    }

    private void EmitIfNumericWidening(string branchType, string? resultType, TextSpan span)
    {
        if (resultType is null ||
            !FletTypeFacts.TryGetNumericType(FletTypeFacts.GetNonNullableTypeName(branchType),
                out FletNumericType? source) ||
            !FletTypeFacts.TryGetNumericType(FletTypeFacts.GetNonNullableTypeName(resultType),
                out FletNumericType? target) ||
            source == target)
        {
            return;
        }

        if (target!.IsFloatingPoint)
        {
            // VM type checks do not coerce numeric payloads; a float operation widens the selected value.
            int skipWidening = -1;
            if (FletTypeFacts.IsNullableType(branchType))
            {
                Emit(OpCode.Duplicate, span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
                Emit(OpCode.NotEqual, span);
                skipWidening = EmitJump(OpCode.JumpIfFalse, span);
            }
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromFloat(1)), span);
            Emit(OpCode.Multiply, span);
            if (skipWidening >= 0)
            {
                PatchJump(skipWidening, _instructions.Count);
            }
        }
        EmitTypeCheck(resultType, span);
    }
}
