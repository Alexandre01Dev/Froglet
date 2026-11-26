using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;

namespace Froglet.Compilation.Il;

/// <summary>
/// The IL generator of one generated function, which hands the temporaries of one bytecode instruction on to the next.
/// </summary>
/// <remarks>
/// The emitter declares a local wherever it needs to set a value aside (a call's arguments, a receiver), and never
/// declared the same one twice: a function's frame grew with its length, 70 bytes or so a local. A recursive function
/// with a thousand calls in its body had a frame larger than the margin the depth guard keeps
/// (<see cref="FletIlInstructionBudget.EnsureCallDepth"/>, checked once the frame is already taken) and overflowed
/// the stack, which ends the process (security audit of 2026-11-25, F3). A temporary lives for the instruction that
/// declared it: its value is on the evaluation stack or in one of the function's own locals before the next begins. So
/// what an instruction declared is given to the instructions after it, set back to its default first (a new local
/// starts at its default, and code may count on it).
/// <para>
/// That a temporary is not used past its instruction is checked, not assumed: loading or storing one outside the
/// instruction that holds it throws <see cref="IlEmissionUnsupportedException"/>, and the module stays on the
/// virtual machine.
/// </para>
/// </remarks>
internal sealed class PooledIlGenerator(ILGenerator inner) : ILGenerator
{
    private readonly Dictionary<Type, Stack<LocalBuilder>> _free = [];
    private readonly Dictionary<LocalBuilder, int> _holder = [];
    private readonly List<LocalBuilder> _held = [];
    private int _instruction = -1;

    /// <summary>How many locals the function declared in all.</summary>
    public int LocalCount { get; private set; }

    /// <summary>
    /// What the function's locals take on the stack, at most: 8 bytes for a reference or a scalar, a Froglet value's
    /// size, and for a generated value struct the most its fields may take (IlStructAnalysis.MaximumValueStructFields
    /// Froglet values).
    /// </summary>
    public long LocalBytes { get; private set; }

    private static readonly int FletValueBytes = System.Runtime.CompilerServices.Unsafe.SizeOf<Runtime.FletValue>();

    private LocalBuilder Declare(Type localType, bool pinned)
    {
        LocalCount++;
        LocalBytes += !localType.IsValueType || localType.IsPrimitive || localType.IsEnum ? 8
            : localType == typeof(Runtime.FletValue) ? FletValueBytes
            : (long)IlStructAnalysis.MaximumValueStructFields * FletValueBytes;
        return inner.DeclareLocal(localType, pinned);
    }

    /// <summary>The code of bytecode instruction <paramref name="index"/> starts: the temporaries before it are free.</summary>
    public void BeginInstruction(int index)
    {
        foreach (LocalBuilder local in _held)
        {
            if (!_free.TryGetValue(local.LocalType, out Stack<LocalBuilder>? free))
                _free[local.LocalType] = free = new Stack<LocalBuilder>();
            free.Push(local);
            _holder[local] = int.MinValue;
        }
        _held.Clear();
        _instruction = index;
    }

    /// <summary>No instruction is being emitted (the function's epilogue): locals declared now are its own.</summary>
    public void EndInstructions() => BeginInstruction(-1);

    public override LocalBuilder DeclareLocal(Type localType, bool pinned)
    {
        // The function's own locals (declared before its first instruction), and pinned ones: never shared.
        if (_instruction < 0 || pinned)
            return Declare(localType, pinned);
        if (_free.TryGetValue(localType, out Stack<LocalBuilder>? free) && free.Count > 0)
        {
            LocalBuilder reused = free.Pop();
            // As a new local would be: at its default.
            if (localType.IsValueType)
            {
                inner.Emit(OpCodes.Ldloca, reused);
                inner.Emit(OpCodes.Initobj, localType);
            }
            else
            {
                inner.Emit(OpCodes.Ldnull);
                inner.Emit(OpCodes.Stloc, reused);
            }
            _holder[reused] = _instruction;
            _held.Add(reused);
            return reused;
        }
        LocalBuilder local = Declare(localType, pinned);
        _holder[local] = _instruction;
        _held.Add(local);
        return local;
    }

