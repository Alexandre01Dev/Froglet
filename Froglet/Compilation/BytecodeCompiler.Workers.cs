using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary.Workers;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

// std.workers in the compiler (FROGLET_SPEC.md §10.6): Worker.spawn, WorkerChannel<T>, the members of both, and the
// checks on what crosses between workers. `Worker` is a reserved receiver name the compiler recognises, as `Future`
// is, and a program's own `Worker` (a variable, a function, a class) takes precedence. What can only be known once
// every function is compiled — what a spawned closure captures, which statics a worker's code reaches, and the
// flow-sensitive rules of `move` — is checked after compilation (BytecodeCompiler.WorkerChecks.cs).
internal sealed partial class BytecodeCompiler
{
    private const string WorkerSpawn = "spawn";

    /// <summary>The flag of <c>send</c> and <c>sendBlocking</c> that says the value is a worker function.</summary>
    private const int WorkerFunctionSendFlag = 0b100;
    private const string AffinityArgument = "affinity";

    /// <summary>A spawn site whose captures and reachable statics are checked once every function is compiled.</summary>
    /// <remarks><see cref="Given"/>: what the function was given to, as messages name it.</remarks>
    private sealed record WorkerSpawnSite(FunctionBuilder Entry, ModuleState Module, TextSpan Span, bool IsLambda,
        string Given = "Worker.spawn");

    private readonly List<WorkerSpawnSite> _workerSpawnSites = [];

    /// <summary>The modules that wrote <c>move</c>, whose functions the move flow analysis walks.</summary>
    private readonly HashSet<SourceModule> _modulesWithMoves = [];

    /// <summary>The move expressions compiled where a value crosses to a worker; any other is FLET1984.</summary>
    private readonly HashSet<TextSpan> _acceptedMoveSpans = [];

    /// <summary>
    /// The accepted moves whose value can move by its type, with that type: the ones the flow analysis checks. A move
    /// refused by type (FLET1985, FLET1986) has already been reported, and its flow would only repeat it.
    /// </summary>
    private readonly Dictionary<TextSpan, string> _movableMoveTypes = [];

    /// <summary>Calls that hand over a value one reference holds: receive, receiveBlocking, join, joinBlocking.</summary>
    private readonly HashSet<TextSpan> _freshWorkerResults = [];

    /// <summary>Where a <c>for await</c> reads a WorkerChannel: its items are received, so held once.</summary>
    private readonly HashSet<int> _forAwaitChannelStarts = [];

    /// <summary>What a static type says about crossing between workers.</summary>
    private enum CrossingKind
    {
        /// <summary>Immutable all the way down: crosses as it is.</summary>
        Shareable,

        /// <summary>Not known here (Any, a type parameter): checked at run time.</summary>
        Dynamic,

        /// <summary>Holds something mutable or bound to its runtime: does not cross by copy.</summary>
        Refused
    }

    private bool IsWorkerReceiver(ExpressionSyntax receiver) =>
        receiver is NameExpressionSyntax { IdentifierToken.Text: FletTypeFacts.Worker } name &&
        !IsShadowedBuiltInName(name.IdentifierToken.Text);

    private bool IsShadowedBuiltInName(string name) =>
        TryLookupVariable(name, out _) || TryResolveFunction(name, out _) || TryResolveClass(name, out _) ||
        TryResolveRecord(name, out _) || TryResolveEnum(name, out _) || TryResolveNewtype(name, out _) ||
        _currentModule.NativeFunctions.TryGetValue(name, out NativeFunctionDescriptor? native) &&
        native.ModuleName != "std";

    private static bool IsWorkerSpawnCall(CallExpressionSyntax call, out MemberAccessExpressionSyntax member)
    {
        if (call.Target is MemberAccessExpressionSyntax
            {
                Receiver: NameExpressionSyntax { IdentifierToken.Text: FletTypeFacts.Worker },
                NameToken.Text: WorkerSpawn,
                IsSafe: false
            } spawn)
        {
            member = spawn;
            return true;
        }
        member = null!;
        return false;
    }

    // ───────────────────────────── typing ─────────────────────────────

    /// <summary>
    /// <c>step.value</c> or <c>step.done</c> on what a WorkerChannel's <c>next()</c> yields: the two reads <c>for
    /// await</c> is lowered to. The virtual machine answers them itself, as it does Length's.
    /// </summary>
    private bool IsWorkerStepMember(MemberAccessExpressionSyntax memberAccess) =>
        memberAccess.NameToken.Text is "value" or "done" && !memberAccess.IsSafe &&
        FletTypeFacts.GetNonNullableTypeName(InferExpressionType(memberAccess.Receiver)) == FletTypeFacts.WorkerStep;

