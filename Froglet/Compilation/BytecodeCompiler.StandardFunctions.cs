using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// The standard-library globals of FROGLET_SPEC.md §13. Most stay ordinary native calls and only gain checks
/// and a static type their interface cannot state: <c>min</c>, <c>max</c> and <c>clamp</c> take the promoted
/// type of their arguments, as arithmetic does. <c>panic</c> and <c>assert</c> compile to
/// <c>throw Error(code, message)</c>, so neither backend learns anything new and <c>assert</c> evaluates its
/// message only when it fails.
/// </summary>
internal sealed partial class BytecodeCompiler
{
    internal bool ParallelEnabled { get; init; } = true;

    /// <summary>
    /// Compiles the call of a standard function that does not take the plain native path. Returns false for the
    /// others, and for a call with the wrong number of arguments, which has already been reported.
    /// </summary>
    private bool TryCompileStandardFunctionCall(CallExpressionSyntax call, NativeFunctionDescriptor function)
    {
        int count = call.Arguments.Count;
        if (count < function.MinimumArguments || count > function.MaximumArguments)
            return false;

        // Embed the project's limit in its bytecode, including the generated std.parallel module.
        // Do not change process-wide thread settings shared with other compilations.
        if (!ParallelEnabled && count == 0 && function.QualifiedName == "std.cpuCount")
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(1)), call.Span);
            return true;
        }

        switch (function.StandardFunction)
        {
            case FletStandardFunction.Panic:
                ValidateNativeFunctionArguments(call, function);
                CompileStandardThrow(
                    FletStandardFunctions.PanicCode,
                    call.Arguments[0],
                    defaultMessage: null,
                    call.Span);
                return true;
            case FletStandardFunction.Assert:
                ValidateNativeFunctionArguments(call, function);
                CompileAssert(call);
                return true;
            case FletStandardFunction.Range:
                ValidateStandardRangeArguments(call);
                // The loop's runtime check on each bound, so range reports what for (i in a..b) reports.
                foreach (ExpressionSyntax argument in call.Arguments)
                {
                    CompileExpression(argument);
                    EmitTypeCheck(FletTypeFacts.Int, argument.Span);
                }
                _instructions.Add(new Instruction(
                    OpCode.CallNative,
                    function.Id,
                    count,
                    call.Span,
                    _currentModule.Source.SourceIndex));
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// <c>assert(condition, message)</c>: the condition is checked as a Bool, and only when it is false is the
    /// message evaluated and thrown. The call's value is <c>null</c>, as for any Void native.
    /// </summary>
    private void CompileAssert(CallExpressionSyntax call)
    {
        ExpressionSyntax condition = call.Arguments[0];
        CompileExpression(condition);
        EmitTypeCheck(FletTypeFacts.Bool, condition.Span);
        int jumpToFailure = EmitJump(OpCode.JumpIfFalse, call.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
        int jumpToEnd = EmitJump(OpCode.Jump, call.Span);
        PatchJump(jumpToFailure, _instructions.Count);
        CompileStandardThrow(
            FletStandardFunctions.AssertionCode,
            call.Arguments.Count == 2 ? call.Arguments[1] : null,
            FletStandardFunctions.DefaultAssertionMessage,
            call.Span);
        PatchJump(jumpToEnd, _instructions.Count);
    }

    /// <summary>
    /// <c>throw Error(code, message)</c>, with the message checked as a String exactly as an <c>Error</c>
    /// constructor argument is. Like a <c>throw</c> expression, it leaves nothing on the stack.
    /// </summary>
    private void CompileStandardThrow(string code, ExpressionSyntax? message, string? defaultMessage, TextSpan span)
    {
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromString(code)), span);
        if (message is null)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromString(defaultMessage!)), span);
        }
        else
        {
            CompileExpression(message);
            EmitTypeCheck(FletTypeFacts.String, message.Span);
        }
        Emit(OpCode.CreateError, 2, span);
        Emit(OpCode.Throw, span);
    }

    /// <summary>
    /// The checks a standard function needs beyond its declared parameter types. Returns true when it replaced
    /// the generic native-argument check, false when that check applies unchanged.
    /// </summary>
    private bool TryValidateStandardFunctionArguments(CallExpressionSyntax call, NativeFunctionDescriptor function)
    {
        switch (function.StandardFunction)
        {
            case FletStandardFunction.Length:
                if (call.Arguments.Count == 1)
                {
                    string type = InferExpressionType(call.Arguments[0]);
                    if (!HasStandardLength(type))
                    {
                        Report(
                            "FLET1216",
                            $"len expects a String or a collection, but received '{type}'.",
                            call.Arguments[0].Span);
                    }
                }
                return true;
            case FletStandardFunction.Min:
            case FletStandardFunction.Max:
                ValidateStandardExtremeArguments(call, function.Name);
                return true;
            case FletStandardFunction.Range:
                ValidateStandardRangeArguments(call);
                return true;
            default:
                return false;
        }
    }

    private void ValidateStandardExtremeArguments(CallExpressionSyntax call, string name)
    {
        if (call.Arguments.Count == 2)
        {
            foreach (ExpressionSyntax argument in call.Arguments)
            {
                string type = InferExpressionType(argument);
                if (!IsStandardNumber(type))
                {
                    Report(
                        "FLET1216",
                        $"{name} expects two numbers, but received '{type}'.",
                        argument.Span);
                }
            }
            return;
        }
        if (call.Arguments.Count != 1)
            return;

        string collectionType = InferExpressionType(call.Arguments[0]);
        if (collectionType == FletTypeFacts.Any ||
            TryGetStandardElementType(collectionType, out string elementType) && IsStandardNumber(elementType))
        {
            return;
        }
        Report(
            "FLET1216",
            $"{name} with one argument expects a List, Set or Deque of numbers, but received '{collectionType}'.",
            call.Arguments[0].Span);
    }

    private void ValidateStandardRangeArguments(CallExpressionSyntax call)
    {
        string[] roles = ["start", "end", "step"];
        for (int index = 0; index < call.Arguments.Count && index < roles.Length; index++)
            ValidateRangeInteger(call.Arguments[index], roles[index]);
        if (call.Arguments.Count == 3 && call.Arguments[2] is LiteralExpressionSyntax { Value: long step } && step == 0)
            Report("FLET1221", "A range step cannot be zero.", call.Arguments[2].Span);
    }

    /// <summary>
    /// The static type of a standard call whose interface cannot state it. <c>min</c>, <c>max</c> and
    /// <c>clamp</c> return one of their arguments, promoted as arithmetic promotes them (§5), so
    /// <c>min(1, 2.5)</c> is a Float and <c>min(a, b)</c> of two Ints is an Int.
    /// </summary>
    private string InferNativeCallType(CallExpressionSyntax call, NativeFunctionDescriptor function)
    {
        if (HasReifiedTypeParameters(function))
            return InferReifiedNativeCallType(call, function, null);
        string declared = function.ReturnTypeName ?? FletTypeFacts.Any;
        return function.StandardFunction switch
        {
            FletStandardFunction.Min or FletStandardFunction.Max when call.Arguments.Count == 2 =>
                PromoteStandardArgumentTypes(call.Arguments),
            FletStandardFunction.Min or FletStandardFunction.Max when call.Arguments.Count == 1 =>
                TryGetStandardElementType(InferExpressionType(call.Arguments[0]), out string element) &&
                FletTypeFacts.TryGetNumericType(element, out _)
                    ? element
                    : FletTypeFacts.Number,
            FletStandardFunction.Clamp when call.Arguments.Count == 3 => PromoteStandardArgumentTypes(call.Arguments),
            _ => declared
        };
    }

    /// <summary>The arithmetic promotion of every argument's type, or Number when there is no concrete one.</summary>
    private string PromoteStandardArgumentTypes(IReadOnlyList<ExpressionSyntax> arguments)
    {
        string result = InferExpressionType(arguments[0]);
        if (!FletTypeFacts.TryGetNumericType(result, out _))
            return FletTypeFacts.Number;
        for (int index = 1; index < arguments.Count; index++)
        {
            string next = InferExpressionType(arguments[index]);
            if (!FletTypeFacts.TryPromoteNumericTypes(result, next, out FletNumericType? promoted))
                return FletTypeFacts.Number;
            result = FletTypeFacts.GetPromotedTypeName(result, next, promoted!);
        }
        return result;
    }

    private bool IsStandardNumber(string type) =>
        type == FletTypeFacts.Any || IsTypeAssignableTo(type, FletTypeFacts.Number);

    /// <summary>The element type of a List, read-only List view, Set or Deque — the collections min and max fold.</summary>
    private static bool TryGetStandardElementType(string type, out string elementType)
    {
        elementType = FletTypeFacts.Any;
        if (FletTypeFacts.IsNullableType(type))
            return false;
        if (type == FletTypeFacts.List)
            return true;
        if (!FletTypeFacts.IsMapType(type) && FletTypeFacts.TryGetListElementType(type, out elementType))
            return true;
        return IsIterableElementCollection(type, out elementType);
    }

    /// <summary>Whether a static type has the <c>length</c> that <c>len</c> reads.</summary>
    private static bool HasStandardLength(string type)
    {
        if (type == FletTypeFacts.Any)
            return true;
        if (FletTypeFacts.IsNullableType(type))
            return false;
        return FletTypeFacts.GetRuntimeTypeName(type) is FletTypeFacts.String or FletTypeFacts.List or
            FletTypeFacts.Map or FletTypeFacts.Set or FletTypeFacts.Deque or FletTypeFacts.PriorityQueue ||
            FletTypeFacts.IsReadOnlyListType(type) || FletTypeFacts.IsReadOnlyMapType(type);
    }
}
