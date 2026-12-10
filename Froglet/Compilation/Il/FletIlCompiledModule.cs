using System.Reflection;
using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Compilation.Il;

/// <summary>Represents one generated IL artifact containing module initialization and callable exports.</summary>
public sealed class FletIlCompiledModule : IFletRuntimeExports, IFletRuntimeHandleOwner, IFletCallbackInvoker, IDisposable
{
    private readonly BytecodeModule _bytecodeModule;
    private readonly IReadOnlyDictionary<int, FletIlCompiledFunction> _functions;
    private readonly Dictionary<string, FletIlCompiledFunction> _eventHandlers;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<FletIlCompiledFunction>> _eventHandlerGroups;
    private readonly FieldInfo?[] _globalFields;
    private readonly IlDynamicOperations.IlContextLease _contextLease;
    private readonly IlSourceMap? _sourceMap;
    private long _handleGeneration;
    private int _executionState;
    private bool _isInitialized;
    private bool _isDisposed;

    internal FletIlCompiledModule(
        BytecodeModule bytecodeModule,
        FletIlCompiledFunction initializer,
        IReadOnlyDictionary<string, IReadOnlyList<FletIlCompiledFunction>> eventHandlers,
        IReadOnlyDictionary<int, FletIlCompiledFunction> functions,
        FieldInfo?[] globalFields,
        IlDynamicOperations.IlContextLease contextLease,
        IlSourceMap? sourceMap = null)
    {
        _sourceMap = sourceMap;
        _bytecodeModule = bytecodeModule ?? throw new ArgumentNullException(nameof(bytecodeModule));
        Initializer = initializer ?? throw new ArgumentNullException(nameof(initializer));
        _eventHandlerGroups = eventHandlers ?? throw new ArgumentNullException(nameof(eventHandlers));
        _eventHandlers = eventHandlers.ToDictionary(
            pair => pair.Key,
            pair => pair.Value[0],
            StringComparer.Ordinal);
        _functions = functions ?? throw new ArgumentNullException(nameof(functions));
        _globalFields = globalFields ?? throw new ArgumentNullException(nameof(globalFields));
        _contextLease = contextLease ?? throw new ArgumentNullException(nameof(contextLease));
    }

    /// <summary>Gets the generated module initializer.</summary>
    public FletIlCompiledFunction Initializer { get; }

    /// <summary>Gets the first generated handler for each event as a compatibility view.</summary>
    public IReadOnlyDictionary<string, FletIlCompiledFunction> EventHandlers => _eventHandlers;

    /// <summary>Gets every generated handler grouped by event name in source declaration order.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<FletIlCompiledFunction>> EventHandlerGroups =>
        _eventHandlerGroups;

    /// <summary>Gets whether the generated module initializer completed successfully.</summary>
    public bool IsInitialized => _isInitialized;