    private bool TryInferWorkerCallType(CallExpressionSyntax call, out string type)
    {
        type = FletTypeFacts.Any;
        if (IsWorkerSpawnCall(call, out MemberAccessExpressionSyntax spawn) && IsWorkerReceiver(spawn.Receiver))
        {
            type = FletTypeFacts.MakeWorkerType(InferSpawnResultType(call));
            return true;
        }
        if (call.Target is NameExpressionSyntax { IdentifierToken.Text: FletTypeFacts.WorkerChannel } channelName &&
            !IsShadowedBuiltInName(channelName.IdentifierToken.Text))
        {
            string? expected = GetExpectedTypeHint(call);
            type = expected is not null && FletTypeFacts.IsWorkerChannelTypeName(
                FletTypeFacts.GetNonNullableTypeName(expected))
                ? FletTypeFacts.GetNonNullableTypeName(expected)
                : FletTypeFacts.MakeWorkerChannelType(FletTypeFacts.Any);
            return true;
        }
        if (call.Target is not MemberAccessExpressionSyntax member)
            return false;

        string receiverType = InferExpressionType(member.Receiver);
        string nonNullable = FletTypeFacts.GetNonNullableTypeName(receiverType);
        if (FletTypeFacts.TryGetWorkerResultType(nonNullable, out string result) ||
            nonNullable == FletTypeFacts.Worker)
        {
            string? memberType = member.NameToken.Text switch
            {
                "join" => FletTypeFacts.MakeFutureType(result),
                "joinBlocking" => result,
                _ => null
            };
            if (memberType is null)
                return false;
            type = memberType;
            return true;
        }
        if (FletTypeFacts.TryGetWorkerChannelElementType(nonNullable, out string element) ||
            nonNullable == FletTypeFacts.WorkerChannel)
        {
            string? memberType = member.NameToken.Text switch
            {
                "receive" => FletTypeFacts.MakeFutureType(element),
                "receiveBlocking" => element,
                // What `for await` reads: a step with `value` and `done`.
                "next" => FletTypeFacts.MakeFutureType(FletTypeFacts.WorkerStep),
                "send" => FletTypeFacts.MakeFutureType(FletTypeFacts.Void),
                "sendBlocking" or "close" => FletTypeFacts.Void,
                "trySend" or "isClosed" => FletTypeFacts.Bool,
                "size" => FletTypeFacts.Int,
                _ => null
            };
            if (memberType is null)
                return false;
            type = memberType;
            return true;
        }
        return false;
    }

    // What join() yields: the entry's declared return type, awaited if it is async. Unannotated, Any.
    private string InferSpawnResultType(CallExpressionSyntax call)
    {
        ExpressionSyntax? entry = call.Arguments.FirstOrDefault(argument => argument is not NamedArgumentSyntax);
        string? declared = entry switch
        {
            AnonymousFunctionExpressionSyntax lambda when lambda.ReturnType is not null => lambda.ReturnType.Name,
            NameExpressionSyntax name when TryResolveFunction(name.IdentifierToken.Text, out FunctionBuilder? function) &&
                function is not null => function.ReturnType?.Name,
            _ => null
        };
        if (declared is null)
            return FletTypeFacts.Any;
        return FletTypeFacts.TryGetFutureType(declared, out string awaited) ? awaited : declared;
    }

    // ───────────────────────────── compiling ─────────────────────────────

