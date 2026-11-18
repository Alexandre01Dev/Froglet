using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private string InferMatchExpressionType(IReadOnlyList<MatchArmSyntax> arms)
    {
        string? result = FletTypeFacts.Never;
        foreach (MatchArmSyntax arm in arms)
        {
            if (arm.Value is not null)
                result = FindIfExpressionType(result!, InferExpressionType(arm.Value));
            if (result is null)
                return FletTypeFacts.Any;
        }
        return result;
    }

    private void CompileMatch(ExpressionSyntax subject, IReadOnlyList<MatchArmSyntax> arms, TextSpan span,
        bool valueRequired)
    {
        bool hasWildcard = arms.Any(arm => arm.Wildcard is not null);
        bool hasTrue = arms.Any(arm => IsBooleanPattern(arm, SyntaxKind.TrueKeyword));
        bool hasFalse = arms.Any(arm => IsBooleanPattern(arm, SyntaxKind.FalseKeyword));
        bool exhaustiveBool = InferExpressionType(subject) == FletTypeFacts.Bool && hasTrue && hasFalse;
        if (!hasWildcard && !exhaustiveBool)
            Report("FLET1250", "A match requires '_' unless a Bool subject covers both true and false.", span);

        string? resultType = FletTypeFacts.Never;
        if (valueRequired)
        {
            foreach (MatchArmSyntax arm in arms)
            {
                string armType = InferExpressionType(arm.Value!);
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
        // Inferred types of mutable gradual locals can be stale. Check before relying on Bool exhaustiveness.
        if (!hasWildcard && exhaustiveBool)
            EmitTypeCheck(FletTypeFacts.Bool, subject.Span);
        List<int> endJumps = [];
        bool seenTrue = false;
        bool seenFalse = false;
        bool hasUnconditional = false;
        foreach (MatchArmSyntax arm in arms)
        {
            seenTrue |= IsBooleanPattern(arm, SyntaxKind.TrueKeyword);
            seenFalse |= IsBooleanPattern(arm, SyntaxKind.FalseKeyword);
            bool unconditional = arm.Wildcard is not null ||
                (!hasWildcard && exhaustiveBool && seenTrue && seenFalse &&
                 (IsBooleanPattern(arm, SyntaxKind.TrueKeyword) || IsBooleanPattern(arm, SyntaxKind.FalseKeyword)));
            int next = -1;
            if (!unconditional)
            {
                Emit(OpCode.Duplicate, arm.Span);
                CompileExpression(arm.Pattern!);
                Emit(OpCode.Equal, arm.Span);
                next = EmitJump(OpCode.JumpIfFalse, arm.Span);
            }
            else
                hasUnconditional = true;
            Emit(OpCode.Pop, arm.Span);
            if (arm.Body is not null)
                CompileBlockStatement(arm.Body);
            else if (valueRequired)
            {
                CompileExpression(arm.Value!);
                EmitIfNumericWidening(InferExpressionType(arm.Value!), resultType, arm.Value!.Span);
            }
            else
                CompileExpressionStatement(new ExpressionStatementSyntax(arm.Value!));
            endJumps.Add(EmitJump(OpCode.Jump, arm.Span));
            if (next >= 0)
                PatchJump(next, _instructions.Count);
        }
        if (!hasUnconditional)
        {
            // Reached only for a diagnosed non-exhaustive match; keep the bytecode stack balanced.
            Emit(OpCode.Pop, span);
            if (valueRequired)
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
        }
        foreach (int jump in endJumps)
            PatchJump(jump, _instructions.Count);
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

    private static bool IsBooleanPattern(MatchArmSyntax arm, SyntaxKind kind) =>
        arm.Pattern is LiteralExpressionSyntax literal && literal.LiteralToken.Kind == kind;
}
