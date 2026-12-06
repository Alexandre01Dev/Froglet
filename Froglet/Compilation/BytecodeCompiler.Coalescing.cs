using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private bool RejectUnsupportedCoalescingAssignment(
        ExpressionSyntax target, SyntaxToken operatorToken, ExpressionSyntax expression, bool valueRequired)
    {
        if (operatorToken.Kind != SyntaxKind.QuestionQuestionEqualsToken)
            return false;

        Report("FLET1236", "The '??=' operator supports optional variables only, not indexed values or members.",
            operatorToken.Span);
        CompileExpression(target);
        Emit(OpCode.Pop, target.Span);
        CompileExpression(expression);
        if (!valueRequired)
            Emit(OpCode.Pop, expression.Span);
        return true;
    }

    private void ValidateCoalescingOperands(BinaryExpressionSyntax binary, string leftType, string rightType)
    {
        if (leftType is FletTypeFacts.Null or FletTypeFacts.Any)
        {
            return;
        }
        if (!FletTypeFacts.IsNullableType(leftType))
        {
            Report("FLET1236", $"The left side of '??' must be optional, but found '{leftType}'.", binary.Left.Span);
            return;
        }

        string expectedType = CanCoalescingFallbackBeNull(rightType)
            ? leftType
            : FletTypeFacts.GetNonNullableTypeName(leftType);
        if (!IsTypeAssignableTo(rightType, expectedType))
        {
            Report("FLET1215", $"The fallback of '??' must be assignable to '{expectedType}', but found '{rightType}'.",
                binary.Right.Span);
        }
    }

    private string InferCoalescingType(BinaryExpressionSyntax binary)
    {
        string leftType = InferCoalescingLeftType(binary.Left);
        if (leftType == FletTypeFacts.Null)
        {
            return InferExpressionType(binary.Right);
        }
        if (!FletTypeFacts.IsNullableType(leftType))
        {
            // A dynamic left side may supply the result; a known non-optional left is diagnosed separately.
            return leftType;
        }

        string rightType = InferExpressionType(binary.Right);
        if (rightType == FletTypeFacts.Any)
        {
            return FletTypeFacts.Any; // A dynamic fallback does not guarantee a non-null result.
        }
        string valueType = FletTypeFacts.GetNonNullableTypeName(leftType);
        return CanCoalescingFallbackBeNull(rightType) ? $"{valueType}?" : valueType;
    }

    /// <summary>
    /// The non-optional type a <c>left ?? right</c> with an optional left is known to produce, when the code should
    /// say so with a check on each path: the inferred type is the left's value type (the fallback cannot be null
    /// and is not dynamic) and that type is a number, a Bool or a String — the values the typed tiers hold
    /// unboxed, and whose check on an already-matching value cannot fail. Null otherwise.
    /// </summary>
    private static string? CoalescedValueType(string leftType, string inferred)
    {
        string valueType = FletTypeFacts.GetNonNullableTypeName(leftType);
        if (inferred != valueType || FletTypeFacts.IsNullableType(inferred))
            return null;
        return FletTypeFacts.IsNumericType(valueType) || valueType is FletTypeFacts.Bool or FletTypeFacts.String
            ? valueType
            : null;
    }

    /// <summary>
    /// A payload's static type when the typed tiers hold it unboxed and a check of it is worth emitting: a concrete
    /// number, a Bool or a String. Null for anything else, a nullable or a type parameter included.
    /// </summary>
    private static string? UnboxedPayloadType(string type) =>
        type is FletTypeFacts.Bool or FletTypeFacts.String ||
        (type != FletTypeFacts.Number && FletTypeFacts.TryGetNumericType(type, out _))
            ? type
            : null;

    private static bool CanCoalescingFallbackBeNull(string type) =>
        type == FletTypeFacts.Null || FletTypeFacts.IsNullableType(type);
}
