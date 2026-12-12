using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Compilation.Il;

/// <summary>Runtime services used by generated IL for Froglet values that require dynamic identity.</summary>
public static partial class IlDynamicOperations
{
    private static readonly ContextTable Contexts = new();
    private static int _nextContextId;

    /// <summary>
    /// The live execution contexts, indexed by id. Every dynamic operation of generated code starts with this
    /// lookup, so it is a bounds-checked array read rather than the concurrent dictionary it used to be — a
    /// hash, a bucket walk and an equality test on every record field read and every method call.
    /// </summary>
    /// <remarks>
    /// Ids only grow, so a slot is written once and cleared once. Writers take a lock and publish a new array
    /// when it grows; readers read whichever array is current without one, which is safe because a slot a
    /// reader can reach is only ever cleared after the module that owns it can no longer run.
    /// </remarks>
    private sealed class ContextTable
    {
        private readonly object _gate = new();
        private IlExecutionContext?[] _contexts = new IlExecutionContext?[16];

        public IlExecutionContext this[int id]
        {
            get
            {
                IlExecutionContext?[] contexts = Volatile.Read(ref _contexts);
                return ((uint)id < (uint)contexts.Length ? contexts[id] : null) ??
                    throw new KeyNotFoundException($"The IL execution context {id} is no longer registered.");
            }
            set
            {
                lock (_gate)
                {
                    IlExecutionContext?[] contexts = _contexts;
                    if (id >= contexts.Length)
                    {
                        Array.Resize(ref contexts, Math.Max(id + 1, contexts.Length * 2));
                        Volatile.Write(ref _contexts, contexts);
                    }
                    contexts[id] = value;
                }
            }
        }

        public void TryRemove(int id, out IlExecutionContext? removed)
        {
            lock (_gate)
            {
                removed = (uint)id < (uint)_contexts.Length ? _contexts[id] : null;
                if (removed is not null)
                    _contexts[id] = null;
            }
        }
    }

    /// <summary>The context generated code holds in a static field, to reach it without a lookup.</summary>
    internal static IlExecutionContext GetContext(int contextId) => Contexts[contextId];

    /// <summary>The virtual machine's assignability rule for this context's module.</summary>
    internal static bool IsAssignable(int contextId, FletValue value, string typeName) =>
        Contexts[contextId].IsRuntimeValueAssignableTo(value, typeName);

    internal static IlContextLease Register(BytecodeModule module, FletHost? host)
    {
        int id = Interlocked.Increment(ref _nextContextId);
        Contexts[id] = new IlExecutionContext(module, host);
        return new IlContextLease(id);
    }

    /// <summary>
    /// Gives the context of <paramref name="lease"/> its source map: held strongly by the lease, weakly by the
    /// context, as the method table is (see <see cref="AttachMethods"/>).
    /// </summary>
    internal static IlSourceMap AttachSourceMap(IlContextLease lease, IlSourceMap map)
    {
        lease.SourceMap = map;
        Contexts[lease.ContextId].AttachSourceMap(map);
        return map;
    }

    /// <summary>
    /// Records the methods generated for a context, so calls the generated code makes back into the runtime —
    /// a method on an object, a function value — can find their target.
    /// </summary>
    /// <remarks>
    /// The table is owned by the lease, which the generated type holds in a static field: it lives exactly as
    /// long as the collectible assembly, which lives as long as anything can still call into it — a delegate,
    /// a compiled function, a frame on the stack. The context, which this class's static registry roots, holds
    /// the table only weakly, so the registry never keeps a compiled module alive. Holding the methods weakly
    /// with nothing holding them strongly was the earlier mistake: reflection objects are cached weakly by the
    /// runtime, so a host keeping only a delegate lost every method at the next collection.
    /// </remarks>
    internal static void AttachMethods(IlContextLease lease, Type generatedType)
    {
        Dictionary<int, MethodInfo> methods = [];
        foreach (MethodInfo method in generatedType.GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            string[] parts = method.Name.Split('_', 3);
            if (parts.Length >= 2 && parts[0] == "Froglet" && int.TryParse(parts[1], out int id))
                methods[id] = method;
        }

        lease.Methods = methods;
        Contexts[lease.ContextId].AttachMethods(methods);
    }

    public static FletValue BoxBoolean(bool value) => FletValue.FromBoolean(value);

    public static FletValue BoxInt8(sbyte value) => FletValue.FromInteger(value);

    public static FletValue BoxInt16(short value) => FletValue.FromInteger(value);

    public static FletValue BoxInt32(int value) => FletValue.FromInteger(value);

    public static FletValue BoxInt64(long value) => FletValue.FromInteger(value);

    public static FletValue BoxUInt8(byte value) => FletValue.FromInteger(value);

    public static FletValue BoxUInt16(ushort value) => FletValue.FromInteger(value);

    public static FletValue BoxUInt32(uint value) => FletValue.FromInteger(value);

    public static FletValue BoxUInt64(ulong value) => value <= long.MaxValue
        ? FletValue.FromInteger((long)value)
        : throw new OverflowException("A dynamic Froglet UInt64 value currently requires the Int64 range.");

    public static FletValue BoxFloat32(float value) => FletValue.FromFloat(value);

    public static FletValue BoxFloat64(double value) => FletValue.FromFloat(value);

    public static FletValue BoxString(string? value) => value is null ? FletValue.Null : FletValue.FromString(value);

    /// <summary>
    /// Rebuilds a dimensional constant inside emitted IL. The constant pool is not reachable from a dynamic
    /// method, so the value is reconstructed from the parts the emitter pushed on the stack.
    /// </summary>
    public static FletValue MakeLength(double value, byte unit) =>
        FletValue.FromLength(new Length(value, (LengthUnit)unit));

    /// <summary>Rebuilds a unit constant inside emitted IL, for the same reason as <see cref="MakeLength(double, byte)"/>.</summary>
    public static FletValue MakeLengthUnit(byte unit) => FletValue.FromLengthUnit((LengthUnit)unit);

    // A dynamic value meeting a typed slot of another kind is the contract failure the virtual machine and native
    // C report as FLET2005; without the code it surfaced as FLET4000, an uncaught value, on this tier alone.
    // The kind is tested once, inline; the payload is then read raw rather than through an accessor that tests it
    // again behind a call the JIT will not inline.
    public static bool UnboxBoolean(FletValue value) =>
        RequireKind(value, FletValueKind.Bool, FletTypeFacts.Bool).RawBits != 0;

    public static sbyte UnboxInt8(FletValue value) => checked((sbyte)RequireInteger(value).RawBits);

    public static short UnboxInt16(FletValue value) => checked((short)RequireInteger(value).RawBits);

    public static int UnboxInt32(FletValue value) => checked((int)RequireInteger(value).RawBits);

    public static long UnboxInt64(FletValue value) => RequireInteger(value).RawBits;

    public static byte UnboxUInt8(FletValue value) => checked((byte)RequireInteger(value).RawBits);

    public static ushort UnboxUInt16(FletValue value) => checked((ushort)RequireInteger(value).RawBits);

    public static uint UnboxUInt32(FletValue value) => checked((uint)RequireInteger(value).RawBits);

    public static ulong UnboxUInt64(FletValue value) => checked((ulong)RequireInteger(value).RawBits);

    public static float UnboxFloat32(FletValue value) =>
        IlNumericConversions.ToFloat32Checked(UnboxFloat64(value));

    public static double UnboxFloat64(FletValue value) => value.Kind switch
    {
        FletValueKind.Float => value.RawFloat,
        FletValueKind.Integer => value.RawBits,
        _ => ThrowKindMismatch<double>(value, FletTypeFacts.Float)
    };

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static FletValue RequireKind(FletValue value, FletValueKind kind, string typeName) =>
        value.Kind == kind ? value : ThrowKindMismatch<FletValue>(value, typeName);

    [DoesNotReturn]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static T ThrowKindMismatch<T>(FletValue value, string typeName) =>
        throw new InvalidOperationException(
            $"FLET2005: Expected a value of type '{typeName}', but received '{FletTypeFacts.GetTypeName(value)}'.");

    /// <summary>A returned value of a kind its scalar return type cannot read: the return contract's failure.</summary>
    [DoesNotReturn]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static void FailReturnType(FletValue value, string functionName, string declaredType) =>
        throw new InvalidOperationException(
            $"FLET2006: Function '{functionName}' expects return type '{declaredType}', " +
            $"but returned '{FletTypeFacts.GetTypeName(value)}'.");

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static FletValue RequireInteger(FletValue value) =>
        RequireKind(value, FletValueKind.Integer, FletTypeFacts.Int);

    public static string? UnboxString(FletValue value) => value.Kind == FletValueKind.Null
        ? null
        : (string)RequireKind(value, FletValueKind.String, FletTypeFacts.String).RawReference!;

    public static object? UnboxNull(FletValue value) => value.Kind == FletValueKind.Null
        ? null
        : throw new InvalidOperationException($"Expected Null, found {value.Kind}.");

    public static bool IsTruthy(FletValue value) => value.IsTruthy();

    public static bool Equals(FletValue left, FletValue right) => left.Equals(right);

    public static FletValue MakeEnum(int contextId, int enumId, int variantIndex, FletValue[] payload) =>
        Contexts[contextId].MakeEnum(enumId, variantIndex, payload);

    public static FletValue GetEnumPayload(FletValue subject, int payloadIndex) =>
        subject.Kind == FletValueKind.Enum && (uint)payloadIndex < (uint)subject.AsEnum().Payload.Count
            ? subject.AsEnum().Payload[payloadIndex]
            : throw new InvalidOperationException(
                "FLET2001: Enum payload access does not match the selected variant.");

    public static bool IsEnumVariant(FletValue value, int contextId, int enumId, int variantIndex) =>
        Contexts[contextId].IsEnumVariant(value, enumId, variantIndex);

    public static FletValue Binary(int opCode, FletValue left, FletValue right)
    {
        OpCode operation = (OpCode)opCode;
        if (operation == OpCode.Add && left.Kind == FletValueKind.String && right.Kind == FletValueKind.String)
            return FletValue.FromString(left.AsString() + right.AsString());
        if (left.Kind == FletValueKind.Length || right.Kind == FletValueKind.Length)
            return LengthBinary(operation, left, right);
        if (!IsNumber(left) || !IsNumber(right))
            throw new InvalidOperationException($"FLET2001: Operator '{operation}' requires numeric operands.");
        if (operation is OpCode.Divide or OpCode.Remainder && right.AsFloat() == 0)
            throw new DivideByZeroException("FLET2002: Division by zero.");
        if (left.Kind == FletValueKind.Integer && right.Kind == FletValueKind.Integer)
        {
            long leftValue = left.AsInteger();
            long rightValue = right.AsInteger();
            return FletValue.FromInteger(operation switch
            {
                OpCode.Add => checked(leftValue + rightValue),
                OpCode.Subtract => checked(leftValue - rightValue),
                OpCode.Multiply => checked(leftValue * rightValue),
                OpCode.Divide => checked(leftValue / rightValue),
                OpCode.Remainder => leftValue % rightValue,
                _ => throw new InvalidOperationException($"Unsupported dynamic operation '{operation}'.")
            });
        }
        double leftFloat = left.AsFloat();
        double rightFloat = right.AsFloat();
        return FletValue.FromFloat(operation switch
        {
            OpCode.Add => leftFloat + rightFloat,
            OpCode.Subtract => leftFloat - rightFloat,
            OpCode.Multiply => leftFloat * rightFloat,
            OpCode.Divide => leftFloat / rightFloat,
            OpCode.Remainder => leftFloat % rightFloat,
            _ => throw new InvalidOperationException($"Unsupported dynamic operation '{operation}'.")
        });
    }