    private bool TryCompileWorkerCall(CallExpressionSyntax call)
    {
        if (IsWorkerSpawnCall(call, out MemberAccessExpressionSyntax spawn) && IsWorkerReceiver(spawn.Receiver))
        {
            CompileWorkerSpawn(call);
            return true;
        }
        if (call.Target is NameExpressionSyntax { IdentifierToken.Text: FletTypeFacts.Worker } workerName &&
            !IsShadowedBuiltInName(workerName.IdentifierToken.Text))
        {
            Report("FLET1981", "A worker is started with Worker.spawn(entry, arguments…), which checks what crosses " +
                "to it; Worker(…) cannot be called directly.", call.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return true;
        }
        if (call.Target is NameExpressionSyntax { IdentifierToken.Text: FletTypeFacts.WorkerChannel } channelName &&
            !IsShadowedBuiltInName(channelName.IdentifierToken.Text))
        {
            string channelType = InferExpressionType(call);
            FletTypeFacts.TryGetWorkerChannelElementType(channelType, out string element);
            CompileWorkerChannelConstruction(call.Arguments, element, call.Span);
            return true;
        }
        if (call.Target is not MemberAccessExpressionSyntax { IsSafe: false } member)
            return false;

        string receiverType = FletTypeFacts.GetNonNullableTypeName(InferExpressionType(member.Receiver));
        // What a worker hands over is held by one reference: a value received crossed by move or is shareable, and a
        // worker's result comes from a heap that is gone. The move analysis treats such a call as a creation.
        if (FletTypeFacts.IsWorkerChannelTypeName(receiverType) &&
                member.NameToken.Text is "receive" or "receiveBlocking" ||
            FletTypeFacts.IsWorkerTypeName(receiverType) && member.NameToken.Text is "join" or "joinBlocking")
        {
            _freshWorkerResults.Add(call.Span);
        }
        // `for await (item in channel)` is lowered to `$source.next()` calls placed where the channel is written.
        if (FletTypeFacts.IsWorkerChannelTypeName(receiverType) && member.NameToken.Text == "next")
            _forAwaitChannelStarts.Add(call.Span.Start);
        if (!FletTypeFacts.IsWorkerChannelTypeName(receiverType) ||
            member.NameToken.Text is not ("send" or "sendBlocking" or "trySend"))
        {
            return false;
        }
        FletTypeFacts.TryGetWorkerChannelElementType(receiverType, out string elementType);
        CompileWorkerChannelSend(call, member, elementType);
        return true;
    }

    private bool TryCompileWorkerChannelConstruction(GenericConstructionExpressionSyntax construction)
    {
        if (construction.Type.BaseName != FletTypeFacts.WorkerChannel || construction.Type.IsNullable ||
            construction.Type.TypeArguments.Count != 1)
        {
            return false;
        }
        CompileWorkerChannelConstruction(construction.Arguments, construction.Type.TypeArguments[0].Name,
            construction.Span);
        return true;
    }

    // WorkerChannel<T>(capacity: n): the native constructor, after checking that T can cross at all.
    private void CompileWorkerChannelConstruction(
        IReadOnlyList<ExpressionSyntax> arguments,
        string elementType,
        TextSpan span)
    {
        if (ClassifyCrossing(elementType, out string? reason) == CrossingKind.Refused &&
            ClassifyMovable(elementType, out _, out _) == MovableKind.Refused)
        {
            Report("FLET1980",
                $"A WorkerChannel cannot carry '{elementType}': {reason}. A channel carries immutable values, and " +
                "mutable collections or objects given up with 'move'.", span);
        }
        // (capacity) or (capacity: n), and closeWhenIdle: b, which the native takes second.
        ExpressionSyntax? capacity = null;
        ExpressionSyntax? closeWhenIdle = null;
        foreach (ExpressionSyntax argument in arguments)
        {
            switch (argument)
            {
                case NamedArgumentSyntax { NameToken.Text: "capacity" } named when capacity is null:
                    capacity = named.Expression;
                    break;
                case NamedArgumentSyntax { NameToken.Text: CloseWhenIdleArgument } named when closeWhenIdle is null:
                    closeWhenIdle = named.Expression;
                    break;
                case not NamedArgumentSyntax when capacity is null && closeWhenIdle is null:
                    capacity = argument;
                    break;
                default:
                    Report("FLET1205", "WorkerChannel takes its capacity and 'closeWhenIdle:': " +
                        "WorkerChannel<T>(capacity: 8, closeWhenIdle: true).", argument.Span);
                    break;
            }
        }
        if (capacity is not null)
        {
            ValidateTypeCompatibility(InferExpressionType(capacity), FletTypeFacts.Int, "parameter", "capacity",
                capacity.Span);
            CompileExpression(capacity);
        }
        else if (closeWhenIdle is not null)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(0)), span);
        }
        if (closeWhenIdle is not null)
        {
            ValidateTypeCompatibility(InferExpressionType(closeWhenIdle), FletTypeFacts.Bool, "parameter",
                CloseWhenIdleArgument, closeWhenIdle.Span);
            CompileExpression(closeWhenIdle);
        }
        if (!_host.TryResolveFunction(FletTypeFacts.WorkerChannel, out NativeFunctionDescriptor? constructor) ||
            constructor is null)
        {
            Report("FLET1204", "WorkerChannel needs the std module, which this host does not register.", span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
            return;
        }
        _instructions.Add(new Instruction(OpCode.CallNative, constructor.Id,
            closeWhenIdle is not null ? 2 : capacity is not null ? 1 : 0, span, _currentModule.Source.SourceIndex));
    }

    private const string CloseWhenIdleArgument = "closeWhenIdle";

    // channel.send(value), sendBlocking(value), trySend(value): the value is checked against T, then for crossing; a
    // value written `move x` is checked as a move, and its flags travel as a second argument the native reads.
    private void CompileWorkerChannelSend(CallExpressionSyntax call, MemberAccessExpressionSyntax member,
        string elementType)
    {
        string memberName = member.NameToken.Text;
        if (call.Arguments.Count != 1 || call.Arguments[0] is NamedArgumentSyntax)
        {
            Report("FLET1205", $"Method '{memberName}' expects 1 argument, the value to send.", call.Span);
            foreach (ExpressionSyntax argument in call.Arguments)
            {
                CompileExpression(UnwrapNamedArgument(argument));
                Emit(OpCode.Pop, argument.Span);
            }
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        CompileExpression(member.Receiver);
        ExpressionSyntax value = call.Arguments[0];
        int flags = 0;
        if (value is MoveExpressionSyntax move)
        {
            if (memberName == "trySend")
            {
                Report("FLET1984",
                    "trySend may refuse the value, and a value given up with 'move' would then be lost: write " +
                    "'await channel.send(move x)', which waits for room.", move.Span);
            }
            flags = CompileMovedArgument(move, elementType, $"the value of '{memberName}'") ? 0b11 : 0b01;
        }
        else
        {
            string valueType = InferExpressionType(value);
            if (!IsTypeAssignableTo(valueType, elementType))
            {
                Report("FLET1216",
                    $"This WorkerChannel carries '{elementType}', but the value sent is '{valueType}'.", value.Span);
            }
            // A worker function crosses as its function and its captured consts: flag 0b100 tells the runtime so.
            // trySend takes no flags, so it sends none.
            FunctionBuilder? workerFunction = null;
            WorkerFunctionKind workerKind = memberName == "trySend"
                ? WorkerFunctionKind.None
                : ClassifyWorkerFunction(value, out workerFunction);
            if (workerKind == WorkerFunctionKind.None)
                ReportRefusedCrossing(valueType, value.Span, $"The value sent on a WorkerChannel");
            else
                flags = WorkerFunctionSendFlag;
            CompileExpression(value, elementType == FletTypeFacts.Any ? null : elementType);
            if (workerKind != WorkerFunctionKind.None)
                RecordWorkerFunctionSite(value, workerKind, workerFunction, $"'{memberName}'");
        }

        int argumentCount = 1;
        if (memberName != "trySend")
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(flags)), call.Span);
            argumentCount = 2;
        }
        _instructions.Add(new Instruction(
            OpCode.CallNativeMethod,
            AddConstant(FletValue.FromString(memberName)),
            argumentCount,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    // Worker.spawn(entry, arguments…, affinity: a) compiles to the Worker constructor:
    //   (entry, affinity, moveMask, trustedMask, [arguments…])
    private void CompileWorkerSpawn(CallExpressionSyntax call)
    {
        ExpressionSyntax? entry = null;
        ExpressionSyntax? affinity = null;
        List<ExpressionSyntax> arguments = [];
        foreach (ExpressionSyntax argument in call.Arguments)
        {
            if (argument is NamedArgumentSyntax named)
            {
                if (named.NameToken.Text == AffinityArgument && affinity is null)
                {
                    affinity = named.Expression;
                    continue;
                }
                Report("FLET1205",
                    $"Worker.spawn takes the entry, its arguments in order, and 'affinity:'; not '{named.NameToken.Text}:'.",
                    named.Span);
                continue;
            }
            if (entry is null)
                entry = argument;
            else
                arguments.Add(argument);
        }

        if (entry is null)
        {
            Report("FLET1205", "Worker.spawn needs the function the worker runs: Worker.spawn(render, 0, 64).",
                call.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }
        if (arguments.Count > 62)
        {
            Report("FLET1205", "Worker.spawn passes at most 62 arguments; group them in a record.", call.Span);
        }

        // The entry: a function declared at module scope, or a lambda written here, so what it captures is known.
        IReadOnlyList<ParameterSyntax>? parameters = null;
        IReadOnlyList<string?>? parameterTypes = null;
        FunctionBuilder? namedEntry = null;
        if (entry is NameExpressionSyntax entryName &&
            !TryLookupVariable(entryName.IdentifierToken.Text, out _) &&
            TryResolveFunction(entryName.IdentifierToken.Text, out namedEntry) && namedEntry is not null)
        {
            if (namedEntry.DeclaringClass is not null)
            {
                Report("FLET1981", "Worker.spawn runs a function declared at module scope or a lambda; a method " +
                    "would carry its object with it.", entry.Span);
            }
            parameters = namedEntry.Parameters;
            parameterTypes = namedEntry.ParameterTypeNames;
            string? returnType = namedEntry.ReturnType?.Name;
            ReportUnreturnableResult(returnType, entry.Span);
        }
        else if (entry is AnonymousFunctionExpressionSyntax lambda)
        {
            parameters = lambda.Parameters;
            parameterTypes = lambda.Parameters.Select(parameter => parameter.Type?.Name).ToArray();
            ReportUnreturnableResult(lambda.ReturnType?.Name, entry.Span);
        }
        else if (ClassifyWorkerFunction(entry, out _) == WorkerFunctionKind.Parameter)
        {
            // A worker parameter: its caller was checked where it wrote the function.
            if (FletTypeFacts.TryGetFunctionType(InferExpressionType(entry), out string[] signature, out string result))
            {
                parameterTypes = signature;
                if (signature.Length != arguments.Count)
                {
                    Report("FLET1205",
                        $"The worker's function expects {signature.Length} argument(s), but Worker.spawn passes " +
                        $"{arguments.Count}.", call.Span);
                }
                ReportUnreturnableResult(result, entry.Span);
            }
        }
        else
        {
            Report("FLET1981",
                "Worker.spawn needs a function declared at module scope or a lambda written in the call, so the " +
                "compiler can check what the worker captures and which statics it reaches; a function held in a " +
                "variable could capture anything.", entry.Span);
        }

        if (parameters is not null && parameters.Count != arguments.Count)
        {
            Report("FLET1205",
                $"The worker's function expects {parameters.Count} argument(s), but Worker.spawn passes {arguments.Count}.",
                call.Span);
        }
        if (parameters is not null && parameters.Any(parameter => parameter.IsReference))
        {
            Report("FLET1982", "A worker's function cannot take a ref parameter: a reference would reach into " +
                "the spawning runtime's memory.", entry.Span);
        }

        // Compile: entry first, so a lambda's builder is the next one created.
        int builderCountBefore = _functionBuilders.Count;
        CompileExpression(entry);
        FunctionBuilder? lambdaEntry = entry is AnonymousFunctionExpressionSyntax &&
            _functionBuilders.Count > builderCountBefore
                ? _functionBuilders[builderCountBefore]
                : null;
        FunctionBuilder? entryBuilder = namedEntry ?? lambdaEntry;
        if (entryBuilder is not null)
            _workerSpawnSites.Add(new WorkerSpawnSite(entryBuilder, _currentModule, entry.Span, lambdaEntry is not null));

        if (affinity is null)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
        }
        else
        {
            string affinityType = InferExpressionType(affinity);
            if (affinityType != FletTypeFacts.Any && GenericTypeNames.GetBaseName(
                    FletTypeFacts.GetNonNullableTypeName(affinityType)) != "Affinity")
            {
                Report("FLET1216",
                    $"Worker.spawn's affinity is an Affinity (import std.workers.{{ Affinity }}), not '{affinityType}'.",
                    affinity.Span);
            }
            CompileExpression(affinity);
        }

        long moveMask = 0;
        long trustedMask = 0;
        int moveMaskConstant = _instructions.Count;
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(0)), call.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(0)), call.Span);
        for (int index = 0; index < arguments.Count; index++)
        {
            ExpressionSyntax argument = arguments[index];
            string? parameterType = parameterTypes is not null && index < parameterTypes.Count
                ? parameterTypes[index]
                : null;
            if (argument is MoveExpressionSyntax move)
            {
                bool trusted = CompileMovedArgument(move, parameterType ?? FletTypeFacts.Any,
                    $"argument {index + 1} of Worker.spawn");
                if (index < 62)
                {
                    moveMask |= 1L << index;
                    if (trusted)
                        trustedMask |= 1L << index;
                }
                continue;
            }

            string argumentType = InferExpressionType(argument);
            if (parameterType is not null && !IsTypeAssignableTo(argumentType, parameterType))
            {
                string shown = parameters is not null ? $"'{parameters[index].Identifier.Text}'" : $"{index + 1}";
                Report("FLET1216",
                    $"Parameter {shown} of the worker's function expects " +
                    $"'{parameterType}', but received '{argumentType}'.", argument.Span);
            }
            // A worker function crosses as its function and its captured consts; the bit tells the runtime so.
            WorkerFunctionKind workerKind = ClassifyWorkerFunction(argument, out FunctionBuilder? workerFunction);
            if (workerKind == WorkerFunctionKind.None)
                ReportRefusedCrossing(argumentType, argument.Span, $"Argument {index + 1} of Worker.spawn");
            else if (index < 62)
                trustedMask |= 1L << index;
            CompileExpression(argument, parameterType);
            if (workerKind != WorkerFunctionKind.None)
                RecordWorkerFunctionSite(argument, workerKind, workerFunction, $"argument {index + 1} of Worker.spawn");
        }

        // The masks are known only now; patch the two constants loaded before the arguments.
        _instructions[moveMaskConstant] = _instructions[moveMaskConstant] with
        {
            Operand = AddConstant(FletValue.FromInteger(moveMask))
        };
        _instructions[moveMaskConstant + 1] = _instructions[moveMaskConstant + 1] with
        {
            Operand = AddConstant(FletValue.FromInteger(trustedMask))
        };

        // The worker's arguments travel as one list: the contract of a native constructor has no variadic form.
        Emit(OpCode.CreateList, arguments.Count, call.Span);
        if (!_host.TryResolveFunction(FletTypeFacts.Worker, out NativeFunctionDescriptor? constructor) ||
            constructor is null)
        {
            Report("FLET1204", "Worker.spawn needs the std module, which this host does not register.", call.Span);
            return;
        }
        _instructions.Add(new Instruction(OpCode.CallNative, constructor.Id,
            StandardWorkers.SpawnArguments, call.Span, _currentModule.Source.SourceIndex));
    }

    /// <summary>
    /// Compiles <c>move x</c> where a value crosses to a worker: checks that what <c>x</c> holds can move, records the
    /// site for the flow analysis, loads the value and clears the variable, so no later read reaches the object.
    /// Returns whether the contents are proved shareable, which spares the runtime a scan.
    /// </summary>
    private bool CompileMovedArgument(MoveExpressionSyntax move, string targetType, string where)
    {
        _acceptedMoveSpans.Add(move.Span);
        _modulesWithMoves.Add(_currentModule.Source);
        if (move.Target is not NameExpressionSyntax name)
        {
            Report("FLET1985",
                $"'move' gives up a local variable, and {where} is '{SourceTextOf(move.Target)}': move the variable " +
                "that holds it, or send a copy.", move.Target.Span);
            CompileExpression(move.Target);
            return false;
        }

        string valueType = InferExpressionType(name);
        if (!IsTypeAssignableTo(valueType, targetType))
        {
            Report("FLET1216", $"{Capitalize(where)} expects '{targetType}', but '{name.IdentifierToken.Text}' is " +
                $"'{valueType}'.", move.Span);
        }
        bool trusted = false;
        switch (ClassifyMovable(valueType, out string? reason, out bool contentsKnown))
        {
            case MovableKind.Refused:
                Report("FLET1986", $"'{name.IdentifierToken.Text}' cannot move: {reason}.", move.Span);
                break;
            case MovableKind.Immutable:
                Report("FLET1986",
                    $"'{name.IdentifierToken.Text}' is '{valueType}', an immutable value that crosses by copy: drop " +
                    "'move'.", move.MoveKeyword.Span);
                break;
            default:
                trusted = contentsKnown;
                _movableMoveTypes[move.Span] = valueType;
                break;
        }

        CompileExpression(name);
        // Clear the variable: the flow analysis forbids reading it, and clearing it means no stale reference keeps
        // the object reachable from this runtime even through a path the analysis cannot see.
        if (TryLookupVariable(name.IdentifierToken.Text, out VariableSymbol? symbol) && symbol is not null &&
            !symbol.IsReadOnly)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), move.Span);
            EmitStore(symbol, move.Span);
        }
        return trusted;
    }

    /// <summary>A <c>move</c> anywhere else: refused, and compiled as the plain read it would otherwise be.</summary>
    private void CompileStrayMove(MoveExpressionSyntax move)
    {
        if (!_acceptedMoveSpans.Contains(move.Span))
        {
            Report("FLET1984",
                "'move' hands a value to another worker, so it is written only where a value crosses: an argument of " +
                "Worker.spawn, or the value of a WorkerChannel's send or sendBlocking. Here it would change nothing; " +
                "drop it.", move.MoveKeyword.Span);
        }
        CompileExpression(move.Target);
    }

    private void ReportRefusedCrossing(string type, TextSpan span, string what)
    {
        if (ClassifyCrossing(type, out string? reason) != CrossingKind.Refused)
            return;
        bool canMove = ClassifyMovable(type, out _, out _) is MovableKind.Movable;
        Report("FLET1980",
            $"{what} is '{type}': {reason}, which cannot cross to another worker. " +
            (canMove
                ? "Give it up with 'move' (the worker then owns it, without a copy), or send an immutable copy."
                : "Send an immutable value instead: a record, an enum, a String, a PersistentList."),
            span);
    }

    private void ReportUnreturnableResult(string? returnType, TextSpan span)
    {
        if (returnType is null)
            return;
        string result = FletTypeFacts.TryGetFutureType(returnType, out string awaited) ? awaited : returnType;
        if (!FindBoundToRuntime(result, [], out string? reason))
            return;
        Report("FLET1991",
            $"A worker's result crosses back to the runtime that joins it, and '{result}' is {reason}: return " +
            "the data it is built from instead.", span);
    }

    // ───────────────────────────── what a type allows ─────────────────────────────

    /// <summary>Whether a value of <paramref name="type"/> can cross between workers as it is (by copy).</summary>
    private CrossingKind ClassifyCrossing(string type, out string? reason) =>
        ClassifyCrossing(type, [], out reason);

    private CrossingKind ClassifyCrossing(string type, HashSet<string> visiting, out string? reason)
    {
        reason = null;
        string bare = FletTypeFacts.GetNonNullableTypeName(type);
        if (bare is FletTypeFacts.Any or "Any?" || IsTypeParameterInScope(bare))
            return CrossingKind.Dynamic;
        if (bare is FletTypeFacts.Null or FletTypeFacts.Bool or FletTypeFacts.String or FletTypeFacts.Void or
                FletTypeFacts.Never or FletTypeFacts.Error or FletTypeFacts.Duration or FletTypeFacts.Angle or
                FletTypeFacts.Length or FletTypeFacts.LengthUnit or FletTypeFacts.Number ||
            FletTypeFacts.IsNumericType(bare) || FletTypeFacts.IsSharedWorkerTypeName(bare))
        {
            return CrossingKind.Shareable;
        }
        if (FletTypeFacts.IsFunctionType(bare) || bare == "Function")
            return Refuse("a function, which may capture state of the runtime that made it", out reason);
        if (FletTypeFacts.IsFutureTypeName(bare))
            return Refuse("a Future, which completes on the runtime that made it", out reason);
        if (FletTypeFacts.TryGetResultTypes(bare, out string success, out string failure))
            return Combine([success, failure], visiting, out reason);
        if (FletTypeFacts.TryGetOptionalValueType(bare, out string optional))
            return ClassifyCrossing(optional, visiting, out reason);
        if (FletTypeFacts.TryGetCollectionElementType(bare, FletTypeFacts.PersistentList, out string persistentItem))
            return ClassifyCrossing(persistentItem, visiting, out reason);
        if (FletTypeFacts.TryGetCollectionEntryTypes(bare, FletTypeFacts.PersistentMap, out string key, out string value))
            return Combine([key, value], visiting, out reason);
        if (bare is FletTypeFacts.PersistentList or FletTypeFacts.PersistentMap)
            return CrossingKind.Dynamic;
        if (TryDescribeMutableCollection(bare, out string? collection))
            return Refuse(collection!, out reason);
        if (TryResolveNewtype(bare, out NewtypeBuilder? newtype) && newtype?.UnderlyingType is { } underlying)
            return ClassifyCrossing(underlying, visiting, out reason);
        if (TryResolveRecord(bare, out RecordBuilder? record) && record is not null)
        {
            if (!visiting.Add("record:" + record.Name))
                return CrossingKind.Shareable;
            foreach (RecordFieldBuilder field in record.Fields)
            {
                CrossingKind fieldKind = ClassifyCrossing(field.TypeName, visiting, out string? inner);
                if (fieldKind == CrossingKind.Refused)
                    return Refuse($"a record whose field '{field.Name}' is {inner}", out reason);
                if (fieldKind == CrossingKind.Dynamic || record.TypeParameters.Contains(field.TypeName))
                    return CrossingKind.Dynamic;
            }
            return CrossingKind.Shareable;
        }
        if (TryResolveEnum(bare, out EnumBuilder? enumBuilder) && enumBuilder is not null)
        {
            if (!visiting.Add("enum:" + enumBuilder.Name))
                return CrossingKind.Shareable;
            CrossingKind result = CrossingKind.Shareable;
            foreach (FletEnumVariantDefinition variant in enumBuilder.Variants)
            {
                foreach (string payload in variant.PayloadTypes)
                {
                    if (enumBuilder.TypeParameters.Contains(payload))
                    {
                        result = CrossingKind.Dynamic;
                        continue;
                    }
                    CrossingKind payloadKind = ClassifyCrossing(payload, visiting, out string? inner);
                    if (payloadKind == CrossingKind.Refused)
                        return Refuse($"an enum whose variant '{variant.Name}' holds {inner}", out reason);
                    if (payloadKind == CrossingKind.Dynamic)
                        result = CrossingKind.Dynamic;
                }
            }
            return result;
        }
        if (TryResolveClass(bare, out ClassBuilder? classBuilder) && classBuilder is not null)
        {
            return Refuse(classBuilder.IsStruct
                ? $"a struct '{classBuilder.Name}', which is mutable (use a record to send data)"
                : $"an instance of the class '{classBuilder.Name}', which is mutable", out reason);
        }
        if (_host.IsKnownType(bare) && !FletTypeFacts.IsBuiltIn(bare))
            return Refuse($"the native object '{bare}', which belongs to its host", out reason);
        return CrossingKind.Dynamic;
    }

    private CrossingKind Combine(IEnumerable<string> types, HashSet<string> visiting, out string? reason)
    {
        CrossingKind result = CrossingKind.Shareable;
        foreach (string type in types)
        {
            CrossingKind kind = ClassifyCrossing(type, visiting, out reason);
            if (kind == CrossingKind.Refused)
                return kind;
            if (kind == CrossingKind.Dynamic)
                result = kind;
        }
        reason = null;
        return result;
    }

    private static CrossingKind Refuse(string why, out string? reason)
    {
        reason = why;
        return CrossingKind.Refused;
    }

    private static bool TryDescribeMutableCollection(string type, out string? description)
    {
        string baseName = GenericTypeNames.GetBaseName(type);
        description = baseName switch
        {
            FletTypeFacts.List or FletTypeFacts.ReadList => "a mutable List",
            FletTypeFacts.Map or FletTypeFacts.ReadMap => "a mutable Map",
            FletTypeFacts.Set => "a mutable Set",
            FletTypeFacts.Deque => "a mutable Deque",
            FletTypeFacts.PriorityQueue => "a mutable PriorityQueue",
            FletTypeFacts.SortedSet => "a mutable SortedSet",
            FletTypeFacts.SortedMap => "a mutable SortedMap",
            FletTypeFacts.SlotMap => "a mutable SlotMap",
            _ => null
        };
        return description is not null;
    }

    private enum MovableKind
    {
        /// <summary>A mutable collection or object whose contents are shareable, or not known here.</summary>
        Movable,

        /// <summary>An immutable value: it crosses by copy, and `move` is pointless.</summary>
        Immutable,

        Refused
    }

    /// <summary>
    /// Whether a value of <paramref name="type"/> can be given up with <c>move</c>: a mutable collection whose elements
    /// are shareable, or an instance of a self-contained class (shareable fields, and no constructor or method that
    /// lets <c>this</c> escape), so that handing over the one object hands over nothing else.
    /// </summary>
    private MovableKind ClassifyMovable(string type, out string? reason, out bool contentsKnown)
    {
        reason = null;
        contentsKnown = false;
        string bare = FletTypeFacts.GetNonNullableTypeName(type);
        if (bare is FletTypeFacts.Any or "Any?" || IsTypeParameterInScope(bare))
            return MovableKind.Movable;
        if (TryDescribeMutableCollection(bare, out _))
        {
            if (GenericTypeNames.GetBaseName(bare) is FletTypeFacts.ReadList or FletTypeFacts.ReadMap)
            {
                reason = "a read-only view shares its collection with whoever gave it, so it never holds the only " +
                    "reference";
                return MovableKind.Refused;
            }
            string[] contents = CollectionContentTypes(bare);
            if (contents.Length == 0)
                return MovableKind.Movable;
            contentsKnown = true;
            foreach (string content in contents)
            {
                switch (ClassifyCrossing(content, out string? inner))
                {
                    case CrossingKind.Refused:
                        reason = $"its elements are '{content}', {inner}; a move hands over one mutable object and " +
                            "nothing it could share with the sender. Move the elements one by one, or flatten them " +
                            "into a list of records or numbers";
                        contentsKnown = false;
                        return MovableKind.Refused;
                    case CrossingKind.Dynamic:
                        contentsKnown = false;
                        break;
                }
            }
            return MovableKind.Movable;
        }
        if (TryResolveClass(bare, out ClassBuilder? classBuilder) && classBuilder is not null)
            return ClassifyMovableClass(classBuilder, out reason, out contentsKnown);
        if (ClassifyCrossing(bare, out string? crossing) == CrossingKind.Refused)
        {
            reason = $"it is {crossing}, and only a mutable collection or a class instance can move";
            return MovableKind.Refused;
        }
        return MovableKind.Immutable;
    }

    private static string[] CollectionContentTypes(string type)
    {
        if (FletTypeFacts.TryGetListElementType(type, out string listElement))
            return [listElement];
        if (FletTypeFacts.TryGetMapTypes(type, out string mapKey, out string mapValue))
            return [mapKey, mapValue];
        if (FletTypeFacts.TryGetKeyedCollectionType(type, out _, out string key, out string value))
            return [key, value];
        if (FletTypeFacts.TryGetElementCollectionType(type, out _, out string element))
            return [element];
        return [];
    }

    private MovableKind ClassifyMovableClass(ClassBuilder classBuilder, out string? reason, out bool contentsKnown)
    {
        reason = null;
        contentsKnown = true;
        if (classBuilder.IsStruct)
        {
            reason = $"'{classBuilder.Name}' is a struct, copied on every assignment: it crosses by copy only when it " +
                "is a record; there is nothing to move";
            contentsKnown = false;
            return MovableKind.Refused;
        }
        if (classBuilder.IsInterface || classBuilder.IsAbstract)
        {
            reason = $"'{classBuilder.Name}' is {(classBuilder.IsInterface ? "an interface" : "abstract")}: the object " +
                "behind it may be of any class, whose fields the compiler cannot check";
            contentsKnown = false;
            return MovableKind.Refused;
        }
        foreach (FieldBuilder field in classBuilder.Fields.Values)
        {
            switch (ClassifyCrossing(field.StaticTypeName, out string? inner))
            {
                case CrossingKind.Refused:
                    reason = $"its field '{field.Name}' holds {inner}, which the sender may still reach another way. " +
                        "A class moves only when its fields are immutable values; send the field's data on its own " +
                        "with 'move', or copy the object";
                    contentsKnown = false;
                    return MovableKind.Refused;
                case CrossingKind.Dynamic:
                    contentsKnown = false;
                    break;
            }
        }
        if (FindThisEscape(classBuilder) is { } escape)
        {
            reason = $"{escape}, so another reference to the object may exist. A class moves only when no constructor " +
                "or method hands 'this' to anyone";
            contentsKnown = false;
            return MovableKind.Refused;
        }
        return MovableKind.Movable;
    }

    // A value of this type is bound to the runtime or the host that made it, so not even a worker that has ended can
    // hand it back: a function, a Future, a native object, anywhere inside.
    private bool FindBoundToRuntime(string type, HashSet<string> visiting, out string? reason)
    {
        reason = null;
        string bare = FletTypeFacts.GetNonNullableTypeName(type);
        if (FletTypeFacts.IsFunctionType(bare))
        {
            reason = "a function";
            return true;
        }
        if (FletTypeFacts.IsFutureTypeName(bare))
        {
            reason = "a Future";
            return true;
        }
        if (_host.IsKnownType(bare) && !FletTypeFacts.IsBuiltIn(bare))
        {
            reason = $"the native object '{bare}'";
            return true;
        }
        foreach (string inner in CollectionContentTypes(bare))
        {
            if (visiting.Add(inner) && FindBoundToRuntime(inner, visiting, out reason))
                return true;
        }
        return false;
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