    /// <summary>Runs the module initializer and preserves its generated global state for later calls.</summary>
    public object? Initialize()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        EnterExecution();
        _isInitialized = false;
        _handleGeneration++;
        try
        {
            object? result = Initializer.Invoke();
            _isInitialized = true;
            // The continuations the top level queued, on a queue the module owns (IlDynamicOperations.Futures.cs).
            IlDynamicOperations.Settle(_contextLease.ContextId);
            return result;
        }
        finally
        {
            ExitExecution();
        }
    }

    /// <summary>Invokes every handler for an event from this generated module.</summary>
    public object? InvokeEvent(string eventName, params object?[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        IReadOnlyList<FletIlCompiledFunction> handlers = GetEventHandlers(eventName);
        return InvokeGenerated(() => InEventGroup(() =>
        {
            object? result = null;
            foreach (FletIlCompiledFunction handler in handlers)
                result = handler.Invoke(arguments);
            return result;
        }));
    }

    /// <summary>Invokes an event using Froglet values, converting them to the generated event signature.</summary>
    public object? InvokeEventValues(string eventName, params FletValue[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        IReadOnlyList<FletIlCompiledFunction> handlers = GetEventHandlers(eventName);
        return InvokeGenerated(() => InEventGroup(() =>
        {
            object? result = null;
            foreach (FletIlCompiledFunction handler in handlers)
                result = handler.InvokeFletValues(arguments);
            return result;
        }));
    }

    /// <summary>
    /// Calls the module's <c>on runtime.error</c> handlers with what <paramref name="exception"/> carries (the value the
    /// script threw, or the error of a failure), as the virtual machine does when its top level or an event fails: each
    /// handler taking one parameter, in order, until one fails; under one budget for them all. What they throw stays
    /// here. Call it between executions, with the exception a failed invocation gave.
    /// </summary>
    public void DispatchUnhandledError(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (_isDisposed ||
            !_eventHandlerGroups.TryGetValue("runtime.error", out IReadOnlyList<FletIlCompiledFunction>? handlers))
        {
            return;
        }
        FletValue error = IlDynamicOperations.GetExceptionValue(Unwrap(exception));
        if (Interlocked.CompareExchange(ref _executionState, 1, 0) != 0)
            return;
        try
        {
            InEventGroup(() =>
            {
                foreach (FletIlCompiledFunction handler in handlers)
                {
                    if (handler.ParameterTypes.Count != 1)
                        continue;
                    try
                    {
                        handler.InvokeFletValues(error);
                    }
                    catch (Exception failure) when (failure is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                    {
                        break;
                    }
                }
                return null;
            });
        }
        finally
        {
            Volatile.Write(ref _executionState, 0);
        }
    }

    // An event's handlers under one budget, the event's, as the virtual machine runs them.
    private object? InEventGroup(Func<object?> handlers)
    {
        FletIlInstructionBudget? budget = Initializer.Budget;
        budget?.BeginGroup();
        try
        {
            return handlers();
        }
        finally
        {
            budget?.EndGroup();
        }
    }

    /// <summary>
    /// Calls a function value this module built — a callback a native module was handed — once initialization
    /// has completed. A value built by a virtual machine or by another module is refused with <c>FLET2028</c>.
    /// </summary>
    /// <remarks>
    /// Call it from the thread that drains the host scheduler, between executions. The instruction budget is
    /// compiled into the module, so <paramref name="options"/> must match it as it must for exported methods.
    /// </remarks>
    public FletExecutionResult InvokeFunctionValue(
        FletValue function,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!_isInitialized)
            return Failure("FLET4001", "Module initialization must complete before function values can be invoked.");
        if (function.Kind != FletValueKind.Function)
            return Failure("FLET2028", "The called value is not a function belonging to this runtime.");

        _functions.TryGetValue(function.AsClosure().FunctionId, out FletIlCompiledFunction? compiled);
        if (options is not null && compiled is not null && options.InstructionBudget != compiled.InstructionBudgetLimit)
        {
            string generatedBudget = compiled.InstructionBudgetLimit?.ToString() ?? "off";
            return Failure(
                "FLET4013",
                $"This IL module was compiled with instruction budget '{generatedBudget}'; " +
                $"the invocation requested '{options.InstructionBudget}'.");
        }
        if (Interlocked.CompareExchange(ref _executionState, 1, 0) != 0)
            return Failure("FLET4007", "The Froglet IL module is already executing.");

        try
        {
            FletValue[] invocationArguments = new FletValue[arguments.Length];
            for (int index = 0; index < arguments.Length; index++)
                invocationArguments[index] = CopyBoundaryValue(arguments[index]);
            FletValue result = IlDynamicOperations.CallFunctionValue(
                _contextLease.ContextId,
                function,
                invocationArguments);
            IlDynamicOperations.Settle(_contextLease.ContextId);
            return FletExecutionResult.Success(result, compiled?.ExecutedInstructionCount ?? 0);
        }
        catch (Exception exception)
        {
            FletValue thrown = IlDynamicOperations.GetExceptionValue(Unwrap(exception));
            return FletExecutionResult.Failure(ToRuntimeError(thrown), compiled?.ExecutedInstructionCount ?? 0);
        }
        finally
        {
            Volatile.Write(ref _executionState, 0);
        }
    }

    /// <summary>
    /// Calls the module's top-level function <paramref name="functionName"/> once initialization has completed, as
    /// <c>FletVirtualMachine.InvokeFunction</c> calls it on the virtual machine: an entry
    /// function a host starts the program on. A name the module does not declare, or declares more than once, is
    /// <c>FLET4002</c>.
    /// </summary>
    public FletExecutionResult InvokeFunction(
        string functionName,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        int found = -1;
        for (int index = 0; index < _bytecodeModule.Functions.Count; index++)
        {
            if (_bytecodeModule.Functions[index].Name != functionName)
                continue;
            if (found >= 0)
                return Failure("FLET4002", $"Function name '{functionName}' is ambiguous.");
            found = index;
        }
        if (found < 0)
            return Failure("FLET4002", $"Function '{functionName}' was not found.");
        FletFunction function = _bytecodeModule.Functions[found];
        FletValue value = FletValue.FromClosure(new FletClosure(null, found, function, []));
        return InvokeFunctionValue(value, arguments, options);
    }

    /// <summary>
    /// The error a host sees for a value thrown out of generated code. Froglet may throw any value: an Error is
    /// reported as it is, an object of an Error class by its code and message, and anything else — a String
    /// most often — as <c>FLET4000</c> with its display text, which is what the virtual machine reports.
    /// </summary>
    /// <summary>
    /// The error a host reports for what generated code threw: the code and message of the value the script threw or of
    /// the runtime's own error (a division by zero is FLET2002, a thrown Error keeps its code), as the virtual machine
    /// reports an uncaught error, at the place it came from (<see cref="LocateFailure"/>).
    /// </summary>
    public FletRuntimeError DescribeFailure(Exception exception, string filePath)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Exception thrown = Unwrap(exception);
        FletRuntimeError error = ToRuntimeError(IlDynamicOperations.GetExceptionValue(thrown));
        return LocateFailure(error with { FilePath = filePath }, thrown);
    }

    internal static FletRuntimeError ToRuntimeError(FletValue thrown)
    {
        if (thrown.Kind == FletValueKind.Error)
            return thrown.AsError();

        string code = "FLET4000";
        string message = thrown.ToDisplayString();
        if (thrown.Kind == FletValueKind.Object)
        {
            FletObject value = thrown.AsObject();
            if (value.TryGetField("code", out FletValue codeField) && codeField.Kind == FletValueKind.String)
                code = codeField.AsString();
            if (value.TryGetField("message", out FletValue messageField) && messageField.Kind == FletValueKind.String)
                message = messageField.AsString();
        }
        else if (thrown.Kind == FletValueKind.String)
        {
            message = thrown.AsString();
        }

        return new FletRuntimeError(code, message, "<generated-il>", new TextSpan(0, 0), new TextPosition(1, 1));
    }

    /// <summary>Tries to get a generated event handler without throwing for missing events.</summary>
    public bool TryGetEventHandler(string eventName, out FletIlCompiledFunction? handler) =>
        _eventHandlers.TryGetValue(eventName, out handler);

    /// <summary>
    /// Runs the next invocations under at most <paramref name="limit"/> instructions, below the budget the module was
    /// compiled with (<see cref="FletIlCompilationOptions.InstructionBudget"/>): a host giving each event a budget of
    /// its own, as the virtual machine's execution options do (a frame's update a smaller one than the start). A
    /// module compiled without a budget has nothing to limit; a limit above the compiled one is refused.
    /// </summary>
    public void SetInstructionLimit(long limit) => Initializer.Budget?.SetActiveLimit(limit);

    /// <summary>
    /// The handlers of <paramref name="eventName"/>, bound for a call each frame with one Float (its seconds): typed
    /// delegates, so that a call neither reflects nor allocates as <see cref="InvokeEventValues"/> does. Null when the
    /// event has no handler, or one that does not take one Float and return nothing.
    /// </summary>
    public FletIlFrameEvent? BindFrameEvent(string eventName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        if (!_eventHandlerGroups.TryGetValue(eventName, out IReadOnlyList<FletIlCompiledFunction>? handlers) ||
            handlers.Count == 0)
        {
            return null;
        }
        var bound = new Action<double>[handlers.Count];
        for (int index = 0; index < handlers.Count; index++)
        {
            if (!handlers[index].TryBindFrameHandler(out Action<double>? handler))
                return null;
            bound[index] = handler;
        }
        return new FletIlFrameEvent(this, eventName, bound);
    }

    internal void EnterFrameEvent()
    {
        EnsureInitialized();
        EnterExecution();
    }

    internal void ExitFrameEvent() => ExitExecution();

    /// <summary>
    /// <paramref name="error"/> at the span and position of the instruction <paramref name="exception"/> came from:
    /// the innermost frame of its trace in this module's generated code (the instruction that threw, or made the call
    /// that threw), in that instruction's source, as the virtual machine reports a runtime error. The error as it is
    /// when no frame is in this module's code.
    /// </summary>
    public FletRuntimeError LocateFailure(FletRuntimeError error, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(exception);
        // Thrown again on its way up (a finally, a catch that throws on): where it first came from was noted then.
        int index;
        if (exception.Data.Contains(IlDynamicOperations.OriginKey) && exception.Data[IlDynamicOperations.OriginKey] is int origin)
            index = origin;
        else if (_sourceMap is null || !_sourceMap.TryFindInstruction(exception, out index))
            return error;
        if ((uint)index >= (uint)_bytecodeModule.Instructions.Count)
            return error;
        Instruction instruction = _bytecodeModule.Instructions[index];
        if ((uint)instruction.SourceIndex >= (uint)_bytecodeModule.Sources.Count)
            return error;
        SourceText source = _bytecodeModule.Sources[instruction.SourceIndex];
        return error with
        {
            FilePath = source.FilePath,
            Span = instruction.Span,
            Position = source.GetPosition(Math.Clamp(instruction.Span.Start, 0, source.Length)),
        };
    }

    /// <inheritdoc />
    public bool TryGetExportedValue(string name, out FletValue value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        EnsureExportAccess();
        foreach (FletExportedGlobal exportedGlobal in _bytecodeModule.ExportedGlobals)
        {
            if (!string.Equals(exportedGlobal.Name, name, StringComparison.Ordinal))
                continue;

            value = ReadGlobal(exportedGlobal.Slot);
            return true;
        }

        value = FletValue.Null;
        return false;
    }

    /// <inheritdoc />
    public FletObjectHandle GetExportedObject(string name)
    {
        if (!TryGetExportedValue(name, out FletValue value))
            throw new KeyNotFoundException($"Froglet does not export a global named '{name}'.");
        if (value.Kind != FletValueKind.Object)
            throw new InvalidOperationException($"Exported global '{name}' is not a Froglet object.");

        return CreateObjectHandle(value.AsObject());
    }

    /// <inheritdoc />
    public FletTypeHandle GetExportedType(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        EnsureExportAccess();
        foreach (FletClass definition in _bytecodeModule.Classes)
        {
            if (definition.IsExported && string.Equals(definition.Name, name, StringComparison.Ordinal))
                return new FletTypeHandle(this, definition, _handleGeneration);
        }

        throw new KeyNotFoundException($"Froglet does not export a type named '{name}'.");
    }

    /// <summary>Releases the generated IL runtime context and invalidates its handles.</summary>
    public void Dispose()
    {
        if (_isDisposed)
            return;
        if (Volatile.Read(ref _executionState) != 0)
            throw new InvalidOperationException("The Froglet IL module cannot be disposed while it is executing."); // NOSONAR: disposing mid-run would free the state the running code uses; refusing is the contract

        _isDisposed = true;
        _isInitialized = false;
        _handleGeneration++;
        _contextLease.Dispose();
        GC.SuppressFinalize(this);
    }

    internal FletIlCompiledFunction GetFunction(int functionId) => _functions[functionId];

    long IFletRuntimeHandleOwner.HandleGeneration => _handleGeneration;

    bool IFletRuntimeHandleOwner.IsHandleValid(long generation) => IsHandleValid(generation);

    void IFletRuntimeHandleOwner.EnsureHandleAccess(long generation) => EnsureHandleAccess(generation);

    FletObjectHandle IFletRuntimeHandleOwner.CreateObjectHandle(FletObject value) => CreateObjectHandle(value);

    FletValue IFletRuntimeHandleOwner.CopyBoundaryValue(FletValue value) => CopyBoundaryValue(value);

    bool IFletRuntimeHandleOwner.IsRuntimeValueAssignableTo(FletValue value, string typeName) =>
        FletVirtualMachine.IsRuntimeValueAssignableTo(_bytecodeModule, value, typeName);

    FletValue IFletRuntimeHandleOwner.GetStaticFieldValue(FletStaticField field) =>
        CopyBoundaryValue(ReadGlobal(field.GlobalSlot));

    void IFletRuntimeHandleOwner.SetStaticFieldValue(FletStaticField field, FletValue value) =>
        WriteGlobal(field.GlobalSlot, CopyBoundaryValue(value));

    FletExecutionResult IFletRuntimeHandleOwner.InvokeObjectMethod(
        FletObjectHandle owner,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options) =>
        InvokeObjectMethod(owner, method, arguments, options);

    FletExecutionResult IFletRuntimeHandleOwner.InvokeStaticMethod(
        FletTypeHandle owner,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options) =>
        InvokeStaticMethod(owner, method, arguments, options);

    private IReadOnlyList<FletIlCompiledFunction> GetEventHandlers(string eventName)
    {
        if (!_eventHandlerGroups.TryGetValue(eventName, out IReadOnlyList<FletIlCompiledFunction>? handlers))
        {
            throw new KeyNotFoundException(
                $"Froglet event '{eventName}' was not declared in the compiled module.");
        }

        return handlers;
    }

    private object? InvokeGenerated(Func<object?> invocation)
    {
        EnsureInitialized();
        EnterExecution();
        try
        {
            object? result = invocation();
            IlDynamicOperations.Settle(_contextLease.ContextId);
            return result;
        }
        finally
        {
            ExitExecution();
        }
    }

    private FletExecutionResult InvokeObjectMethod(
        FletObjectHandle owner,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options)
    {
        if (!ReferenceEquals(owner.Runtime, this) || !IsHandleValid(owner.Generation))
            return Failure("FLET4005", "The Froglet object handle is invalid.");
        if (arguments.Length != method.ParameterCount)
        {
            return Failure(
                "FLET4006",
                $"Method '{method.Name}' expects {method.ParameterCount} argument(s), " +
                $"but received {arguments.Length}.");
        }
        if (!_functions.TryGetValue(method.FunctionId, out FletIlCompiledFunction? function))
            return Failure("FLET9010", $"Method '{method.Name}' was not emitted into the IL module.");

        FletValue[] invocationArguments = new FletValue[arguments.Length + 1];
        invocationArguments[0] = FletValue.FromObject(owner.Value);
        CopyArguments(method.FunctionId, arguments, invocationArguments.AsSpan(1));
        return InvokeHostFunction(function, invocationArguments, options);
    }

    private FletExecutionResult InvokeStaticMethod(
        FletTypeHandle owner,
        FletMethod method,
        ReadOnlySpan<FletValue> arguments,
        FletExecutionOptions? options)
    {
        if (!ReferenceEquals(owner.Runtime, this) || !IsHandleValid(owner.Generation))
            return Failure("FLET4011", "The Froglet type handle is invalid.");
        if (arguments.Length != method.ParameterCount)
        {
            return Failure(
                "FLET4012",
                $"Static method '{owner.Name}.{method.Name}' expects {method.ParameterCount} argument(s), " +
                $"but received {arguments.Length}.");
        }
        if (!_functions.TryGetValue(method.FunctionId, out FletIlCompiledFunction? function))
            return Failure("FLET9010", $"Static method '{owner.Name}.{method.Name}' was not emitted into the IL module.");

        FletValue[] invocationArguments = new FletValue[arguments.Length];
        CopyArguments(method.FunctionId, arguments, invocationArguments);
        return InvokeHostFunction(function, invocationArguments, options);
    }

    private FletExecutionResult InvokeHostFunction(
        FletIlCompiledFunction function,
        FletValue[] arguments,
        FletExecutionOptions? options)
    {
        if (options is not null && options.InstructionBudget != function.InstructionBudgetLimit)
        {
            string generatedBudget = function.InstructionBudgetLimit?.ToString() ?? "off";
            return Failure(
                "FLET4013",
                $"This IL module was compiled with instruction budget '{generatedBudget}'; " +
                $"the invocation requested '{options.InstructionBudget}'.");
        }
        if (Interlocked.CompareExchange(ref _executionState, 1, 0) != 0)
            return Failure("FLET4007", "The Froglet IL module is already executing.");

        try
        {
            object? result = function.InvokeFletValues(arguments);
            FletValue value = result is null ? FletValue.Null : IlNativeCallOperations.ToFletValue(result);
            return FletExecutionResult.Success(value, function.ExecutedInstructionCount);
        }
        catch (Exception exception)
        {
            // Froglet may throw any value, a String most often; it is not necessarily an Error yet.
            FletRuntimeError error = ToRuntimeError(IlDynamicOperations.GetExceptionValue(Unwrap(exception)));
            return FletExecutionResult.Failure(error, function.ExecutedInstructionCount);
        }
        finally
        {
            Volatile.Write(ref _executionState, 0);
        }
    }

    private void CopyArguments(
        int functionId,
        ReadOnlySpan<FletValue> source,
        Span<FletValue> destination)
    {
        FletFunction definition = _bytecodeModule.Functions[functionId];
        for (int index = 0; index < source.Length; index++)
        {
            destination[index] = definition.Parameters[index].IsReference
                ? source[index]
                : CopyBoundaryValue(source[index]);
        }
    }

    private FletObjectHandle CreateObjectHandle(FletObject value) =>
        new(this, value, _handleGeneration);

    private FletValue CopyBoundaryValue(FletValue value) =>
        IlDynamicOperations.CopyValue(_contextLease.ContextId, value);

    private FletValue ReadGlobal(int slot)
    {
        FieldInfo field = GetGlobalField(slot);
        object? value = field.GetValue(null);
        // A global some closure captures lives in a shared cell, so the global's value is the cell's.
        if (value is FletReferenceCell cell)
            return cell.Value;
        return value is null ? FletValue.Null : IlNativeCallOperations.ToFletValue(value);
    }

    private void WriteGlobal(int slot, FletValue value)
    {
        FieldInfo field = GetGlobalField(slot);
        if (field.GetValue(null) is FletReferenceCell cell)
        {
            cell.Value = value;
            return;
        }
        field.SetValue(null, FletIlCompiledFunction.ConvertFletValue(value, field.FieldType));
    }

    private FieldInfo GetGlobalField(int slot)
    {
        if ((uint)slot >= (uint)_globalFields.Length || _globalFields[slot] is not FieldInfo field)
        {
            string name = (uint)slot < (uint)_bytecodeModule.GlobalNames.Count
                ? _bytecodeModule.GlobalNames[slot]
                : slot.ToString();
            throw new InvalidOperationException($"Global '{name}' was not emitted into the IL module.");
        }

        return field;
    }

    private bool IsHandleValid(long generation) =>
        !_isDisposed && _isInitialized && generation == _handleGeneration;

    private void EnsureHandleAccess(long generation)
    {
        if (!IsHandleValid(generation))
            throw new InvalidOperationException("The Froglet IL runtime handle is no longer valid.");
        if (Volatile.Read(ref _executionState) != 0)
            throw new InvalidOperationException("Froglet handles cannot be accessed while the IL module is executing.");
    }

    private void EnsureExportAccess()
    {
        EnsureInitialized();
        if (Volatile.Read(ref _executionState) != 0)
            throw new InvalidOperationException("Froglet exports cannot be accessed while the IL module is executing.");
    }

    private void EnsureInitialized()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!_isInitialized)
            throw new InvalidOperationException("The Froglet IL module has not completed initialization.");
    }

    private void EnterExecution()
    {
        if (Interlocked.CompareExchange(ref _executionState, 1, 0) != 0)
            throw new InvalidOperationException("The Froglet IL module is already executing.");
    }

    private void ExitExecution() => Volatile.Write(ref _executionState, 0);

    private static FletExecutionResult Failure(string code, string message) =>
        FletExecutionResult.Failure(new FletRuntimeError(
            code,
            message,
            "<generated-il>",
            new TextSpan(0, 0),
            new TextPosition(1, 1)));

    private static Exception Unwrap(Exception exception) =>
        exception is TargetInvocationException { InnerException: not null } target
            ? Unwrap(target.InnerException!)
            : exception;
}