    private static FletValue LengthBinary(OpCode operation, FletValue left, FletValue right)
    {
        if (left.Kind == FletValueKind.Length && right.Kind == FletValueKind.Length &&
            operation is OpCode.Add or OpCode.Subtract)
        {
            Length leftLength = left.AsLength();
            Length rightLength = right.AsLength();
            if (leftLength.Unit != rightLength.Unit)
                throw new InvalidOperationException("FLET2001: Length arithmetic requires matching units.");
            double result = operation == OpCode.Add
                ? leftLength.Value + rightLength.Value
                : leftLength.Value - rightLength.Value;
            return MakeLength(result, leftLength.Unit);
        }

        if (left.Kind == FletValueKind.Length && IsNumber(right) &&
            operation is OpCode.Multiply or OpCode.Divide)
        {
            Length length = left.AsLength();
            double scalar = right.AsFloat();
            if (operation == OpCode.Divide && scalar == 0)
                throw new DivideByZeroException("FLET2002: Division by zero.");
            double result = operation == OpCode.Multiply
                ? length.Value * scalar
                : length.Value / scalar;
            return MakeLength(result, length.Unit);
        }

        if (right.Kind == FletValueKind.Length && IsNumber(left) && operation == OpCode.Multiply)
        {
            Length length = right.AsLength();
            return MakeLength(left.AsFloat() * length.Value, length.Unit);
        }

        throw new InvalidOperationException("FLET2001: Invalid dimensional arithmetic.");
    }

    private static FletValue MakeLength(double value, LengthUnit unit)
    {
        if (!double.IsFinite(value))
            throw new OverflowException("FLET2003: Length arithmetic overflow.");
        return FletValue.FromLength(new Length(value, unit));
    }

    public static FletValue Negate(FletValue value) => value.Kind switch
    {
        FletValueKind.Integer => FletValue.FromInteger(checked(-value.AsInteger())),
        FletValueKind.Float => FletValue.FromFloat(-value.AsFloat()),
        FletValueKind.Length => FletValue.FromLength(
            new Length(-value.AsLength().Value, value.AsLength().Unit)),
        _ => throw new InvalidOperationException("FLET2001: Unary '-' requires a number.")
    };

    public static bool Compare(int opCode, FletValue left, FletValue right)
    {
        if (left.Kind == FletValueKind.Length && right.Kind == FletValueKind.Length)
        {
            Length leftLength = left.AsLength();
            Length rightLength = right.AsLength();
            if (leftLength.Unit != rightLength.Unit)
                throw new InvalidOperationException("FLET2001: Length comparison requires matching units.");
            return (OpCode)opCode switch
            {
                OpCode.Less => leftLength.Value < rightLength.Value,
                OpCode.LessOrEqual => leftLength.Value <= rightLength.Value,
                OpCode.Greater => leftLength.Value > rightLength.Value,
                OpCode.GreaterOrEqual => leftLength.Value >= rightLength.Value,
                _ => throw new InvalidOperationException("Unsupported dimensional comparison.")
            };
        }
        if (!IsNumber(left) || !IsNumber(right))
            throw new InvalidOperationException("FLET2001: Comparison requires numeric operands.");
        if (left.Kind == FletValueKind.Integer && right.Kind == FletValueKind.Integer)
        {
            // Two Ints compare as Ints, as the virtual machine compares them: beyond 2^53 two can share a double.
            long leftInteger = left.AsInteger();
            long rightInteger = right.AsInteger();
            return (OpCode)opCode switch
            {
                OpCode.Less => leftInteger < rightInteger,
                OpCode.LessOrEqual => leftInteger <= rightInteger,
                OpCode.Greater => leftInteger > rightInteger,
                OpCode.GreaterOrEqual => leftInteger >= rightInteger,
                _ => throw new InvalidOperationException($"Unsupported comparison opcode '{opCode}'.")
            };
        }
        double leftValue = left.AsFloat();
        double rightValue = right.AsFloat();
        return (OpCode)opCode switch
        {
            OpCode.Less => leftValue < rightValue,
            OpCode.LessOrEqual => leftValue <= rightValue,
            OpCode.Greater => leftValue > rightValue,
            OpCode.GreaterOrEqual => leftValue >= rightValue,
            _ => throw new InvalidOperationException($"Unsupported comparison opcode '{opCode}'.")
        };
    }

    /// <summary>
    /// Answers a runtime type test exactly as the virtual machine does. The module is required: a record
    /// type is nominal, so only the module's own definition table can tell one record type from another.
    /// </summary>
    public static FletValue CheckType(FletValue value, string expectedType, int contextId)
    {
        if (Contexts[contextId].IsRuntimeValueAssignableTo(value, expectedType))
            return value;
        string nominalRecordNote = value.Kind == FletValueKind.Record
            ? " (record type identity does not match)"
            : string.Empty;
        throw new InvalidOperationException(
            $"FLET2005: Expected a value of type '{FletTypeFacts.DisplayRuntimeTypeName(expectedType)}', " +
            $"found '{FletTypeFacts.GetTypeName(value)}'{nominalRecordNote}.");
    }

    /// <summary>
    /// <see cref="CheckType"/> with the contract's checker at hand, as a generated module holds it in a static
    /// field: no lookup of the name on the way to the answer.
    /// </summary>
    internal static FletValue CheckTypeWith(FletValue value, FletTypeChecker checker, int contextId) =>
        checker.Accepts(value) ? value : CheckType(value, checker.Name, contextId);

    /// <summary>The guard of <c>value as T</c>: the value when it is a <c>T</c>, otherwise FLET2012.</summary>
    public static FletValue CastType(FletValue value, string targetType, int contextId)
    {
        if (Contexts[contextId].IsRuntimeValueAssignableTo(value, targetType))
            return value;
        throw new InvalidOperationException(
            "FLET2012: " + FletTypeFacts.DescribeFailedCast(value, FletTypeFacts.DisplayRuntimeTypeName(targetType)));
    }

    public static bool IsType(FletValue value, string expectedType, int contextId) =>
        Contexts[contextId].IsRuntimeValueAssignableTo(value, expectedType);

    /// <summary>
    /// Mirrors the virtual machine's argument contract, which it checks when it enters a call. Typed IL
    /// checks it in the callee's prologue instead, so one check covers calls from IL and calls from a host.
    /// </summary>
    public static void EnsureParameterType(
        FletValue value,
        string runtimeTypeName,
        string parameterName,
        string declaredTypeName,
        int contextId)
    {
        if (Contexts[contextId].IsRuntimeValueAssignableTo(value, runtimeTypeName))
            return;
        throw new InvalidOperationException(
            $"FLET2005: Parameter '{parameterName}' expects '{declaredTypeName}', " +
            $"but received '{FletTypeFacts.GetTypeName(value)}'.");
    }

    /// <summary>Mirrors the virtual machine's return contract, checked when it leaves a call frame.</summary>
    public static FletValue EnsureReturnType(
        FletValue value,
        string runtimeTypeName,
        string functionName,
        string declaredTypeName,
        int contextId)
    {
        if (Contexts[contextId].IsRuntimeValueAssignableTo(value, runtimeTypeName))
            return value;
        throw new InvalidOperationException(
            $"FLET2006: Function '{functionName}' expects return type '{declaredTypeName}', " +
            $"but returned '{FletTypeFacts.GetTypeName(value)}'.");
    }

    public static FletValue CopyValue(int contextId, FletValue value) => Contexts[contextId].CopyValue(value);

    /// <summary>The running module's context as a runtime, for helpers that build collections it owns.</summary>
    internal static IFletObjectRuntime GetRuntime(int contextId) => Contexts[contextId];

    public static FletValue CreateError(FletValue[] arguments)
    {
        if (arguments.Length is < 1 or > 2)
            throw new InvalidOperationException("FLET9027: Error construction requires one or two arguments.");

        string code = arguments.Length == 2
            ? RequireErrorString(arguments[0], "code")
            : "FLET4000";
        string message = RequireErrorString(arguments[^1], "message");
        return FletValue.FromError(CreateRuntimeError(code, message));
    }

    public static Exception CreateThrownException(FletValue value) => new FletIlThrownException(value);

    /// <summary>
    /// The filter of every <c>catch</c> generated code holds: whether a script may catch <paramref name="thrown"/>.
    /// Not an exhausted budget nor a call stack too deep (the virtual machine ends the execution there, out of the
    /// script's reach), wrapped or not by something they went through; and not what is the host's own trouble, which
    /// the virtual machine lets out to the host (no memory left, no stack left).
    /// </summary>
    public static bool IsCatchableByScript(object thrown) =>
        thrown is Exception exception && Find(exception, static candidate => IsLimit(candidate) || IsHostTrouble(candidate), 0) is null;

    private static bool IsHostTrouble(Exception exception) =>
        exception is OutOfMemoryException or InsufficientExecutionStackException or StackOverflowException
            or AccessViolationException or ThreadInterruptedException;

    // The first exception matching, in an exception and all it wraps: its InnerException, and every one an
    // AggregateException holds (a limit may sit in any of them, not only the first). To a depth no real chain reaches.
    private static Exception? Find(Exception? exception, Func<Exception, bool> matches, int depth)
    {
        for (; exception is not null && depth < 64; exception = exception.InnerException, depth++)
        {
            if (matches(exception))
                return exception;
            if (exception is AggregateException aggregate)
            {
                foreach (Exception inner in aggregate.InnerExceptions)
                {
                    if (Find(inner, matches, depth + 1) is { } found)
                        return found;
                }
                return null;
            }
        }
        // Deeper than any chain a runtime makes: refused rather than left unlooked at.
        return exception;
    }

    /// <summary>Where an exception thrown again was first thrown (a bytecode instruction), kept in its Data.</summary>
    internal const string OriginKey = "Froglet.Il.Origin";

    /// <summary>
    /// <paramref name="exception"/>, about to be thrown again by generated code (a finally, a defer, a catch that
    /// throws on): the instruction it first came from is noted on it, since throwing it again starts its trace anew.
    /// Thrown with a plain throw, not with its whole trace kept: that trace would grow with each level it rises
    /// through, a cost in the square of a recursion's depth.
    /// </summary>
    public static Exception PrepareRethrow(int contextId, Exception exception)
    {
        if (!exception.Data.Contains(OriginKey) &&
            Contexts[contextId].SourceMap is { } map && map.TryFindInstruction(exception, out int instruction))
        {
            exception.Data[OriginKey] = instruction;
        }
        return exception;
    }

