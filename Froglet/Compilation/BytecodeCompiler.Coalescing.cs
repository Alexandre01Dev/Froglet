using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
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
        string leftType = InferExpressionType(binary.Left);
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

    private static bool CanCoalescingFallbackBeNull(string type) =>
        type == FletTypeFacts.Null || FletTypeFacts.IsNullableType(type);
}
