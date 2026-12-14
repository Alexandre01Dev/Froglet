using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// std.workers natively (FROGLET_SPEC.md §10.6): the members of Worker, WorkerChannel and WorkerStep as calls into
/// the runtime's workers section (froglet-rt-workers.h). Worker.spawn and the WorkerChannel constructor are entries
/// of <see cref="CNativeFunctions"/>. Every handle is a dynamic value, a counted proxy cell of the runtime's classes;
/// join, send, receive and next make Futures this runtime completes when another thread posts their outcome.
/// </summary>
internal sealed partial class CFunctionEmitter
{
    /// <summary>
    /// Whether the unit is a whole program built with FROGLET_RT_WORKERS (FletCCompiler sets it for a program that
    /// spawns workers or makes channels). Anywhere else a worker's member is refused: the runtime has none.
    /// </summary>
    internal bool WorkersEnabled { get; init; }

    // The generated parallel API immediately snapshots its input into a persistent list.
    // A user function with the same spelling can mutate its input, so it must never get a copy.
    private string? TryParallelSnapshot(int index, int function, string value, IlValueType source, IlValueType target)
    {
        if (module.Functions[function] is not { GeneratedModuleName: "std.parallel",
                Name: "map" or "mapBlocking" or "mapResults" or "mapResultsBlocking" or "forEach" or "forEachBlocking" } ||
            !CValueModel.IsBareList(CValueModel.TryGetListElement(module, target.DynamicTypeName)) ||
            CValueModel.TryGetListElement(module, source.DynamicTypeName) is not { CType: "int64_t" or "bool" or "double" })
            return null;

        UseList(CValueModel.BareListElement);
        string snapshot = $"flet_snapshot{index}";
        Declare(snapshot, "FrogletValue", owned: true);
        _body.Append("    froglet_move(&").Append(snapshot).Append(", froglet_parallel_snapshot(")
            .Append(ListOf(value)).Append(", &").Append(CValueModel.BareListElement.DefinitionName)
            .AppendLine(", status));");
        EmitStatusCheck();
        return snapshot;
    }

    // The blocking gather creates a new list. Only convert a direct result, before it can have aliases.
    private bool IsFreshParallelList(int index) =>
        index > _function.EntryPoint && !_labels.Contains(index) &&
        module.Instructions[index - 1] is { OpCode: OpCode.CallFlet } call &&
        module.Functions[call.Operand] is { GeneratedModuleName: "std.parallel",
            Name: "mapBlocking" or "rangeBlocking" or "allBlocking" };

    // An await receives Result<List<R>, Error> in a generated continuation. The generic
    // body only knows List. Recover R before the result is posted to any continuation.
    private void EmitParallelFutureLayout(int index, int function, string future)
    {
        if (module.Functions[function] is not { GeneratedModuleName: "std.parallel", Name: "map" or "range" or "all" } ||
            index + 1 >= typed.EndPoint || _labels.Contains(index + 1))
            return;

        Instruction next = module.Instructions[index + 1];
        string? list = null;
        if (next.OpCode == OpCode.MakeClosure && index + 2 < typed.EndPoint &&
            module.Instructions[index + 2].OpCode == OpCode.FutureThen &&
            module.Functions[next.Operand].Parameters is [{ TypeName: { } result }] &&
            FletTypeFacts.TryGetResultTypes(result, out string success, out _))
            list = success;
        else if (next.OpCode == OpCode.CheckType &&
                 FletTypeFacts.TryGetFutureType(module.Constants[next.Operand].AsString(), out string awaited))
            list = awaited;

        if (CValueModel.TryGetListElement(module, list) is not { CType: "int64_t" or "bool" or "double" } element)
            return;
        UseList(element);
        _body.Append("    froglet_parallel_future_layout(").Append(future).Append(", &")
            .Append(element.DefinitionName).AppendLine(", status);");
        EmitStatusCheck();
    }