    /// <summary>Whether <paramref name="exception"/> is the end of a budget or of the call stack's depth.</summary>
    internal static bool IsLimit(Exception exception) =>
        exception is FletIlInstructionBudgetExceededException or FletIlCallDepthExceededException;

    /// <summary>The limit exception <paramref name="exception"/> is or wraps, if any.</summary>
    internal static Exception? FindLimit(Exception? exception) =>
        Find(exception, static candidate => IsLimit(candidate), 0) is { } found && IsLimit(found) ? found : null;

    public static FletValue GetExceptionValue(Exception exception)
    {
        // A limit reached under something that wrapped it is that limit.
        exception = FindLimit(exception) ?? exception;
        if (exception is FletIlThrownException thrown)
            return thrown.Value;

        string code = exception switch
        {
            DivideByZeroException => "FLET2002",
            OverflowException => "FLET2003",
            FletIlInstructionBudgetExceededException => "FLET5001",
            FletIlCallDepthExceededException => "FLET5002",
            _ => TryReadErrorCode(exception.Message, out string parsedCode) ? parsedCode : "FLET4000"
        };
        string message = StripErrorCode(exception.Message, code);
        return FletValue.FromError(CreateRuntimeError(code, message));
    }

    /// <summary>
    /// The address of an extern, for the typed call generated code makes through it. Generated code caches
    /// the answer in a static field, so this runs once per extern per module until it succeeds.
    /// </summary>
    public static nint ResolveExtern(int contextId, int externId) => Contexts[contextId].ResolveExtern(externId);

    /// <summary>
    /// Calls an extern through the marshalling the virtual machine uses, for the signatures generated code
    /// does not call directly: a list, a record, a String, a Pointer, or an owned result.
    /// </summary>
    public static FletValue CallExtern(int contextId, int externId, FletValue[] arguments) =>
        Contexts[contextId].CallExtern(externId, arguments);

    /// <summary>
    /// <see cref="CallExtern"/> for a declaration with <c>ref</c> parameters: each argument of a <c>ref</c> scalar
    /// or pointer is the variable's value going in, and is replaced by what the library left in it, which the
    /// generated code then stores back through its reference.
    /// </summary>
    public static FletValue CallExternWithReferences(int contextId, int externId, FletValue[] arguments) =>
        Contexts[contextId].CallExternWithReferences(externId, arguments);

    public static FletValue CreateObject(int contextId, int classId) => Contexts[contextId].CreateObject(classId);

    public static FletValue GetObjectField(FletValue receiver, int fieldSlot, int classId) =>
        GetObject(receiver, fieldSlot, classId).GetField(fieldSlot);

    public static FletValue MakeRecord(int contextId, int recordId, FletValue[] fields) =>
        Contexts[contextId].MakeRecord(recordId, fields);

    public static FletValue CopyRecord(int contextId, int recordId, FletValue receiver) =>
        Contexts[contextId].CopyRecord(recordId, receiver);

    public static FletValue GetRecordField(int contextId, int recordId, int fieldIndex, FletValue receiver) =>
        Contexts[contextId].GetRecordField(recordId, fieldIndex, receiver);

    public static FletValue UpdateRecordField(
        int contextId,
        int recordId,
        int fieldIndex,
        FletValue receiver,
        FletValue value) =>
        Contexts[contextId].UpdateRecordField(recordId, fieldIndex, receiver, value);

    public static FletValue MakeFunctionValue(int contextId, int functionId, FletReferenceCell[] cells) =>
        Contexts[contextId].MakeFunctionValue(functionId, cells);

    /// <summary>
    /// The id of a function value typed IL built from one of <paramref name="functions"/> (its module's functions),
    /// which <see cref="IlExecutionContext.CallFunctionValue"/> would call through that id's method; -1 for any
    /// other value, which takes the general path.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int OwnFunctionId(FletValue value, FletFunction[] functions)
    {
        if (value.Kind != FletValueKind.Function)
            return -1;
        // Only FletValue.FromClosure makes a Function: the kind tested, the reference is a closure.
        FletClosure closure = Unsafe.As<FletClosure>(value.RawReference)!;
        int functionId = closure.FunctionId;
        return closure.Owner is null && (uint)functionId < (uint)functions.Length &&
            ReferenceEquals(functions[functionId], closure.Function)
                ? functionId
                : -1;
    }

    /// <summary>
    /// The function value of a closure typed IL just built: FletValue.FromClosure without its null test, whose throw
    /// kept the JIT from inlining it, so building a closure paid a call.
    /// </summary>
    /// <remarks>Typed as object only because FletClosure is internal: generated code passes the closure it built.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue NewClosureValue(object closure) =>
        NewFletValue(FletValueKind.Function, 0, closure, 0);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern FletValue NewFletValue(FletValueKind kind, long bits, object? reference, byte auxiliary);

    /// <summary>The captured cells of a function value <see cref="OwnFunctionId"/> accepted.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletReferenceCell[] ClosureCells(FletValue value) => Unsafe.As<FletClosure>(value.RawReference)!.Cells;

    /// <summary>A ref to a shared cell, the value the VM pushes for a captured local, global or upvalue.</summary>
    public static FletValue MakeCellReference(FletReferenceCell cell) => FletValue.FromReferenceCell(cell);

    public static FletValue CallFunctionValue(int contextId, FletValue target, FletValue[] arguments) =>
        Contexts[contextId].CallFunctionValue(target, arguments);

    /// <summary>The class id of an object, or -1 for anything else: the index of a class-id dispatch table.</summary>
    public static int ObjectClassId(object? reference) =>
        reference is FletObject target ? target.ClassDefinition.Id : -1;

    public static FletValue CallObjectMethod(FletValue receiver, string memberName, FletValue[] arguments)
    {
        if (receiver.Kind != FletValueKind.Object)
            throw new InvalidOperationException("FLET2404: Method calls on Froglet objects require an object receiver.");

        FletObject target = receiver.AsObject();
        FletMethod? method = target.ClassDefinition.FindMethod(memberName);
        if (method is null)
        {
            throw new InvalidOperationException(
                $"FLET2404: Class '{target.ClassDefinition.Name}' has no method '{memberName}'.");
        }
        if (method.IsAbstract || method.FunctionId < 0)
        {
            throw new InvalidOperationException(
                $"FLET2405: Abstract method '{target.ClassDefinition.Name}.{memberName}' has no implementation.");
        }

        return ((IlExecutionContext)target.Owner).InvokeMethod(target, method, arguments);
    }

    public static FletValue SetObjectField(
        FletValue receiver,
        FletValue value,
        int fieldSlot,
        int classId,
        bool allowReadOnly)
    {
        FletObject target = GetObject(receiver, fieldSlot, classId);
        FletField field = target.ClassDefinition.Fields[fieldSlot];
        if (field.IsConst)
            throw new InvalidOperationException($"FLET2402: Cannot assign to constant field '{field.Name}'.");
        ((IlExecutionContext)target.Owner).EnsureFieldAssignable(value, field);
        target.SetField(fieldSlot, value);
        return value;
    }

    public static FletValue CreateObjectFieldReference(FletValue receiver, int fieldSlot, int classId)
    {
        FletObject target = GetObject(receiver, fieldSlot, classId);
        FletField field = target.ClassDefinition.Fields[fieldSlot];
        if (field.IsConst)
            throw new InvalidOperationException($"FLET2402: Cannot reference constant field '{field.Name}'.");
        return FletValue.FromObjectFieldReference(target, fieldSlot);
    }

    // The emitter allocates this array with `newarr` on every execution and drops it here, so the list takes
    // it instead of copying it.
    public static FletValue CreateList(int contextId, FletValue[] values) =>
        Contexts[contextId].CreateListOwning(values);

    public static void AppendChildren(FletValue target, FletValue value)
    {
        if (target.Kind != FletValueKind.List)
            throw new InvalidOperationException("FLET9020: Child accumulator must be a List.");
        if (!target.AsList().TryAppendChildren(value))
            throw new InvalidOperationException("FLET2027: A cyclic List cannot be flattened as children.");
    }

    public static FletValue CreateMap(int contextId, FletValue[] values) =>
        Contexts[contextId].CreateMap(values);

    public static FletValue CreateCollection(int contextId, int kind) =>
        Contexts[contextId].CreateEmptyCollection((FletValueKind)kind);

    // The source is first so the emitter passes it as it sits on the stack, with no swap.
    public static FletValue CreateCollectionFrom(FletValue source, int kind)
    {
        if (!FletCollectionFactory.AcceptsSource((FletValueKind)kind))
            throw new InvalidOperationException("FLET9032: This collection kind takes no source value.");
        if (!FletCollectionFactory.TryCreateFrom((FletValueKind)kind, source, out FletValue built, out var failure))
            throw new InvalidOperationException($"{failure!.Value.Code}: {failure.Value.Message}");
        return built;
    }

    public static FletValue GetIndex(FletValue receiver, FletValue index)
    {
        // A Map first: typed IL answers a list in range inline, so a map is what reaches here most.
        if (receiver.Kind == FletValueKind.Map && receiver.AsMap().TryGetValue(index, out FletValue value))
            return value;
        if (receiver.Kind == FletValueKind.List)
            return receiver.AsList()[GetListIndex(index, receiver.AsList().Count)];
        if (receiver.Kind == FletValueKind.Deque)
            return receiver.AsDeque()[GetDequeIndex(index, receiver.AsDeque().Count)];
        if (receiver.Kind == FletValueKind.PersistentList)
        {
            FletPersistentList persistent = receiver.AsPersistentList();
            return persistent[GetCollectionIndex(index, persistent.Count, "PersistentList")];
        }
        if (receiver.Kind == FletValueKind.PersistentMap)
        {
            return receiver.AsPersistentMap().TryGetValue(index, out FletValue persistentValue)
                ? persistentValue
                : throw new InvalidOperationException(
                    $"FLET2502: PersistentMap does not contain key '{index.ToDisplayString()}'.");
        }
        if (receiver.Kind == FletValueKind.SlotMap)
        {
            return index.Kind == FletValueKind.Integer &&
                   receiver.AsSlotMap().TryGet(index.AsInteger(), out FletValue slotValue)
                ? slotValue
                : throw new InvalidOperationException($"FLET2509: "+$"SlotMap has no live value for handle '{index.ToDisplayString()}': it was removed, or never issued.");
        }
        if (receiver.Kind == FletValueKind.SortedMap)
        {
            return receiver.AsSortedMap().TryGetValue(index, out FletValue sortedValue)
                ? sortedValue
                : throw new InvalidOperationException(
                    $"FLET2502: SortedMap does not contain key '{index.ToDisplayString()}'.");
        }
        if (receiver.Kind == FletValueKind.Map)
            throw new InvalidOperationException($"FLET2502: Map does not contain key '{index.ToDisplayString()}'.");
        throw NotIndexable(receiver, "indexing");
    }

    // A Map inline: typed IL stores into a list in range itself, so a map is what reaches here most.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FletValue SetIndex(FletValue receiver, FletValue index, FletValue value)
    {
        if (receiver.Kind != FletValueKind.Map)
            return SetIndexSlowly(receiver, index, value);
        FletValueAccess.Map(receiver).Set(index, value);
        return value;
    }

