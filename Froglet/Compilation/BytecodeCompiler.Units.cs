using Froglet.Lexing;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private static bool IsDimensionalType(string typeName) =>
        typeName is FletTypeFacts.Duration or FletTypeFacts.Angle or FletTypeFacts.Length;

    private bool ValidateUnitBinaryOperator(BinaryExpressionSyntax binary, string leftType, string rightType)
    {
        if (!IsDimensionalType(leftType) && !IsDimensionalType(rightType))
            return false;
        if (leftType == FletTypeFacts.Any || rightType == FletTypeFacts.Any)
            return false;

        SyntaxKind operatorKind = binary.OperatorToken.Kind;
        bool isEquality = operatorKind is SyntaxKind.EqualsEqualsToken or SyntaxKind.BangEqualsToken;
        bool isComparison = operatorKind is SyntaxKind.LessToken or SyntaxKind.LessOrEqualsToken or
            SyntaxKind.GreaterToken or SyntaxKind.GreaterOrEqualsToken;
        bool matchingDimensions = leftType == rightType && IsDimensionalType(leftType);

        if (isEquality || isComparison)
        {
            if (matchingDimensions)
            {
                ReportKnownLengthUnitMismatch(binary, leftType, rightType);
                return true;
            }

            Report(
                "FLET1246",
                $"Operator '{binary.OperatorToken.Text}' cannot mix dimensional types '{leftType}' and '{rightType}'.",
                binary.Span);
            return true;
        }

        bool isAddOrSubtract = operatorKind is SyntaxKind.PlusToken or SyntaxKind.MinusToken;
        if (isAddOrSubtract && matchingDimensions)
        {
            ReportKnownLengthUnitMismatch(binary, leftType, rightType);
            return true;
        }

        bool leftIsScalar = FletTypeFacts.IsNumericType(leftType);
        bool rightIsScalar = FletTypeFacts.IsNumericType(rightType);
        bool isMultiply = operatorKind == SyntaxKind.StarToken;
        bool isDivide = operatorKind == SyntaxKind.SlashToken;
        bool validScale = isMultiply && (IsDimensionalType(leftType) && rightIsScalar ||
                                         leftIsScalar && IsDimensionalType(rightType)) ||
                          isDivide && IsDimensionalType(leftType) && rightIsScalar;
        if (validScale)
            return true;

        string expected = isAddOrSubtract
            ? "matching dimensional values"
            : "a dimensional value scaled by a number";
        Report(
            "FLET1247",
            $"Operator '{binary.OperatorToken.Text}' requires {expected}; found '{leftType}' and '{rightType}'.",
            binary.Span);
        return true;
    }

    private static bool TryInferDimensionalBinaryType(
        BinaryExpressionSyntax binary,
        string leftType,
        string rightType,
        out string resultType)
    {
        resultType = FletTypeFacts.Any;
        if (!IsDimensionalType(leftType) && !IsDimensionalType(rightType))
            return false;
        if (leftType == FletTypeFacts.Any || rightType == FletTypeFacts.Any)
            return true;

        bool sameDimension = leftType == rightType && IsDimensionalType(leftType);
        bool isAddOrSubtract = binary.OperatorToken.Kind is SyntaxKind.PlusToken or SyntaxKind.MinusToken;
        if (sameDimension && isAddOrSubtract)
        {
            resultType = leftType;
            return true;
        }

        bool leftIsScalar = FletTypeFacts.IsNumericType(leftType);
        bool rightIsScalar = FletTypeFacts.IsNumericType(rightType);
        if (binary.OperatorToken.Kind == SyntaxKind.StarToken &&
            (IsDimensionalType(leftType) && rightIsScalar || leftIsScalar && IsDimensionalType(rightType)))
        {
            resultType = IsDimensionalType(leftType) ? leftType : rightType;
            return true;
        }
        if (binary.OperatorToken.Kind == SyntaxKind.SlashToken && IsDimensionalType(leftType) && rightIsScalar)
        {
            resultType = leftType;
            return true;
        }

        return true;
    }

    private void ReportKnownLengthUnitMismatch(
        BinaryExpressionSyntax binary,
        string leftType,
        string rightType)
    {
        if (leftType != FletTypeFacts.Length || rightType != FletTypeFacts.Length ||
            !TryGetKnownLengthUnit(binary.Left, out LengthUnit leftUnit) ||
            !TryGetKnownLengthUnit(binary.Right, out LengthUnit rightUnit) ||
            leftUnit == rightUnit)
        {
            return;
        }

        Report(
            "FLET1246",
            $"Length operations require matching units, but found '{new Length(0, leftUnit).UnitText}' and " +
            $"'{new Length(0, rightUnit).UnitText}'.",
            binary.Span);
    }

    private bool TryGetKnownLengthUnit(ExpressionSyntax expression, out LengthUnit unit)
    {
        switch (expression)
        {
            case LiteralExpressionSyntax
            {
                Value: UnitLiteralTokenValue
                {
                    Dimension: UnitLiteralDimension.Length
                } literal
            }:
                unit = literal.Unit switch
                {
                    "px" => LengthUnit.Px,
                    "em" => LengthUnit.Em,
                    "rem" => LengthUnit.Rem,
                    "vw" => LengthUnit.Vw,
                    "vh" => LengthUnit.Vh,
                    "%" => LengthUnit.Percent,
                    "fr" => LengthUnit.Fr,
                    _ => throw new InvalidOperationException($"Unknown length unit '{literal.Unit}'.")
                };
                return true;
            case ParenthesizedExpressionSyntax parenthesized:
                return TryGetKnownLengthUnit(parenthesized.Expression, out unit);
            case UnaryExpressionSyntax unary:
                return TryGetKnownLengthUnit(unary.Operand, out unit);
            case NameExpressionSyntax name when
                TryLookupVariable(name.IdentifierToken.Text, out VariableSymbol? symbol) &&
                symbol is { IsReadOnly: true, KnownLengthUnit: not null }:
                unit = symbol.KnownLengthUnit.Value;
                return true;
            case BinaryExpressionSyntax binary when InferExpressionType(binary) == FletTypeFacts.Length:
                if (TryGetKnownLengthUnit(binary.Left, out unit))
                    return true;
                if (binary.OperatorToken.Kind == SyntaxKind.StarToken &&
                    TryGetKnownLengthUnit(binary.Right, out unit))
                {
                    return true;
                }
                unit = default;
                return false;
            default:
                unit = default;
                return false;
        }
    }

    private static LengthUnit GetLengthUnit(string unit) => unit switch
    {
        "px" => LengthUnit.Px,
        "em" => LengthUnit.Em,
        "rem" => LengthUnit.Rem,
        "vw" => LengthUnit.Vw,
        "vh" => LengthUnit.Vh,
        "%" => LengthUnit.Percent,
        "fr" => LengthUnit.Fr,
        _ => throw new InvalidOperationException($"Unknown length unit '{unit}'.")
    };

    private static FletValue ToUnitLiteralValue(UnitLiteralTokenValue literal) => literal.Dimension switch
    {
        UnitLiteralDimension.Length => FletValue.FromLength(
            new Length(literal.NormalizedValue, GetLengthUnit(literal.Unit))),
        UnitLiteralDimension.Duration or UnitLiteralDimension.Angle => FletValue.FromFloat(literal.NormalizedValue),
        _ => throw new InvalidOperationException($"Unknown unit dimension '{literal.Dimension}'.")
    };
}