    public override void Emit(OpCode opcode, LocalBuilder local)
    {
        if (_holder.TryGetValue(local, out int holder) && holder != _instruction)
        {
            throw new IlEmissionUnsupportedException(
                $"A temporary declared for bytecode instruction {holder} is used by instruction {_instruction}.");
        }
        inner.Emit(opcode, local);
    }

    public override int ILOffset => inner.ILOffset;
    public override void BeginCatchBlock(Type? exceptionType) => inner.BeginCatchBlock(exceptionType);
    public override void BeginExceptFilterBlock() => inner.BeginExceptFilterBlock();
    public override Label BeginExceptionBlock() => inner.BeginExceptionBlock();
    public override void BeginFaultBlock() => inner.BeginFaultBlock();
    public override void BeginFinallyBlock() => inner.BeginFinallyBlock();
    public override void BeginScope() => inner.BeginScope();
    public override Label DefineLabel() => inner.DefineLabel();
    public override void Emit(OpCode opcode) => inner.Emit(opcode);
    public override void Emit(OpCode opcode, byte arg) => inner.Emit(opcode, arg);
    public override void Emit(OpCode opcode, double arg) => inner.Emit(opcode, arg);
    public override void Emit(OpCode opcode, short arg) => inner.Emit(opcode, arg);
    public override void Emit(OpCode opcode, int arg) => inner.Emit(opcode, arg);
    public override void Emit(OpCode opcode, long arg) => inner.Emit(opcode, arg);
    public override void Emit(OpCode opcode, ConstructorInfo con) => inner.Emit(opcode, con);
    public override void Emit(OpCode opcode, Label label) => inner.Emit(opcode, label);
    public override void Emit(OpCode opcode, Label[] labels) => inner.Emit(opcode, labels);
    public override void Emit(OpCode opcode, SignatureHelper signature) => inner.Emit(opcode, signature);
    public override void Emit(OpCode opcode, FieldInfo field) => inner.Emit(opcode, field);
    public override void Emit(OpCode opcode, MethodInfo meth) => inner.Emit(opcode, meth);
    public override void Emit(OpCode opcode, float arg) => inner.Emit(opcode, arg);
    public override void Emit(OpCode opcode, string str) => inner.Emit(opcode, str);
    public override void Emit(OpCode opcode, Type cls) => inner.Emit(opcode, cls);
    public override void EmitCall(OpCode opcode, MethodInfo methodInfo, Type[]? optionalParameterTypes) =>
        inner.EmitCall(opcode, methodInfo, optionalParameterTypes);
    public override void EmitCalli(OpCode opcode, CallingConventions callingConvention, Type? returnType, Type[]? parameterTypes,
        Type[]? optionalParameterTypes) =>
        inner.EmitCalli(opcode, callingConvention, returnType, parameterTypes, optionalParameterTypes);
    public override void EmitCalli(OpCode opcode, CallingConvention unmanagedCallConv, Type? returnType, Type[]? parameterTypes) =>
        inner.EmitCalli(opcode, unmanagedCallConv, returnType, parameterTypes);
    public override void EndExceptionBlock() => inner.EndExceptionBlock();
    public override void EndScope() => inner.EndScope();
    public override void MarkLabel(Label loc) => inner.MarkLabel(loc);
    public override void UsingNamespace(string usingNamespace) => inner.UsingNamespace(usingNamespace);
}

/// <summary>
/// The emitter met something it will not turn into IL (a function too large for a frame the depth guard can vouch for,
/// a temporary used past its instruction): the module is compiled by no one and stays on the virtual machine.
/// </summary>
internal sealed class IlEmissionUnsupportedException(string message) : Exception(message);