    private static FletValue SetIndexSlowly(FletValue receiver, FletValue index, FletValue value)
    {
        if (receiver.Kind == FletValueKind.List)
        {
            FletList list = receiver.AsList();
            list[GetListIndex(index, list.Count)] = value;
            return value;
        }
        if (receiver.Kind == FletValueKind.Deque)
        {
            FletDeque deque = receiver.AsDeque();
            deque[GetDequeIndex(index, deque.Count)] = value;
            return value;
        }
        if (receiver.Kind == FletValueKind.SlotMap)
        {
            if (index.Kind != FletValueKind.Integer || !receiver.AsSlotMap().Set(index.AsInteger(), value))
                throw new InvalidOperationException($"FLET2509: "+$"SlotMap has no live value for handle '{index.ToDisplayString()}': it was removed, or never issued.");
            return value;
        }
        if (receiver.Kind == FletValueKind.SortedMap)
        {
            FletSortedMap sorted = receiver.AsSortedMap();
            if (!sorted.TryAccept(index))
            {
                throw new InvalidOperationException(
                    "FLET2508: A SortedMap orders numbers or Strings, one kind per collection, and cannot hold " +
                    $"'{FletTypeFacts.GetTypeName(index)}' {index.ToDisplayString()} here.");
            }
            sorted.Set(index, value);
            return value;
        }
        throw NotIndexable(receiver, "indexed assignment");
    }

    public static FletValue SetIndexValues(FletValue[] values)
    {
        if (values.Length != 3)
            throw new InvalidOperationException("SetIndex requires exactly three values.");
        return SetIndex(values[0], values[1], values[2]);
    }

    public static FletValue CreateIndexReference(FletValue receiver, FletValue index)
    {
        if (receiver.Kind is not FletValueKind.List and not FletValueKind.Map and not FletValueKind.Deque and
            not FletValueKind.SortedMap and not FletValueKind.SlotMap)
            throw NotIndexable(receiver, "indexed assignment");
        return FletValue.FromIndexReference(receiver, index);
    }

    public static FletValue SliceList(
        int contextId,
        FletValue receiver,
        FletValue startValue,
        FletValue endValue,
        FletValue stepValue)
    {
        if (receiver.Kind != FletValueKind.List)
            throw NotIndexable(receiver, "slicing");
        long? rawStart = GetSlicePart(startValue);
        long? rawEnd = GetSlicePart(endValue);
        long step = GetSlicePart(stepValue) ?? 1;
        if (step == 0)
            throw new InvalidOperationException("FLET2506: A List slice step cannot be zero.");

        FletList source = receiver.AsList();
        bool forward = step > 0;
        long start = forward
            ? NormalizeForward(rawStart, source.Count, 0)
            : NormalizeReverse(rawStart, source.Count, source.Count - 1L);
        long end = forward
            ? NormalizeForward(rawEnd, source.Count, source.Count)
            : NormalizeReverse(rawEnd, source.Count, -1);
        // One exact array, in the source's form (FletList.Slice, shared with the virtual machine).
        return Contexts[contextId].CreateSlice(source, start, end, step);
    }

    /// <summary>
    /// <see cref="SliceList"/> for <c>list[start:end]</c> with both bounds typed Int and no step: the same checks in
    /// the same order, without boxing the bounds.
    /// </summary>
    public static FletValue SliceListRange(FletValue receiver, long start, long end, int contextId)
    {
        if (receiver.Kind != FletValueKind.List)
            throw NotIndexable(receiver, "slicing");
        FletList source = (FletList)receiver.RawReference!;
        long from = NormalizeForward(start, source.Count, 0);
        long to = NormalizeForward(end, source.Count, source.Count);
        // A run of Ints is one typed copy, where the general slice copies through an untyped Array.
        if (from < to && source.HoldsIntegers && source.Storage is long[] integers)
            return Contexts[contextId].CreateIntegerList(integers.AsSpan((int)from, (int)(to - from)).ToArray());
        return Contexts[contextId].CreateSlice(source, from, to, 1);
    }

    public static long GetIterationVersion(FletValue collection)
    {
        GetCollectionState(collection, out _, out int version);
        return version;
    }

    public static long GetIterationCount(FletValue collection, long expectedVersion)
    {
        ValidateIterationVersion(collection, expectedVersion, out int count);
        return count;
    }

    public static FletValue GetIterationItem(FletValue collection, long index, long expectedVersion)
    {
        ValidateIterationVersion(collection, expectedVersion, out int count);
        int normalized = GetListIndex(FletValue.FromInteger(index), count);
        return collection.Kind switch
        {
            FletValueKind.List => collection.AsList()[normalized],
            FletValueKind.Map => collection.AsMap().GetKeyAt(normalized),
            FletValueKind.Set => collection.AsSet().GetKeyAt(normalized),
            FletValueKind.PersistentList => collection.AsPersistentList()[normalized],
            FletValueKind.PersistentMap => collection.AsPersistentMap().GetKeyAt(normalized),
            FletValueKind.SortedSet => collection.AsSortedSet().GetKeyAt(normalized),
            FletValueKind.SortedMap => collection.AsSortedMap().GetKeyAt(normalized),
            FletValueKind.SlotMap => collection.AsSlotMap()[normalized],
            _ => collection.AsDeque()[normalized]
        };
    }

    /// <summary>The value half of <c>for (key, value in map)</c>: the virtual machine's GetIterationValue.</summary>
    public static FletValue GetIterationValue(FletValue collection, long index, long expectedVersion)
    {
        if (collection.Kind is not (FletValueKind.Map or FletValueKind.SortedMap or FletValueKind.PersistentMap))
        {
            throw new InvalidOperationException(
                $"FLET2503: Type '{FletTypeFacts.GetTypeName(collection)}' has no values to iterate: " +
                "for (key, value in …) takes a Map, SortedMap or PersistentMap.");
        }
        ValidateIterationVersion(collection, expectedVersion, out int count);
        int normalized = GetListIndex(FletValue.FromInteger(index), count);
        return collection.Kind switch
        {
            FletValueKind.Map => collection.AsMap().GetValueAt(normalized),
            FletValueKind.SortedMap => collection.AsSortedMap().GetValueAt(normalized),
            _ => collection.AsPersistentMap().GetValueAt(normalized)
        };
    }

    public static long CheckRangeStep(long step)
    {
        if (step == 0)
            throw new InvalidOperationException("FLET2505: A range step cannot be zero.");
        return step;
    }

    public static FletValue GetNativeProperty(
        int contextId,
        FletValue receiver,
        string memberName,
        string filePath,
        int spanStart,
        int spanLength) =>
        TryGetInlineLengthProperty(receiver, memberName, out FletValue inlineMember)
            ? inlineMember
            : Contexts[contextId].InvokeNativePropertyDirect(receiver, memberName, filePath, spanStart, spanLength);

    /// <summary>
    /// Mirrors the inline Length members the VM answers directly (see the property path of
    /// <c>FletVirtualMachine</c>). A Length is not a host-registered type, so the member would otherwise be
    /// reported as missing by typed IL while the VM resolves it.
    /// </summary>
    private static bool TryGetInlineLengthProperty(FletValue receiver, string memberName, out FletValue member)
    {
        if (receiver.Kind == FletValueKind.Length)
        {
            switch (memberName)
            {
                case "value":
                    member = FletValue.FromFloat(receiver.AsLength().Value);
                    return true;
                case "unit":
                    member = FletValue.FromLengthUnit(receiver.AsLength().Unit);
                    return true;
            }
        }

        member = FletValue.Null;
        return false;
    }

    public static FletValue CallNativeMethod(
        int contextId,
        FletValue receiver,
        string memberName,
        FletValue[] arguments,
        string filePath,
        int spanStart,
        int spanLength) =>
        Contexts[contextId].InvokeNativeMember(
            receiver, memberName, NativeMemberKind.Method, arguments, filePath, spanStart, spanLength);

    // A native method called with up to three arguments: laid out, after the receiver, in a buffer the context keeps
    // for its depth of native calls, where CallNativeMethod allocates two arrays a call (FL6).
    public static FletValue CallNativeMethod0(int contextId, FletValue receiver, string memberName,
        string filePath, int spanStart, int spanLength) =>
        Contexts[contextId].InvokeNativeMethodDirect(receiver, memberName, 0, default, default, default, filePath, spanStart, spanLength);

    public static FletValue CallNativeMethod1(int contextId, FletValue receiver, string memberName, FletValue first,
        string filePath, int spanStart, int spanLength) =>
        Contexts[contextId].InvokeNativeMethodDirect(receiver, memberName, 1, first, default, default, filePath, spanStart, spanLength);

    public static FletValue CallNativeMethod2(int contextId, FletValue receiver, string memberName, FletValue first, FletValue second,
        string filePath, int spanStart, int spanLength) =>
        Contexts[contextId].InvokeNativeMethodDirect(receiver, memberName, 2, first, second, default, filePath, spanStart, spanLength);

    public static FletValue CallNativeMethod3(int contextId, FletValue receiver, string memberName, FletValue first, FletValue second,
        FletValue third, string filePath, int spanStart, int spanLength) =>
        Contexts[contextId].InvokeNativeMethodDirect(receiver, memberName, 3, first, second, third, filePath, spanStart, spanLength);

    public static FletValue CreateNativePropertyReference(
        int contextId,
        FletValue receiver,
        string memberName)
    {
        IlExecutionContext context = Contexts[contextId];
        NativeMemberDescriptor member = context.ResolveNativeMember(receiver, memberName, NativeMemberKind.Property);
        if (!member.IsWritable)
            throw new InvalidOperationException(
                $"FLET3004: Native property '{receiver.NativeTypeName}.{memberName}' is not writable.");
        return FletValue.FromNativePropertyReference(receiver, member);
    }

    public static FletValue LoadReference(int contextId, FletValue reference) =>
        Contexts[contextId].LoadReference(reference);

    public static FletValue StoreReference(int contextId, FletValue reference, FletValue value)
    {
        Contexts[contextId].StoreReference(reference, value);
        return value;
    }

    private static FletObject GetObject(FletValue receiver, int fieldSlot, int classId)
    {
        if (receiver.Kind != FletValueKind.Object)
            throw new InvalidOperationException("FLET2401: Field access requires a Froglet object.");
        FletObject value = receiver.AsObject();
        if (!value.ClassDefinition.IsCompatibleWithClassId(classId) ||
            (uint)fieldSlot >= (uint)value.ClassDefinition.Fields.Count)
        {
            throw new InvalidOperationException(
                $"FLET2401: Invalid field access for class '{value.ClassDefinition.Name}'.");
        }
        return value;
    }

    private static int GetListIndex(FletValue value, int count)
    {
        if (value.Kind == FletValueKind.Integer)
        {
            long candidate = value.AsInteger();
            if (candidate < 0)
                candidate += count;
            if (candidate >= 0 && candidate < count)
                return (int)candidate;
        }
        throw new InvalidOperationException("FLET2501: List index must be an Int within bounds.");
    }

    private static int GetDequeIndex(FletValue value, int count) => GetCollectionIndex(value, count, "Deque");

