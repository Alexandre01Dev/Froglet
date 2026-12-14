using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Futures and async functions natively: the four future opcodes and a Future's native methods, as calls into the
/// runtime's section of the same name (froglet-rt.h). A Future is a dynamic value, a counted cell of the runtime's
/// Future class; the AsyncLowerer already made every <c>await</c> a closure attached with FutureThen, so nothing
/// here resumes a frame: a continuation is an ordinary function value the runtime's queue calls later.
/// </summary>
internal sealed partial class CFunctionEmitter
{
    /// <summary>Whether the unit builds or awaits a Future, so its entry point binds the Result variants and settles.</summary>
    internal bool UsesFutures { get; private set; }

    private bool? TryEmitFutureInstruction(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        switch (instruction.OpCode)
        {
            case OpCode.CreateFuture:
            {
                UsesFutures = true;
                string scratch = Scratch(depth);
                _body.Append("    froglet_move(&").Append(scratch).AppendLine(", froglet_future_new(status));");
                EmitStatusCheck();
                return TryStoreOwnedFromScratch(index, depth, scratch, out reason);
            }

            case OpCode.CompletedFuture:
            {
                UsesFutures = true;
                if (!TryDynamicOperand(state, depth - 1, out string? payload, out reason))
                    return false;
                string scratch = Scratch(depth - 1);
                ForgetObjectSlotsFrom(depth - 1);
                _body.Append("    froglet_move(&").Append(scratch).Append(", froglet_future_completed(").Append(payload)
                    .Append(", ").Append(instruction.Operand == 1 ? "true" : "false").AppendLine(", status));");
                EmitStatusCheck();
                return TryStoreOwnedFromScratch(index, depth - 1, scratch, out reason);
            }

            case OpCode.CompleteFuture or OpCode.FutureThen:
            {
                UsesFutures = true;
                if (!TryDynamicOperand(state, depth - 2, out string? future, out reason) ||
                    !TryDynamicOperand(state, depth - 1, out string? operand, out reason))
                    return false;
                _body.Append("    ").Append(instruction.OpCode == OpCode.CompleteFuture
                        ? "froglet_future_complete("
                        : "froglet_future_then(")
                    .Append(future).Append(", ").Append(operand).AppendLine(", status);");
                EmitStatusCheck();
                return true;
            }

            case OpCode.CallNativeMethod when IsFutureMethod(instruction, state, depth):
                return TryEmitFutureMethod(index, instruction, state, depth, out reason);

            // std.workers: CFunctionEmitter.Workers.cs.
            default:
                return TryEmitWorkerInstruction(index, instruction, state, depth, out reason);
        }
    }

    /// <summary>
    /// then, detach and cancel on a receiver typed Future, or on one only known at runtime (then on an Any is the
    /// native then the virtual machine dispatches to a Future; the runtime fails as it does on anything else).
    /// </summary>
    private bool IsFutureMethod(Instruction instruction, FlowState state, int depth)
    {
        if (module.Constants[instruction.Operand].Kind != FletValueKind.String)
            return false;
        string name = module.Constants[instruction.Operand].AsString();
        int receiverDepth = depth - instruction.Operand2 - 1;
        if (receiverDepth < 0)
            return false;
        string? receiver = Effective(state, receiverDepth).DynamicTypeName;
        bool future = receiver is not null && FletTypeFacts.IsFutureTypeName(receiver.TrimEnd('?'));
        bool unknown = receiver is null || receiver == FletTypeFacts.Any || receiver == FletTypeFacts.Any + "?";
        return (name, instruction.Operand2) switch
        {
            ("then", 1) => future || unknown,
            ("detach", 0) or ("cancel", 0) => future,
            _ => false
        };
    }

    private bool TryEmitFutureMethod(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        UsesFutures = true;
        string name = module.Constants[instruction.Operand].AsString();
        int receiverDepth = depth - instruction.Operand2 - 1;
        if (!TryDynamicOperand(state, receiverDepth, out string? future, out reason))
            return false;
        switch (name)
        {
            case "then":
            {
                if (!TryDynamicOperand(state, depth - 1, out string? callback, out reason))
                    return false;
                _body.Append("    froglet_future_then(").Append(future).Append(", ").Append(callback)
                    .AppendLine(", status);");
                EmitStatusCheck();
                return StoreNothing(index, receiverDepth, out reason);
            }
            case "detach":
                // Lets the Future run unawaited; a failure is still reported, as nothing observed it.
                return StoreNothing(index, receiverDepth, out reason);
            default:
                return TryStore(index, receiverDepth, $"froglet_future_cancel({future}, status)", IlValueType.Boolean,
                    owned: false, out reason);
        }
    }

    /// <summary>The result of a method that returns nothing: null where the lowering keeps a slot for it.</summary>
    private bool StoreNothing(int index, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (pushed.IsVoid)
        {
            ForgetSlot(depth);
            return true;
        }
        return TryStore(index, depth, "froglet_null()", IlValueType.Null, owned: false, out reason);
    }

    /// <summary>A slot as a dynamic value, borrowed: what the runtime's Future calls take.</summary>
    private bool TryDynamicOperand(FlowState state, int depth, out string? value, out FletCFallbackReason? reason)
    {
        value = null;
        if (!TryPeek(state, depth, out string? slot, out reason))
            return false;
        return TryConvert(slot!, Effective(state, depth), IlValueType.Dynamic, out value, out reason);
    }

    /// <summary>A check against a Future contract: a Future of the runtime's class, or null where it is nullable.</summary>
    private bool? TryEmitFutureCheck(string expectedName, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        bool nullable = expectedName.EndsWith('?');
        if (!FletTypeFacts.IsFutureTypeName(nullable ? expectedName[..^1] : expectedName))
            return null;
        if (!TryDynamicOperand(state, depth - 1, out string? value, out reason))
            return false;
        _body.Append("    if (!froglet_is_future(").Append(value).Append(')')
            .Append(nullable ? $" && {value}.kind != FROGLET_NULL" : string.Empty).AppendLine(") {");
        _body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected a value of type '")
            .Append(module.GetDisplayTypeName(expectedName).Replace("\"", "\\\"", StringComparison.Ordinal))
            .AppendLine("'.\");");
        _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
        _body.AppendLine("    }");
        return true;
    }
}
