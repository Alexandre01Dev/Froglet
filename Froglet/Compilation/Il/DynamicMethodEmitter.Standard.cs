using System.Reflection;
using System.Reflection.Emit;
using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

namespace Froglet.Compilation.Il;

/// <summary>
/// The standard-library globals (FROGLET_SPEC.md §13) emitted as direct calls. The generic native path boxes
/// every argument into an <c>object[]</c> and copies it into a <c>FletValue[]</c>; these calls take their
/// arguments as they lie on the stack, so <c>Int(x)</c> on a Float or <c>min(a, b)</c> on two Ints allocates
/// nothing.
/// </summary>
internal sealed partial class DynamicMethodEmitter
{
    private bool TryEmitStandardCall(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        FieldBuilder contextField,
        NativeFunctionDescriptor descriptor)
    {
        if (!IlStandardCalls.TryClassify(descriptor, state.Stack, instruction.Operand2, out IlStandardCall call))
            return false;

        EmitStandardArguments(il, state, call);
        switch (call.Form)
        {
            case IlStandardCallForm.IntFromInteger:
            case IlStandardCallForm.FloatFromNumber:
                // The widening conversion of the argument is the whole conversion.
                break;
            case IlStandardCallForm.IntFromUInt64:
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.UInt64ToInt)));
                break;
            case IlStandardCallForm.IntFromFloat:
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.FloatToInt)));
                break;
            case IlStandardCallForm.TypedExtreme:
                Type operand = call.Operand.ClrType;
                il.Emit(OpCodes.Call, typeof(Math).GetMethod(
                    call.Function == FletStandardFunction.Max ? nameof(Math.Max) : nameof(Math.Min),
                    [operand, operand])!);
                break;
            case IlStandardCallForm.TypedClamp:
                il.Emit(OpCodes.Call, StandardOperation(TypedClampName(call.Operand.ClrType)));
                break;
            case IlStandardCallForm.StringLength:
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.StringLength)));
                break;
            default:
                EmitDynamicStandardCall(il, call, contextField);
                break;
        }
        return true;
    }

    /// <summary>
    /// Leaves every argument converted to the call's operand type, in order. A single argument converts where
    /// it lies; several are spilled first, because a conversion only applies to the top of the stack.
    /// </summary>
    private static void EmitStandardArguments(ILGenerator il, FlowState state, IlStandardCall call)
    {
        int start = state.Stack.Count - call.ArgumentCount;
        // IntFromUInt64 passes the UInt64 itself to its range test.
        IlValueType target = call.Form == IlStandardCallForm.IntFromUInt64 ? state.Stack[start] : call.Operand;
        if (call.ArgumentCount == 1)
        {
            EmitConversion(il, state.Stack[start], target);
            return;
        }

        LocalBuilder[] spilled = new LocalBuilder[call.ArgumentCount];
        for (int index = call.ArgumentCount - 1; index >= 0; index--)
        {
            spilled[index] = il.DeclareLocal(state.Stack[start + index].ClrType);
            il.Emit(OpCodes.Stloc, spilled[index]);
        }
        for (int index = 0; index < call.ArgumentCount; index++)
        {
            il.Emit(OpCodes.Ldloc, spilled[index]);
            EmitConversion(il, state.Stack[start + index], target);
        }
    }

    private static void EmitDynamicStandardCall(ILGenerator il, IlStandardCall call, FieldBuilder contextField)
    {
        switch (call.Function)
        {
            case FletStandardFunction.Int:
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.ToInt)));
                break;
            case FletStandardFunction.Float:
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.ToFloat)));
                break;
            case FletStandardFunction.Min:
                il.Emit(OpCodes.Call, StandardOperation(call.ArgumentCount == 2
                    ? nameof(IlStandardOperations.Min)
                    : nameof(IlStandardOperations.MinOf)));
                break;
            case FletStandardFunction.Max:
                il.Emit(OpCodes.Call, StandardOperation(call.ArgumentCount == 2
                    ? nameof(IlStandardOperations.Max)
                    : nameof(IlStandardOperations.MaxOf)));
                break;
            case FletStandardFunction.Clamp:
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.Clamp)));
                break;
            case FletStandardFunction.Length:
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.Length)));
                break;
            case FletStandardFunction.TypeOf:
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.TypeOf)));
                break;
            case FletStandardFunction.Range:
                if (call.ArgumentCount == 2)
                {
                    il.Emit(OpCodes.Ldc_I8, 1L);
                    il.Emit(OpCodes.Call, typeof(FletValue).GetMethod(nameof(FletValue.FromInteger))!);
                }
                il.Emit(OpCodes.Ldsfld, contextField);
                il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.Range)));
                break;
            default:
                throw new InvalidOperationException($"Standard function '{call.Function}' has no dynamic IL form.");
        }
    }

    private static readonly MethodInfo? StringifyMethod =
        typeof(StandardFletModule).GetMethod("Stringify", BindingFlags.NonPublic | BindingFlags.Static);

    /// <summary>
    /// <c>str(x)</c> and <c>String(x)</c> of a typed String, Bool or number, when the native is the standard
    /// library's: the value boxed as the native call boxes it, then displayed as the native displays it.
    /// </summary>
    private static bool TryEmitTypedStringify(
        ILGenerator il,
        Instruction instruction,
        FlowState state,
        NativeFunctionDescriptor descriptor)
    {
        if (instruction.Operand2 != 1 || state.Stack.Count < 1 || StringifyMethod is null ||
            descriptor.Implementation.Method != StringifyMethod ||
            !TypedBytecodeLowerer.TryMapType(descriptor.ReturnTypeName, out IlValueType returned) || !returned.IsString)
        {
            return false;
        }
        IlValueType argument = state.Stack[^1];
        if (IsInt64(argument))
        {
            il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.DisplayInt64)));
            return true;
        }
        if (argument.IsString)
        {
            il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.DisplayString)));
            return true;
        }
        if (!argument.IsBoolean && !argument.IsNumeric)
            return false;
        EmitConversion(il, argument, IlValueType.Dynamic);
        il.Emit(OpCodes.Call, StandardOperation(nameof(IlStandardOperations.DisplayScalar)));
        return true;
    }

    private static string TypedClampName(Type operand) => operand switch
    {
        _ when operand == typeof(int) => nameof(IlStandardOperations.ClampInt32),
        _ when operand == typeof(uint) => nameof(IlStandardOperations.ClampUInt32),
        _ when operand == typeof(long) => nameof(IlStandardOperations.ClampInt64),
        _ when operand == typeof(ulong) => nameof(IlStandardOperations.ClampUInt64),
        _ when operand == typeof(float) => nameof(IlStandardOperations.ClampFloat32),
        _ when operand == typeof(double) => nameof(IlStandardOperations.ClampFloat64),
        // Arithmetic promotion is at least 32 bits wide, so no other operand type reaches here.
        _ => throw new InvalidOperationException($"No typed clamp for '{operand.Name}'.")
    };

    private static MethodInfo StandardOperation(string name) =>
        typeof(IlStandardOperations).GetMethod(name, BindingFlags.Public | BindingFlags.Static) ??
        throw new MissingMethodException(typeof(IlStandardOperations).FullName, name);
}