    private static readonly IlValueType WorkerIntType = IntType();

    private static IlValueType IntType()
    {
        FletTypeFacts.TryGetNumericType(FletTypeFacts.Int, out FletNumericType? integer);
        return IlValueType.FromNumeric(integer!);
    }

    private bool? TryEmitWorkerInstruction(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        switch (instruction.OpCode)
        {
            case OpCode.CallNativeMethod when WorkerReceiver(instruction, state, depth) is { } receiver:
                if (!WorkersEnabled)
                    return RefuseWorkerMember(receiver, instruction, out reason);
                return receiver == FletTypeFacts.Worker
                    ? TryEmitWorkerMethod(index, instruction, state, depth, out reason)
                    : TryEmitChannelMethod(index, instruction, state, depth, out reason);

            case OpCode.GetNativeProperty when depth >= 1 && MemberName(instruction) is "value" or "done" &&
                                               IsWorkerStep(Effective(state, depth - 1)):
            {
                if (!WorkersEnabled)
                    return RefuseWorkerMember(FletTypeFacts.WorkerStep, instruction, out reason);
                if (!TryDynamicOperand(state, depth - 1, out string? step, out reason))
                    return false;
                return MemberName(instruction) == "done"
                    ? TryStoreChecked(index, depth - 1, $"froglet_worker_step_done({step}, status)", IlValueType.Boolean,
                        out reason)
                    : TryStoreOwnedCall(index, depth - 1, $"froglet_worker_step_value({step}, status)", out reason);
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// What `for await` reads: a step typed WorkerStep, or the dynamic value its continuation receives. In a unit
    /// without workers no value is a step, and nothing is claimed.
    /// </summary>
    private bool IsWorkerStep(IlValueType type)
    {
        string? name = type.DynamicTypeName?.TrimEnd('?');
        return name == FletTypeFacts.WorkerStep || WorkersEnabled && name == FletTypeFacts.Any;
    }

    /// <summary>Worker or WorkerChannel, for a method call on a receiver of either type; null otherwise.</summary>
    private string? WorkerReceiver(Instruction instruction, FlowState state, int depth)
    {
        int receiverDepth = depth - instruction.Operand2 - 1;
        if (receiverDepth < 0 || Effective(state, receiverDepth).DynamicTypeName is not { } name)
            return null;
        string runtimeName = FletTypeFacts.GetRuntimeTypeName(name.TrimEnd('?'));
        return runtimeName is FletTypeFacts.Worker or FletTypeFacts.WorkerChannel ? runtimeName : null;
    }

    private bool RefuseWorkerMember(string receiver, Instruction instruction, out FletCFallbackReason? reason)
    {
        reason = new FletCFallbackReason("FLETC1530",
            $"The C backend runs {receiver}.{MemberName(instruction)} in a whole program that spawns workers only: a " +
            "single function, a module's native tier or a library has no worker runtime.");
        return false;
    }

    private bool TryEmitWorkerMethod(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        int receiverDepth = depth - instruction.Operand2 - 1;
        if (!TryDynamicOperand(state, receiverDepth, out string? worker, out reason))
            return false;
        switch (MemberName(instruction), instruction.Operand2)
        {
            case ("join", 0):
                UsesFutures = true;
                return TryStoreOwnedCall(index, receiverDepth, $"froglet_worker_join({worker}, status)", out reason);
            case ("joinBlocking", 0):
                return TryStoreOwnedCall(index, receiverDepth, $"froglet_worker_join_blocking({worker}, status)",
                    out reason);
            case ("isRunning", 0):
                return TryStoreChecked(index, receiverDepth, $"froglet_worker_is_running({worker}, status)",
                    IlValueType.Boolean, out reason);
            case ("placement", 0):
                return TryStoreOwnedCall(index, receiverDepth, $"froglet_worker_placement({worker}, status)", out reason);
            case ("tier", 0):
                return TryStoreOwnedCall(index, receiverDepth, $"froglet_worker_tier({worker}, status)", out reason);
            default:
                reason = UnsupportedText($"Worker.{MemberName(instruction)} with {instruction.Operand2} argument(s)");
                return false;
        }
    }

    private bool TryEmitChannelMethod(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        int arguments = instruction.Operand2;
        int receiverDepth = depth - arguments - 1;
        if (!TryDynamicOperand(state, receiverDepth, out string? channel, out reason))
            return false;
        string name = MemberName(instruction);
        switch (name, arguments)
        {
            case ("send" or "sendBlocking", 1 or 2):
            {
                if (!TryDynamicOperand(state, receiverDepth + 1, out string? value, out reason))
                    return false;
                string flags = "0";
                if (arguments == 2)
                {
                    IlValueType flagType = Effective(state, receiverDepth + 2);
                    if (ConversionCanFail(flagType, WorkerIntType))
                    {
                        reason = UnsupportedText($"WorkerChannel.{name} given flags of type '{flagType.DisplayName}'");
                        return false;
                    }
                    if (!TryPeek(state, receiverDepth + 2, out string? rawFlags, out reason) ||
                        !TryConvert(rawFlags!, flagType, WorkerIntType, out string? convertedFlags, out reason))
                        return false;
                    flags = convertedFlags!;
                }
                if (name == "send")
                {
                    UsesFutures = true;
                    return TryStoreOwnedCall(index, receiverDepth,
                        $"froglet_channel_send({channel}, {value}, {flags}, status)", out reason);
                }
                _body.Append("    froglet_channel_send_blocking(").Append(channel).Append(", ").Append(value)
                    .Append(", ").Append(flags).AppendLine(", status);");
                EmitStatusCheck();
                return StoreNothing(index, receiverDepth, out reason);
            }
            case ("trySend", 1):
            {
                if (!TryDynamicOperand(state, receiverDepth + 1, out string? value, out reason))
                    return false;
                return TryStoreChecked(index, receiverDepth, $"froglet_channel_try_send({channel}, {value}, status)",
                    IlValueType.Boolean, out reason);
            }
            case ("receive" or "next", 0):
                UsesFutures = true;
                return TryStoreOwnedCall(index, receiverDepth,
                    $"froglet_channel_receive({channel}, {(name == "next" ? "true" : "false")}, status)", out reason);
            case ("receiveBlocking", 0):
                return TryStoreOwnedCall(index, receiverDepth, $"froglet_channel_receive_blocking({channel}, status)",
                    out reason);
            case ("close", 0):
                _body.Append("    froglet_channel_close(").Append(channel).AppendLine(", status);");
                EmitStatusCheck();
                return StoreNothing(index, receiverDepth, out reason);
            case ("isClosed", 0):
                return TryStoreChecked(index, receiverDepth, $"froglet_channel_is_closed({channel}, status)",
                    IlValueType.Boolean, out reason);
            case ("size", 0):
                return TryStoreChecked(index, receiverDepth, $"froglet_channel_size({channel}, status)", WorkerIntType,
                    out reason);
            default:
                reason = UnsupportedText($"WorkerChannel.{name} with {arguments} argument(s)");
                return false;
        }
    }

    /// <summary>A scalar a runtime call answers, which fails only on a receiver of the wrong kind: read, then checked.</summary>
    private bool TryStoreChecked(int index, int depth, string call, IlValueType type, out FletCFallbackReason? reason)
    {
        string? cType = CValueModel.TryGetCType(module, type);
        string scratch = $"flet_w{depth}_{cType!.Replace(' ', '_')}";
        Declare(scratch, cType!, owned: false);
        _body.Append("    ").Append(scratch).Append(" = ").Append(call).AppendLine(";");
        EmitStatusCheck();
        ForgetSlot(depth);
        return TryStore(index, depth, scratch, type, owned: false, out reason);
    }
}