    private static int GetCollectionIndex(FletValue value, int count, string collectionName)
    {
        if (value.Kind == FletValueKind.Integer)
        {
            long candidate = value.AsInteger();
            if (candidate < 0)
                candidate += count;
            if (candidate >= 0 && candidate < count)
                return (int)candidate;
        }
        throw new InvalidOperationException($"FLET2501: {collectionName} index must be an Int within bounds.");
    }

    private static long? GetSlicePart(FletValue value) => value.Kind switch
    {
        FletValueKind.Null => null,
        FletValueKind.Integer => value.AsInteger(),
        _ => throw new InvalidOperationException("FLET2501: List slice bounds must be Int values.")
    };

    private static long NormalizeForward(long? value, int count, long fallback)
    {
        long index = value ?? fallback;
        if (value.HasValue && index < 0)
            index += count;
        return Math.Clamp(index, 0, count);
    }

    private static long NormalizeReverse(long? value, int count, long fallback)
    {
        long index = value ?? fallback;
        if (value.HasValue && index < 0)
            index += count;
        return Math.Clamp(index, -1, count - 1L);
    }


    private static void GetCollectionState(FletValue collection, out int count, out int version)
    {
        if (collection.Kind == FletValueKind.List)
        {
            count = collection.AsList().Count;
            version = collection.AsList().Version;
            return;
        }
        if (collection.Kind == FletValueKind.Map)
        {
            count = collection.AsMap().Count;
            version = collection.AsMap().Version;
            return;
        }
        if (collection.Kind == FletValueKind.Set)
        {
            count = collection.AsSet().Count;
            version = collection.AsSet().Version;
            return;
        }
        if (collection.Kind == FletValueKind.Deque)
        {
            count = collection.AsDeque().Count;
            version = collection.AsDeque().Version;
            return;
        }
        if (collection.Kind == FletValueKind.PersistentList)
        {
            count = collection.AsPersistentList().Count;
            version = 0;
            return;
        }
        if (collection.Kind == FletValueKind.PersistentMap)
        {
            count = collection.AsPersistentMap().Count;
            version = 0;
            return;
        }
        if (collection.Kind == FletValueKind.SortedSet)
        {
            count = collection.AsSortedSet().Count;
            version = collection.AsSortedSet().Version;
            return;
        }
        if (collection.Kind == FletValueKind.SortedMap)
        {
            count = collection.AsSortedMap().Count;
            version = collection.AsSortedMap().Version;
            return;
        }
        if (collection.Kind == FletValueKind.SlotMap)
        {
            count = collection.AsSlotMap().Count;
            version = collection.AsSlotMap().Version;
            return;
        }
        throw new InvalidOperationException(
            $"FLET2503: Type '{FletTypeFacts.GetTypeName(collection)}' is not iterable.");
    }

    private static void ValidateIterationVersion(FletValue collection, long expectedVersion, out int count)
    {
        GetCollectionState(collection, out count, out int version);
        if (expectedVersion != version)
        {
            throw new InvalidOperationException(
                "FLET2504: A collection cannot be modified while it is being iterated.");
        }
    }

    private static InvalidOperationException NotIndexable(FletValue receiver, string operation) =>
        new($"FLET2503: Type '{FletTypeFacts.GetTypeName(receiver)}' does not support {operation}.");

    private static bool IsNumber(FletValue value) =>
        value.Kind is FletValueKind.Integer or FletValueKind.Float;

    private static string RequireErrorString(FletValue value, string argumentName)
    {
        if (value.Kind != FletValueKind.String)
            throw new InvalidOperationException($"FLET2005: Error {argumentName} must be a String.");
        return value.AsString();
    }

    private static FletRuntimeError CreateRuntimeError(string code, string message) =>
        new(code, message, "<generated-il>", new TextSpan(0, 0), new TextPosition(1, 1));

    private static bool TryReadErrorCode(string message, out string code)
    {
        int separator = message.IndexOf(':');
        if (separator > 0)
        {
            string candidate = message[..separator].Trim();
            if (candidate.StartsWith("FLET", StringComparison.Ordinal) &&
                candidate.Length > 4 &&
                candidate[4..].All(char.IsDigit))
            {
                code = candidate;
                return true;
            }
        }

        code = string.Empty;
        return false;
    }

    private static string StripErrorCode(string message, string code)
    {
        string prefix = code + ":";
        return message.StartsWith(prefix, StringComparison.Ordinal)
            ? message[prefix.Length..].TrimStart()
            : message;
    }

    /// <summary>The failure of a function a native member called, on its way back through the native (InvokeNative).</summary>
    private sealed class IlCallbackException(Exception inner) : Exception(inner.Message, inner);

    /// <summary>
    /// A Froglet value thrown out of generated code. Its message is the error's own <c>"FLETxxxx: message"</c>,
    /// the form every other runtime error takes, so a host reading an uncaught <c>throw</c>, <c>panic</c> or
    /// failed <c>assert</c> sees the code the virtual machine reports.
    /// </summary>
    private sealed class FletIlThrownException(FletValue value) : Exception(Describe(value))
    {
        public FletValue Value { get; } = value;

        private static string Describe(FletValue value) => value.Kind switch
        {
            FletValueKind.Error => $"{value.AsError().Code}: {value.AsError().Message}",
            FletValueKind.String => $"FLET4000: {value.AsString()}",
            _ => $"A Froglet value of type '{FletTypeFacts.GetTypeName(value)}' was thrown."
        };
    }

    internal sealed partial class IlExecutionContext(BytecodeModule module, FletHost? host) : IFletObjectRuntime
    {
        /// <summary>The lease's method table, held weakly: see <see cref="IlDynamicOperations.AttachMethods"/>.</summary>
        private WeakReference<IReadOnlyDictionary<int, MethodInfo>>? _methods;
        private long _nextIdentity = 1;

        public nint ResolveExtern(int externId) => ResolveExtern(externId, out _);

        private nint ResolveExtern(int externId, out nint release)
        {
            FletExternFunction declaration = module.Externs[externId];
            if (!FletExternCalls.TryResolve(host, module, declaration, out nint address, out release,
                    out string? code, out string? message))
            {
                throw new InvalidOperationException($"{code}: {message}");
            }
            return address;
        }

        public FletValue CallExtern(int externId, FletValue[] arguments)
        {
            FletExternFunction declaration = module.Externs[externId];
            nint address = ResolveExtern(externId, out nint release);
            return FletExternCalls.Invoke(
                FletExternCalls.GetStub(declaration),
                address,
                declaration,
                arguments,
                module,
                release);
        }

        public FletValue CallExternWithReferences(int externId, FletValue[] arguments)
        {
            FletExternFunction declaration = module.Externs[externId];
            nint address = ResolveExtern(externId, out nint release);
            FletValue[] written = new FletValue[arguments.Length];
            FletValue result = FletExternCalls.Invoke(
                FletExternCalls.GetStub(declaration),
                address,
                declaration,
                arguments,
                module,
                release,
                written);
            for (int index = 0; index < arguments.Length; index++)
            {
                if (declaration.Parameters[index] is { IsReference: true, IsList: false })
                    arguments[index] = written[index];
            }
            return result;
        }

        // The checker of each contract string, by reference: contract strings come from the module's definitions
        // and the emitted code, so a reference lookup finds the checker without hashing the name. The cap guards
        // against built names, which go to the module's cache by content instead.
        private const int MaximumCheckersByReference = 4096;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, FletTypeChecker> _checkers =
            new(ReferenceEqualityComparer.Instance);

        /// <summary>The checker of a contract, the same one for every check of the same string.</summary>
        public FletTypeChecker GetTypeChecker(string expectedTypeName)
        {
            if (_checkers.TryGetValue(expectedTypeName, out FletTypeChecker? checker))
                return checker;
            checker = module.GetTypeChecker(expectedTypeName);
            if (_checkers.Count < MaximumCheckersByReference)
                _checkers[expectedTypeName] = checker;
            return checker;
        }

        /// <summary>The virtual machine's own assignability rule, applied to this module's definitions.</summary>
        public bool IsRuntimeValueAssignableTo(FletValue value, string expectedTypeName) =>
            GetTypeChecker(expectedTypeName).Accepts(value);

        public void EnsureFieldAssignable(FletValue value, FletField field)
        {
            if (field.TypeName is not null && !IsRuntimeValueAssignableTo(
                    value, field.RuntimeTypeName ?? field.TypeName))
            {
                throw new InvalidOperationException(
                    $"FLET2403: Field '{field.Name}' expects '{field.TypeName}', " +
                    $"but received '{FletTypeFacts.GetTypeName(value)}'.");
            }
        }

        /// <summary>The next object identity, drawn from the counter every identity of this module shares.</summary>
        public long NextIdentity() => _nextIdentity++;

        /// <summary>
        /// Draws identities that nothing will hold: the ones the virtual machine spends on the default
        /// collections of a struct copy before it overwrites them, which shift every later identity.
        /// </summary>
        public void AdvanceIdentity(int count) => _nextIdentity += count;

        public void AttachMethods(IReadOnlyDictionary<int, MethodInfo> methods) =>
            _methods = new WeakReference<IReadOnlyDictionary<int, MethodInfo>>(methods);

        // A generated method called from the runtime (a function value, a method a native calls: toString, equals,
        // hashCode): through a delegate compiled once, not MethodInfo.Invoke. Reflection wraps what the callee throws in
        // a TargetInvocationException at each level: a budget run out could then be caught by the script, an error lost
        // its code, and a recursion through function values threw a new wrapper from each frame of a stack nearly
        // spent, which overflowed it.
        private readonly Dictionary<int, Func<object?[], object?>> _invokers = [];

        // The module's map from IL offsets back to bytecode instructions, held weakly like the method table: the map
        // holds the generated type, and the registry is static, so a strong reference here kept every compiled module
        // alive for good. The lease and the compiled module hold it strongly.
        private WeakReference<IlSourceMap>? _sourceMap;

        /// <summary>The module's map from IL offsets back to bytecode instructions, once it is emitted and while it lives.</summary>
        public IlSourceMap? SourceMap => _sourceMap is { } reference && reference.TryGetTarget(out IlSourceMap? map) ? map : null;

        public void AttachSourceMap(IlSourceMap map) => _sourceMap = new WeakReference<IlSourceMap>(map);

        private Func<object?[], object?> InvokerFor(int functionId, MethodInfo method)
        {
            if (_invokers.TryGetValue(functionId, out Func<object?[], object?>? invoker))
                return invoker;
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Any(parameter => parameter.ParameterType.IsByRef))
            {
                // A reference parameter is written back into the array: by reflection, asked not to wrap.
                invoker = arguments => method.Invoke(null, BindingFlags.DoNotWrapExceptions, null, arguments, null);
            }
            else
            {
                var arguments = System.Linq.Expressions.Expression.Parameter(typeof(object?[]), "arguments");
                var call = System.Linq.Expressions.Expression.Call(method, parameters.Select((parameter, index) =>
                    (System.Linq.Expressions.Expression)System.Linq.Expressions.Expression.Convert(
                        System.Linq.Expressions.Expression.ArrayIndex(arguments, System.Linq.Expressions.Expression.Constant(index)),
                        parameter.ParameterType)));
                System.Linq.Expressions.Expression body = method.ReturnType == typeof(void)
                    ? System.Linq.Expressions.Expression.Block(call, System.Linq.Expressions.Expression.Constant(null, typeof(object)))
                    : System.Linq.Expressions.Expression.Convert(call, typeof(object));
                invoker = System.Linq.Expressions.Expression.Lambda<Func<object?[], object?>>(body, arguments).Compile();
            }
            _invokers[functionId] = invoker;
            return invoker;
        }

        /// <summary>Calls a generated function with Froglet arguments and its environment, and gives its result back.</summary>
        private delegate FletValue ValueInvoker(FletValue[] arguments, FletReferenceCell[] cells);

        // Per function id; null for a function the general path must call (a reference parameter).
        private readonly Dictionary<int, ValueInvoker?> _valueInvokers = [];

        /// <summary>
        /// The call of a function value, compiled once per function: each argument converted straight to its
        /// parameter's type and the result straight to a FletValue. The general path boxed every argument and the
        /// result, asked reflection for the parameters and searched the numeric types on every call — 544 bytes for a
        /// call of <c>fun(x: Int): Int</c>. The conversions are the ones <see cref="FletIlCompiledFunction.ConvertFletValue"/>
        /// and <see cref="IlNativeCallOperations.ToFletValue"/> make, failures included: <c>null</c> for a value type is
        /// a <see cref="NullReferenceException"/>, an Int out of a narrower parameter's range an <see cref="OverflowException"/>.
        /// </summary>
        private ValueInvoker? ValueInvokerFor(int functionId, MethodInfo method, int argumentCount)
        {
            if (_valueInvokers.TryGetValue(functionId, out ValueInvoker? cached))
                return cached;
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length != argumentCount && parameters.Length != argumentCount + 1)
            {
                throw new InvalidOperationException(
                    "FLET2028: The called function value does not match its compiled method.");
            }
            ValueInvoker? invoker = null;
            if (!parameters.Any(parameter => parameter.ParameterType.IsByRef))
            {
                var arguments = System.Linq.Expressions.Expression.Parameter(typeof(FletValue[]), "arguments");
                var cells = System.Linq.Expressions.Expression.Parameter(typeof(FletReferenceCell[]), "cells");
                var converted = new System.Linq.Expressions.Expression[parameters.Length];
                for (int index = 0; index < argumentCount; index++)
                {
                    converted[index] = IlValueConversions.Argument(
                        System.Linq.Expressions.Expression.ArrayIndex(arguments, System.Linq.Expressions.Expression.Constant(index)),
                        parameters[index].ParameterType);
                }
                // A generated function that captures takes its environment as a trailing argument.
                if (parameters.Length == argumentCount + 1)
                    converted[argumentCount] = System.Linq.Expressions.Expression.Convert(cells, parameters[argumentCount].ParameterType);
                var call = System.Linq.Expressions.Expression.Call(method, converted);
                invoker = System.Linq.Expressions.Expression.Lambda<ValueInvoker>(
                    IlValueConversions.Result(call), arguments, cells).Compile();
            }
            _valueInvokers[functionId] = invoker;
            return invoker;
        }

        private bool TryGetMethod(int functionId, [NotNullWhen(true)] out MethodInfo? method)
        {
            method = null;
            return _methods is not null &&
                _methods.TryGetTarget(out IReadOnlyDictionary<int, MethodInfo>? methods) &&
                methods.TryGetValue(functionId, out method);
        }

        /// <summary>
        /// The four record operations mirror the virtual machine's handlers field for field, including the
        /// assignability check and the struct copy, so a record built here is the record the VM would build.
        /// </summary>
        public FletValue MakeRecord(int recordId, FletValue[] fields)
        {
            FletRecordDefinition definition = RecordDefinition(recordId);
            if (fields.Length != definition.Fields.Count)
                throw new InvalidOperationException("FLET9016: Record bytecode contains an invalid field count.");

            for (int index = 0; index < fields.Length; index++)
                EnsureRecordFieldAssignable(definition, index, fields[index]);

            // The emitter allocates this array with `newarr` on every execution and drops it here, so the
            // record takes it instead of copying it.
            return FletValue.FromRecordOwning(definition, fields);
        }

        public FletValue CopyRecord(int recordId, FletValue receiver)
        {
            FletRecordDefinition definition = RecordDefinition(recordId);
            FletRecordValue record = ExpectRecord(definition, receiver);
            return FletValue.FromRecordValue(record.Duplicate());
        }

        public FletValue GetRecordField(int recordId, int fieldIndex, FletValue receiver)
        {
            FletRecordDefinition definition = RecordDefinition(recordId);
            EnsureFieldIndex(definition, fieldIndex);
            return CopyValue(ExpectRecord(definition, receiver).GetField(fieldIndex));
        }

        public FletValue UpdateRecordField(int recordId, int fieldIndex, FletValue receiver, FletValue value)
        {
            FletRecordDefinition definition = RecordDefinition(recordId);
            EnsureFieldIndex(definition, fieldIndex);
            FletRecordValue record = ExpectRecord(definition, receiver);
            EnsureRecordFieldAssignable(definition, fieldIndex, value);
            return FletValue.FromRecordValue(record.WithField(fieldIndex, value));
        }

        private FletRecordDefinition RecordDefinition(int recordId)
        {
            if ((uint)recordId >= (uint)module.Records.Count)
                throw new InvalidOperationException("FLET9016: Record bytecode contains an invalid record id.");
            return module.Records[recordId];
        }

        private static void EnsureFieldIndex(FletRecordDefinition definition, int fieldIndex)
        {
            if ((uint)fieldIndex >= (uint)definition.Fields.Count)
                throw new InvalidOperationException("FLET9016: Record field bytecode contains invalid metadata.");
        }

        private static FletRecordValue ExpectRecord(FletRecordDefinition definition, FletValue receiver)
        {
            if (receiver.Kind != FletValueKind.Record ||
                !ReferenceEquals(receiver.AsRecord().Definition, definition))
            {
                throw new InvalidOperationException($"FLET2005: Expected record '{definition.Name}'.");
            }
            return receiver.AsRecord();
        }

        private void EnsureRecordFieldAssignable(FletRecordDefinition definition, int fieldIndex, FletValue value)
        {
            FletRecordFieldDefinition field = definition.Fields[fieldIndex];
            if (FletVirtualMachine.IsRuntimeValueAssignableTo(
                    module, value, field.RuntimeTypeName ?? field.TypeName))
            {
                return;
            }

            throw new InvalidOperationException(
                $"FLET2005: Record field '{definition.Name}.{field.Name}' expects '{field.TypeName}', " +
                $"but found '{FletTypeFacts.GetTypeName(value)}'.");
        }

        /// <summary>
        /// Builds a function value owned by this typed IL module, carrying the cells the generated code
        /// gathered by reference. The cells are the storage of the captured globals and locals themselves,
        /// so the closure and the code that built it see one value, as they do on the virtual machine.
        /// </summary>
        public FletValue MakeFunctionValue(int functionId, FletReferenceCell[] cells)
        {
            if ((uint)functionId >= (uint)module.Functions.Count)
                throw new InvalidOperationException("FLET9008: Closure references an unknown function.");

            FletFunction target = module.Functions[functionId];
            if (target.Captures.Count != cells.Length || cells.Any(cell => cell is null))
                throw new InvalidOperationException("FLET9012: A closure requires its captured environment.");

            return FletValue.FromClosure(new FletClosure(null, functionId, target, cells));
        }

        /// <summary>
        /// Calls a function value built by this module. A value owned by a virtual machine, or by another
        /// module, is refused with the same code the VM uses for the mirror case.
        /// </summary>
        public FletValue CallFunctionValue(FletValue target, FletValue[] arguments)
        {
            if (target.Kind != FletValueKind.Function)
            {
                throw new InvalidOperationException(
                    "FLET2028: The called value is not a function belonging to this runtime.");
            }

            FletClosure closure = target.AsClosure();
            if (closure.Owner is not null ||
                (uint)closure.FunctionId >= (uint)module.Functions.Count ||
                !ReferenceEquals(module.Functions[closure.FunctionId], closure.Function))
            {
                throw new InvalidOperationException(
                    "FLET2028: The called value is not a function belonging to this runtime.");
            }

            if (arguments.Length != closure.Function.ParameterCount)
            {
                throw new InvalidOperationException(
                    $"FLET2029: Function expects {closure.Function.ParameterCount} argument(s), " +
                    $"but received {arguments.Length}.");
            }

            if (!TryGetMethod(closure.FunctionId, out MethodInfo? method))
            {
                throw new InvalidOperationException(
                    "FLET2028: The called function value has no compiled method in this module.");
            }

            if (ValueInvokerFor(closure.FunctionId, method, arguments.Length) is { } direct)
                return direct(arguments, closure.Cells);

            ParameterInfo[] parameters = method.GetParameters();
            object?[] converted = new object?[parameters.Length];
            for (int index = 0; index < arguments.Length; index++)
            {
                converted[index] = FletIlCompiledFunction.ConvertFletValue(
                    arguments[index], parameters[index].ParameterType);
            }
            // A generated function that captures takes its environment as a trailing argument, so the
            // cells the value carries become the frame's upvalues, as they do in the VM's call frame.
            if (converted.Length == arguments.Length + 1)
                converted[arguments.Length] = closure.Cells;
            else if (converted.Length != arguments.Length)
                throw new InvalidOperationException(
                    "FLET2028: The called function value does not match its compiled method.");

            object? result = InvokerFor(closure.FunctionId, method)(converted);
            return result is null ? FletValue.Null : IlNativeCallOperations.ToFletValue(result);
        }

        public FletValue CreateObject(int classId)
        {
            if ((uint)classId >= (uint)module.Classes.Count)
                throw new InvalidOperationException($"FLET2401: Unknown class id '{classId}'.");
            FletClass classDefinition = module.Classes[classId];
            if (classDefinition.IsInterface)
                throw new InvalidOperationException($"FLET2401: Interface '{classDefinition.Name}' cannot be instantiated.");
            if (classDefinition.IsAbstract)
                throw new InvalidOperationException($"FLET2401: Abstract class '{classDefinition.Name}' cannot be instantiated.");
            return FletValue.FromObject(FletObject.Create(this, classDefinition, _nextIdentity++));
        }

        /// <summary>
        /// Builds an enum value, with or without a payload. The payload types are checked with the same rule
        /// the virtual machine applies in its own handler, so both backends refuse the same program.
        /// </summary>
        public FletValue MakeEnum(int enumId, int variantIndex, FletValue[] payload)
        {
            if ((uint)enumId >= (uint)module.Enums.Count ||
                (uint)variantIndex >= (uint)module.Enums[enumId].Variants.Count)
            {
                throw new InvalidOperationException("Invalid enum metadata in dynamic IL.");
            }
            FletEnumDefinition definition = module.Enums[enumId];
            FletEnumVariantDefinition variant = definition.Variants[variantIndex];
            if (payload.Length != variant.PayloadTypes.Count)
            {
                throw new InvalidOperationException(
                    "FLET9016: Enum construction bytecode has an invalid stack shape.");
            }

            for (int index = 0; index < payload.Length; index++)
            {
                string expectedType = variant.RuntimePayloadTypes?[index] ?? variant.PayloadTypes[index];
                if (FletVirtualMachine.IsRuntimeValueAssignableTo(module, payload[index], expectedType))
                    continue;

                throw new InvalidOperationException(
                    $"FLET2005: Enum variant '{definition.Name}.{variant.Name}' expects " +
                    $"'{variant.PayloadTypes[index]}', found '{FletTypeFacts.GetTypeName(payload[index])}'.");
            }

            // The emitter builds this payload with a `newarr` it drops here, so the enum value takes it.
            return FletValue.FromEnumOwning(definition.Name, variant.Name, payload);
        }

        public bool IsEnumVariant(FletValue value, int enumId, int variantIndex)
        {
            if ((uint)enumId >= (uint)module.Enums.Count ||
                (uint)variantIndex >= (uint)module.Enums[enumId].Variants.Count)
            {
                throw new InvalidOperationException("Invalid enum metadata in dynamic IL.");
            }
            FletEnumDefinition definition = module.Enums[enumId];
            return value.Kind == FletValueKind.Enum &&
                string.Equals(value.AsEnum().EnumName, definition.Name, StringComparison.Ordinal) &&
                string.Equals(value.AsEnum().VariantName, definition.Variants[variantIndex].Name,
                    StringComparison.Ordinal);
        }

        public FletValue CreateList(IEnumerable<FletValue> values) =>
            FletValue.FromList(new FletList(_nextIdentity++, values));

        /// <summary>
        /// Builds a list over an array the caller gives up, saving the copy. The array must be freshly
        /// allocated and reachable from nowhere else.
        /// </summary>
        public FletValue CreateListOwning(FletValue[] ownedValues) =>
            FletValue.FromList(FletList.Adopt(_nextIdentity++, ownedValues));

        /// <summary>A list in the form its static type asks for, drawing its identity as any list does.</summary>
        public FletValue CreateListOfForm(ReadOnlySpan<FletValue> values, FletListForm form) =>
            FletValue.FromList(FletList.Create(_nextIdentity++, values, form));

        /// <summary>A list of Ints over an array the caller gives up, drawing its identity as any list does.</summary>
        public FletValue CreateIntegerList(long[] ownedValues) =>
            FletValue.FromList(FletList.AdoptIntegers(_nextIdentity++, ownedValues));

        /// <summary>A slice of <paramref name="source"/>, bounds normalized, drawing its identity as any list does.</summary>
        internal FletValue CreateSlice(FletList source, long start, long end, long step) =>
            FletValue.FromList(source.Slice(_nextIdentity++, start, end, step));

        public FletValue CreateMap(IReadOnlyList<FletValue> values)
        {
            List<KeyValuePair<FletValue, FletValue>> entries = new(values.Count / 2);
            for (int index = 0; index < values.Count; index += 2)
                entries.Add(new KeyValuePair<FletValue, FletValue>(values[index], values[index + 1]));
            return FletValue.FromMap(new FletMap(_nextIdentity++, entries));
        }

        public FletValue CreateDefaultList(FletListForm form) =>
            FletValue.FromList(FletList.CreateEmpty(_nextIdentity++, form));

        public FletValue AdoptList(FletValue[] ownedItems) => CreateListOwning(ownedItems);

        public FletValue AdoptIntegerList(long[] ownedItems) => CreateIntegerList(ownedItems);

        public FletValue AdoptByteList(byte[] ownedBytes) =>
            FletValue.FromList(FletList.AdoptBytes(_nextIdentity++, ownedBytes));

        public BytecodeModule Module => module;

        public FletValue CreateDefaultMap() => FletValue.FromMap(new FletMap(_nextIdentity++, []));

        public FletValue CreateEmptyCollection(FletValueKind kind) =>
            FletCollectionFactory.TryCreateEmpty(kind, _nextIdentity++, out FletValue created)
                ? created
                : throw new InvalidOperationException(
                    "FLET9032: Collection bytecode names a kind or a source count that no collection accepts.");

        public FletValue CopyValue(FletValue value) =>
            value.Kind == FletValueKind.Object && value.AsObject().ClassDefinition.IsStruct
                ? FletValue.FromObject(value.AsObject().Copy(_nextIdentity++))
                : value;

        /// <summary>
        /// A function value called from inside a native member (List.sort's comparator). A failure of the function
        /// travels wrapped through the native, which lets it pass, and InvokeNative throws it again unwrapped, so the
        /// generated code around the native's call catches what the function threw. A limit reached (a budget, the
        /// call depth) is not wrapped: it ends the run as it would anywhere.
        /// </summary>
        FletValue IFletObjectRuntime.CallFunction(FletValue function, ReadOnlySpan<FletValue> arguments)
        {
            try
            {
                return CallFunctionValue(function, arguments.ToArray());
            }
            catch (Exception exception) when (IsCatchableByScript(exception))
            {
                throw new IlCallbackException(
                    exception is TargetInvocationException { InnerException: { } inner } ? inner : exception);
            }
        }

        public NativeMemberDescriptor ResolveNativeMember(
            FletValue receiver,
            string memberName,
            NativeMemberKind kind)
        {
            if (host is null)
                throw new InvalidOperationException("FLET3004: Native member access requires a host.");
            string typeName = FletTypeFacts.GetTypeName(receiver);
            if (!host.TryResolveMember(typeName, memberName, out NativeMemberDescriptor? member) ||
                member!.Kind != kind)
            {
                throw new InvalidOperationException(
                    $"FLET3004: Type '{typeName}' has no {kind.ToString().ToLowerInvariant()} '{memberName}'.");
            }
            return member;
        }

        public FletValue InvokeNativeMember(
            FletValue receiver,
            string memberName,
            NativeMemberKind kind,
            IReadOnlyList<FletValue> arguments,
            string filePath,
            int spanStart,
            int spanLength)
        {
            NativeMemberDescriptor member = ResolveNativeMember(receiver, memberName, kind);
            if (arguments.Count < member.MinimumArguments || arguments.Count > member.MaximumArguments)
                throw new InvalidOperationException($"FLET9015: '{member.QualifiedName}' received invalid arguments.");
            FletValue[] values = new FletValue[arguments.Count + 1];
            values[0] = receiver;
            for (int index = 0; index < arguments.Count; index++)
                values[index + 1] = arguments[index];
            List<(FletValue Reference, FletReferenceCell Cell)>? writeBacks =
                PrepareNativeReferenceArguments(member.Parameters, values, hiddenArguments: 1);
            FletValue result = InvokeNative(
                member.Implementation,
                member.QualifiedName,
                values,
                filePath,
                spanStart,
                spanLength);
            if (writeBacks is not null)
            {
                foreach ((FletValue reference, FletReferenceCell cell) in writeBacks)
                    StoreReference(reference, cell.Value);
            }
            return result;
        }

        // One buffer of four values (the receiver and up to three arguments) for each depth of native calls in
        // progress: a native that calls back into the script, which calls a native, takes the next one.
        private FletValue[][] _directArguments = new FletValue[4][];
        private int _directDepth;

        public FletValue InvokeNativeMethodDirect(
            FletValue receiver,
            string memberName,
            int count,
            FletValue first,
            FletValue second,
            FletValue third,
            string filePath,
            int spanStart,
            int spanLength)
        {
            NativeMemberDescriptor member = ResolveNativeMember(receiver, memberName, NativeMemberKind.Method);
            if (HasReferenceParameter(member.Parameters))
            {
                // References are written back: the general way (the emitter sends none here; a member of the same name
                // registered since could).
                FletValue[] arguments = count switch { 0 => [], 1 => [first], 2 => [first, second], _ => [first, second, third] };
                return InvokeNativeMember(receiver, memberName, NativeMemberKind.Method, arguments, filePath, spanStart, spanLength);
            }
            if (count < member.MinimumArguments || count > member.MaximumArguments)
                throw new InvalidOperationException($"FLET9015: '{member.QualifiedName}' received invalid arguments.");
            return InvokeDirect(member.Implementation, member.QualifiedName, count, receiver, first, second, third,
                filePath, spanStart, spanLength);
        }

        /// <summary>A native property read (sprite.x): its receiver in the kept buffer, not in an array of its own.</summary>
        public FletValue InvokeNativePropertyDirect(FletValue receiver, string memberName, string filePath, int spanStart, int spanLength)
        {
            NativeMemberDescriptor member = ResolveNativeMember(receiver, memberName, NativeMemberKind.Property);
            // A property takes no argument; one registered as taking some is refused as InvokeNativeMember refuses it.
            if (member.MinimumArguments > 0)
                throw new InvalidOperationException($"FLET9015: '{member.QualifiedName}' received invalid arguments.");
            return InvokeDirect(member.Implementation, member.QualifiedName, 0, receiver, default, default, default,
                filePath, spanStart, spanLength);
        }

        // The receiver and up to three arguments laid out in this depth's buffer, the native called on that span.
        private FletValue InvokeDirect(
            FletNativeFunction implementation,
            string qualifiedName,
            int count,
            FletValue receiver,
            FletValue first,
            FletValue second,
            FletValue third,
            string filePath,
            int spanStart,
            int spanLength)
        {
            if (_directDepth == _directArguments.Length)
                Array.Resize(ref _directArguments, _directDepth * 2);
            FletValue[] values = _directArguments[_directDepth] ??= new FletValue[4];
            _directDepth++;
            try
            {
                (values[0], values[1], values[2], values[3]) = (receiver, first, second, third);
                return InvokeNative(implementation, qualifiedName, values.AsSpan(0, count + 1), filePath, spanStart, spanLength);
            }
            finally
            {
                // Nothing kept alive by the buffer once the call is over.
                Array.Clear(values);
                _directDepth--;
            }
        }

        private static bool HasReferenceParameter(IReadOnlyList<FletNativeParameterInfo> parameters)
        {
            for (int index = 0; index < parameters.Count; index++)
            {
                if (parameters[index].IsReference)
                    return true;
            }
            return false;
        }

        private List<(FletValue Reference, FletReferenceCell Cell)>? PrepareNativeReferenceArguments(
            IReadOnlyList<FletNativeParameterInfo> parameters,
            FletValue[] arguments,
            int hiddenArguments)
        {
            if (!HasReferenceParameter(parameters))
                return null;

            List<(FletValue Reference, FletReferenceCell Cell)> writeBacks = [];
            List<(FletValue Reference, FletReferenceCell Cell)> cells = [];
            for (int index = 0; index < parameters.Count; index++)
            {
                if (!parameters[index].IsReference)
                    continue;
                int argumentIndex = index + hiddenArguments;
                if ((uint)argumentIndex >= (uint)arguments.Length)
                    break;

                FletValue reference = arguments[argumentIndex];
                EnsureReference(reference);
                if (reference.ReferenceKind == FletReferenceKind.External)
                    continue;
                FletReferenceCell? cell = cells
                    .FirstOrDefault(candidate => reference.HasSameReferenceTarget(candidate.Reference))
                    .Cell;
                if (cell is null)
                {
                    cell = new FletReferenceCell(LoadReference(reference));
                    cells.Add((reference, cell));
                    writeBacks.Add((reference, cell));
                }
                arguments[argumentIndex] = FletValue.FromReferenceCell(cell);
            }
            return writeBacks;
        }

        public FletValue LoadReference(FletValue reference)
        {
            EnsureReference(reference);
            return reference.ReferenceKind switch
            {
                FletReferenceKind.ObjectField => reference.ReferenceObject.GetField(reference.ReferenceSlot),
                FletReferenceKind.Index => GetIndex(reference.ReferenceIndex.Receiver, reference.ReferenceIndex.Index),
                FletReferenceKind.External => reference.ReferenceCell.Value,
                FletReferenceKind.NativeProperty => InvokeNativeReference(reference, null),
                _ => throw new InvalidOperationException("FLET2008: This ref target is not valid in generated IL.")
            };
        }

        public void StoreReference(FletValue reference, FletValue value)
        {
            EnsureReference(reference);
            switch (reference.ReferenceKind)
            {
                case FletReferenceKind.ObjectField:
                    FletObject target = reference.ReferenceObject;
                    FletField field = target.ClassDefinition.Fields[reference.ReferenceSlot];
                    EnsureFieldAssignable(value, field);
                    target.SetField(reference.ReferenceSlot, value);
                    return;
                case FletReferenceKind.Index:
                    SetIndex(reference.ReferenceIndex.Receiver, reference.ReferenceIndex.Index, value);
                    return;
                case FletReferenceKind.External:
                    reference.ReferenceCell.Value = value;
                    return;
                case FletReferenceKind.NativeProperty:
                    InvokeNativeReference(reference, value);
                    return;
                default:
                    throw new InvalidOperationException("FLET2008: This ref target is not valid in generated IL.");
            }
        }

        public bool AreObjectsEqual(FletObject left, FletObject right)
        {
            if (ReferenceEquals(left, right))
                return true;
            if (!ReferenceEquals(left.Owner, right.Owner) || left.ClassDefinition.Id != right.ClassDefinition.Id)
                return false;
            FletMethod? method = left.ClassDefinition.FindMethod("equals");
            return method is not null
                ? InvokeMethod(left, method, [FletValue.FromObject(right)]).AsBoolean()
                : left.ClassDefinition.IsStruct && left.FieldValues.SequenceEqual(right.FieldValues);
        }

        public int GetObjectHashCode(FletObject value)
        {
            FletMethod? method = value.ClassDefinition.FindMethod("hashCode");
            if (method is not null)
            {
                long hash = InvokeMethod(value, method, []).AsInteger();
                return unchecked((int)(hash ^ (hash >> 32)));
            }
            if (!value.ClassDefinition.IsStruct)
                return unchecked((int)(value.Identity ^ (value.Identity >> 32)));
            // Deterministic, like every Froglet value hash (FletHashing), so a struct key orders a PersistentMap alike
            // in every run.
            int structuralHash = FletHashing.Seed(FletValueKind.Object);
            foreach (FletValue field in value.FieldValues)
                structuralHash = FletHashing.Combine(structuralHash, field.GetHashCode());
            return structuralHash;
        }

        public string GetObjectDisplayString(FletObject value, FletValueDisplayContext display, int depth)
        {
            FletMethod? method = value.ClassDefinition.FindMethod("toString");
            if (method is null)
            {
                if (value.ClassDefinition.IsStruct)
                    return FletValue.FormatObjectFields(value.ClassDefinition.Name, value.FieldValues, display, depth);
                return display.Append($"<{value.ClassDefinition.Name} #{value.Identity}>");
            }
            return InvokeMethod(value, method, []).ToDisplayString(display, depth);
        }

        public FletValue InvokeMethod(FletObject receiver, FletMethod method, IReadOnlyList<FletValue> arguments)
        {
            if (!TryGetMethod(method.FunctionId, out MethodInfo? target))
                throw new InvalidOperationException($"FLET2404: Method '{method.Name}' was not generated.");
            return MethodInvokerFor(method.FunctionId, target)(FletValue.FromObject(receiver), arguments);
        }

        // A method called by name (CallObjectMethod: a receiver the emitter could not type, a captured local): through
        // a delegate compiled once per method that converts each argument to its parameter's type, where each call
        // used to read the parameters by reflection (an array copied per argument) and box every argument.
        private readonly Dictionary<int, Func<FletValue, IReadOnlyList<FletValue>, FletValue>> _methodInvokers = [];

        private static readonly MethodInfo ConvertNamedArgumentMethod =
            typeof(IlExecutionContext).GetMethod(nameof(ConvertNamedArgument), BindingFlags.NonPublic | BindingFlags.Static)!;

        private static readonly MethodInfo ArgumentAtMethod =
            typeof(IReadOnlyList<FletValue>).GetProperty("Item")!.GetMethod!;

        private static readonly MethodInfo ToFletValueMethod =
            typeof(IlNativeCallOperations).GetMethod(nameof(IlNativeCallOperations.ToFletValue))!;

        private Func<FletValue, IReadOnlyList<FletValue>, FletValue> MethodInvokerFor(int functionId, MethodInfo method)
        {
            if (_methodInvokers.TryGetValue(functionId, out Func<FletValue, IReadOnlyList<FletValue>, FletValue>? invoker))
                return invoker;
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Any(parameter => parameter.ParameterType.IsByRef))
            {
                // A reference parameter is written back into an array: the general invoker, as before.
                Func<object?[], object?> general = InvokerFor(functionId, method);
                invoker = (receiver, arguments) =>
                {
                    object?[] values = new object?[arguments.Count + 1];
                    values[0] = ConvertArgument(receiver, parameters[0].ParameterType);
                    for (int index = 0; index < arguments.Count; index++)
                        values[index + 1] = ConvertArgument(arguments[index], parameters[index + 1].ParameterType);
                    object? result = general(values);
                    return result is null ? FletValue.Null : IlNativeCallOperations.ToFletValue(result);
                };
            }
            else
            {
                var receiver = System.Linq.Expressions.Expression.Parameter(typeof(FletValue), "receiver");
                var arguments = System.Linq.Expressions.Expression.Parameter(typeof(IReadOnlyList<FletValue>), "arguments");
                System.Linq.Expressions.Expression Argument(int index, Type type)
                {
                    System.Linq.Expressions.Expression value = index == 0
                        ? receiver
                        : System.Linq.Expressions.Expression.Call(arguments, ArgumentAtMethod,
                            System.Linq.Expressions.Expression.Constant(index - 1));
                    if (type == typeof(FletValue))
                        return value;
                    return System.Linq.Expressions.Expression.Convert(
                        System.Linq.Expressions.Expression.Call(ConvertNamedArgumentMethod, value,
                            System.Linq.Expressions.Expression.Constant(ArgumentTypeName(type))),
                        type);
                }
                var call = System.Linq.Expressions.Expression.Call(method,
                    parameters.Select((parameter, index) => Argument(index, parameter.ParameterType)));
                System.Linq.Expressions.Expression body = method.ReturnType == typeof(FletValue)
                    ? call
                    : method.ReturnType == typeof(void)
                        ? System.Linq.Expressions.Expression.Block(call,
                            System.Linq.Expressions.Expression.Constant(FletValue.Null))
                        : System.Linq.Expressions.Expression.Call(ToFletValueMethod,
                            System.Linq.Expressions.Expression.Convert(call, typeof(object)));
                invoker = System.Linq.Expressions.Expression
                    .Lambda<Func<FletValue, IReadOnlyList<FletValue>, FletValue>>(body, receiver, arguments)
                    .Compile();
            }
            _methodInvokers[functionId] = invoker;
            return invoker;
        }

        private FletValue InvokeNativeReference(FletValue reference, FletValue? assignedValue)
        {
            NativeMemberDescriptor member = reference.ReferenceMember;
            FletNativeFunction? implementation = assignedValue.HasValue ? member.Setter : member.Implementation;
            if (implementation is null)
                throw new InvalidOperationException(
                    $"FLET3004: Native property '{member.QualifiedName}' is not writable.");
            // A read or a write through a native property's reference (sprite.x += 1): in the kept buffer too.
            return InvokeDirect(implementation, member.QualifiedName, assignedValue.HasValue ? 1 : 0,
                reference.ReferenceNativeReceiver, assignedValue ?? default, default, default, string.Empty, 0, 0);
        }

        private FletValue InvokeNative(
            FletNativeFunction implementation,
            string qualifiedName,
            ReadOnlySpan<FletValue> values,
            string filePath,
            int spanStart,
            int spanLength)
        {
            // The context is the object runtime, as on the VM: a native method can return a new list or map.
            FletCallContext callContext = new(host!, filePath, new TextSpan(spanStart, spanLength), this);
            FletCallResult result;
            try
            {
                result = implementation(ref callContext, values);
            }
            // A function the native called failed (List.sort's comparator): its own failure goes on from here.
            catch (IlCallbackException callback)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(callback.InnerException!);
                throw;
            }
            // Not what a script must not catch (a budget run out in a toString the native called, the host out of
            // memory): that goes on as it is.
            catch (Exception exception) when (IsCatchableByScript(exception))
            {
                throw new InvalidOperationException(
                    $"FLET3001: Native member '{qualifiedName}' failed: {exception.Message}", exception);
            }
            if (!result.IsSuccess)
                throw new InvalidOperationException($"{result.Error!.Code}: {result.Error.Message}");
            return result.Value;
        }

        private static object? ConvertArgument(FletValue value, Type type)
        {
            if (type == typeof(FletValue))
                return value;
            return ConvertNamedArgument(value, ArgumentTypeName(type));
        }

        /// <summary>The Froglet type a parameter of this .NET type receives, as ConvertArgument converts it.</summary>
        private static string ArgumentTypeName(Type type) =>
            FletTypeFacts.NumericTypes.FirstOrDefault(item => item.ClrType == type)?.CanonicalName ??
            (type == typeof(bool) ? FletTypeFacts.Bool : FletTypeFacts.String);

        private static object? ConvertNamedArgument(FletValue value, string typeName)
        {
            return IlNativeCallOperations.ToClrValue(value, typeName);
        }

        private static void EnsureReference(FletValue reference)
        {
            if (reference.Kind != FletValueKind.Reference)
                throw new InvalidOperationException("FLET2007: Expected a ref value.");
        }
    }

    public sealed class IlContextLease : IDisposable
    {
        private int _isDisposed;

        internal IlContextLease(int contextId)
        {
            ContextId = contextId;
        }

        internal int ContextId { get; }

        /// <summary>
        /// The methods generated for this context, held strongly. The generated type keeps the lease in a static
        /// field, so this table lives exactly as long as the code that calls into it.
        /// </summary>
        internal IReadOnlyDictionary<int, MethodInfo>? Methods { get; set; }

        /// <summary>The module's source map, held strongly for the same reason as <see cref="Methods"/>.</summary>
        internal IlSourceMap? SourceMap { get; set; }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
                return;

            Contexts.TryRemove(ContextId, out _);
            GC.SuppressFinalize(this);
        }

        ~IlContextLease()
        {
            Dispose();
        }
    }
}
