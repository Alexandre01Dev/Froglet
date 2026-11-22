using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

namespace Froglet.Compilation.C;

/// <summary>
/// The standard-library globals of FROGLET_SPEC.md §13 natively: <c>Int</c>, <c>Float</c>, <c>String</c>,
/// <c>typeOf</c>, <c>len</c>, <c>range</c>, <c>min</c>, <c>max</c> and <c>clamp</c>, with the virtual machine's exact
/// results and failure codes (FletStandardFunctions.cs holds the rules; the C helpers are at the end of
/// froglet-rt.h).
/// </summary>
/// <remarks>
/// <para>
/// A call is recognised by its descriptor's <see cref="NativeFunctionDescriptor.StandardFunction"/> tag, which only the
/// standard module sets, so a host's own <c>min</c> is never taken for this one. It is classified by
/// <see cref="IlStandardCalls"/> — the classification the typed lowering already used to type its result — so the C
/// a call becomes and the type the lowering recorded cannot disagree: a typed form is a C conversion or comparison in
/// place, the dynamic form boxes its arguments and calls the helper that applies the dynamic rule.
/// </para>
/// <para>
/// <c>panic</c> and <c>assert</c> never reach a native call: the compiler emits <c>throw Error(code, message)</c>.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    /// <summary>The host's descriptor of a native function id, to read its standard-library tag.</summary>
    internal Func<int, NativeFunctionDescriptor?>? NativeFunction { get; init; }

    private bool? TryEmitStandardFunction(int index, int functionId, FlowState state, int depth, int arguments,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (NativeFunction?.Invoke(functionId) is not { StandardFunction: not FletStandardFunction.None } descriptor)
            return null;
        if (descriptor.StandardFunction == FletStandardFunction.String)
            return arguments == 1 ? TryEmitStr(index, state, depth, out reason) : null;
        if (!IlStandardCalls.TryClassify(descriptor, state.Stack, arguments, out IlStandardCall call))
            return null;

        int first = depth - arguments;
        return descriptor.StandardFunction switch
        {
            FletStandardFunction.Int => TryEmitStandardInt(index, state, first, call, out reason),
            FletStandardFunction.Float => TryEmitStandardFloat(index, state, first, call, out reason),
            FletStandardFunction.Min or FletStandardFunction.Max =>
                TryEmitStandardExtreme(index, state, first, call, descriptor.StandardFunction == FletStandardFunction.Max,
                    out reason),
            FletStandardFunction.Clamp => TryEmitStandardClamp(index, state, first, call, out reason),
            FletStandardFunction.Length => TryEmitStandardLength(index, state, first, call, out reason),
            FletStandardFunction.TypeOf => TryEmitStandardTypeOf(index, state, first, out reason),
            FletStandardFunction.Range => TryEmitStandardRange(index, state, first, arguments, out reason),
            _ => null
        };
    }

    private bool TryEmitStandardInt(int index, FlowState state, int first, IlStandardCall call,
        out FletCFallbackReason? reason)
    {
        switch (call.Form)
        {
            case IlStandardCallForm.IntFromInteger:
                // Every integer width widens to Int exactly.
                return TryStandardArgument(state, first, call.Operand, out string? integer, out reason) &&
                    TryStoreStandardScalar(index, first, integer!, call.Result, fails: false, out reason);
            case IlStandardCallForm.IntFromUInt64:
                return TryStandardArgument(state, first, call.Operand, out string? word, out reason) &&
                    TryStoreStandardScalar(index, first, $"froglet_std_int_u64((uint64_t)({word}), status)",
                        call.Result, fails: true, out reason);
            case IlStandardCallForm.IntFromFloat:
                return TryStandardArgument(state, first, call.Operand, out string? number, out reason) &&
                    TryStoreStandardScalar(index, first, $"froglet_std_int_f64({number}, status)", call.Result,
                        fails: true, out reason);
            default:
                return TryStandardArgument(state, first, IlValueType.Dynamic, out string? value, out reason) &&
                    TryStoreStandardScalar(index, first, $"froglet_std_int_value({value}, status)", call.Result,
                        fails: true, out reason);
        }
    }

    private bool TryEmitStandardFloat(int index, FlowState state, int first, IlStandardCall call,
        out FletCFallbackReason? reason)
    {
        if (call.Form == IlStandardCallForm.FloatFromNumber)
        {
            // An integer becomes the nearest double, ties to even, as .NET's conversion rounds; a Float32 widens.
            return TryStandardArgument(state, first, call.Operand, out string? number, out reason) &&
                TryStoreStandardScalar(index, first, number!, call.Result, fails: false, out reason);
        }
        return TryStandardArgument(state, first, IlValueType.Dynamic, out string? value, out reason) &&
            TryStoreStandardScalar(index, first, $"froglet_std_float_value({value}, status)", call.Result,
                fails: true, out reason);
    }

    private bool TryEmitStandardExtreme(int index, FlowState state, int first, IlStandardCall call, bool maximum,
        out FletCFallbackReason? reason)
    {
        if (call.Form == IlStandardCallForm.TypedExtreme)
        {
            if (!TryStandardArgument(state, first, call.Operand, out string? a, out reason) ||
                !TryStandardArgument(state, first + 1, call.Operand, out string? b, out reason))
                return false;
            string? cType = CValueModel.TryGetCType(module, call.Operand);
            // Two integers compare exactly; two Floats follow IEEE 754-2019 (NaN propagates, -0.0 below 0.0).
            string picked = cType switch
            {
                "double" => $"froglet_std_{(maximum ? "max" : "min")}_f64({a}, {b})",
                "float" => $"froglet_std_{(maximum ? "max" : "min")}_f32({a}, {b})",
                _ => $"(({a}) {(maximum ? ">" : "<")} ({b}) ? ({a}) : ({b}))"
            };
            return TryStoreStandardScalar(index, first, picked, call.Result, fails: false, out reason);
        }

        if (call.ArgumentCount == 2)
        {
            if (!TryStandardArgument(state, first, IlValueType.Dynamic, out string? a, out reason) ||
                !TryStandardArgument(state, first + 1, IlValueType.Dynamic, out string? b, out reason))
                return false;
            return TryStoreOwnedCall(index, first,
                $"froglet_std_extreme_value({a}, {b}, {(maximum ? "true" : "false")}, status)", out reason);
        }

        // One List, Set or Deque of numbers, folded in iteration order.
        if (!TryStandardArgument(state, first, IlValueType.Dynamic, out string? values, out reason))
            return false;
        return TryStoreOwnedCall(index, first,
            $"froglet_std_extreme_of({values}, {(maximum ? "true" : "false")}, status)", out reason);
    }

    private bool TryEmitStandardClamp(int index, FlowState state, int first, IlStandardCall call,
        out FletCFallbackReason? reason)
    {
        if (call.Form == IlStandardCallForm.TypedClamp)
        {
            string? cType = CValueModel.TryGetCType(module, call.Operand);
            if (cType == "uint64_t")
                return RefuseStandard("clamp of UInt64 values", out reason);
            if (!TryStandardArgument(state, first, call.Operand, out string? value, out reason) ||
                !TryStandardArgument(state, first + 1, call.Operand, out string? minimum, out reason) ||
                !TryStandardArgument(state, first + 2, call.Operand, out string? maximum, out reason))
                return false;
            string clamped = cType switch
            {
                "double" => $"froglet_std_clamp_f64({value}, {minimum}, {maximum}, status)",
                "float" => $"froglet_std_clamp_f32({value}, {minimum}, {maximum}, status)",
                // Every other promoted type is a signed or unsigned integer of at most 32 bits, or Int itself,
                // which Int64 orders exactly.
                _ => $"(({cType})froglet_std_clamp_i64((int64_t)({value}), (int64_t)({minimum}), " +
                    $"(int64_t)({maximum}), status))"
            };
            return TryStoreStandardScalar(index, first, clamped, call.Result, fails: true, out reason);
        }

        if (!TryStandardArgument(state, first, IlValueType.Dynamic, out string? v, out reason) ||
            !TryStandardArgument(state, first + 1, IlValueType.Dynamic, out string? lo, out reason) ||
            !TryStandardArgument(state, first + 2, IlValueType.Dynamic, out string? hi, out reason))
            return false;
        return TryStoreOwnedCall(index, first, $"froglet_std_clamp_value({v}, {lo}, {hi}, status)", out reason);
    }

    private bool TryEmitStandardLength(int index, FlowState state, int first, IlStandardCall call,
        out FletCFallbackReason? reason)
    {
        if (call.Form == IlStandardCallForm.StringLength)
        {
            return TryStandardArgument(state, first, IlValueType.String, out string? text, out reason) &&
                TryStoreStandardScalar(index, first, $"froglet_as_text({text})->length", call.Result, fails: false,
                    out reason);
        }
        return TryStandardArgument(state, first, IlValueType.Dynamic, out string? value, out reason) &&
            TryStoreStandardScalar(index, first, $"froglet_std_len_value({value}, status)", call.Result, fails: true,
                out reason);
    }

    /// <summary>
    /// <c>typeOf</c>: the runtime representation's name. A value the C holds as a scalar has its name decided now —
    /// every integer width is <c>Int</c>, every float width <c>Float</c>, as the virtual machine reports them — and a
    /// dynamic value is named by the runtime.
    /// </summary>
    private bool TryEmitStandardTypeOf(int index, FlowState state, int first, out FletCFallbackReason? reason)
    {
        reason = null;
        IlValueType type = Effective(state, first);
        string? cType = CValueModel.TryGetCType(module, type);
        string? constant = type.IsString ? FletTypeFacts.String
            : cType == "bool" ? FletTypeFacts.Bool
            : cType is "double" or "float" ? FletTypeFacts.Float
            : cType == "int64_t" || CValueModel.WidenedCType(cType) == "int64_t" || cType == "uint64_t"
                ? FletTypeFacts.Int
                : null;
        if (constant is not null && !_virtualSlots.ContainsKey(first))
        {
            // The argument was computed (and checked) all the same; it is read, so its slot is not left unread.
            if (!TryPeek(state, first, out string? argument, out reason))
                return false;
            _body.Append("    (void)").Append(argument).AppendLine(";");
            ForgetSlot(first);
            return TryStoreOwnedCall(index, first, $"froglet_text_from_cstr(\"{constant}\", status)", out reason);
        }
        if (cType != "FrogletValue" || _virtualSlots.ContainsKey(first))
            return RefuseStandard($"typeOf of a '{type.DisplayName}'", out reason);
        if (!TryPeek(state, first, out string? value, out reason))
            return false;
        return TryStoreOwnedCall(index, first, $"froglet_std_type_of({value}, status)", out reason);
    }

    /// <summary><c>range(start, end, step = 1)</c>: a new <c>List&lt;Int&gt;</c> of the values the loop visits.</summary>
    private bool TryEmitStandardRange(int index, FlowState state, int first, int arguments,
        out FletCFallbackReason? reason)
    {
        if (CValueModel.TryGetListElement(module, FletTypeFacts.MakeListType(FletTypeFacts.Int)) is not { } element)
            return RefuseStandard("range without a List<Int> layout", out reason);
        FletTypeFacts.TryGetNumericType(FletTypeFacts.Int, out FletNumericType? intType);
        IlValueType integer = IlValueType.FromNumeric(intType!);
        if (!TryStandardArgument(state, first, integer, out string? start, out reason) ||
            !TryStandardArgument(state, first + 1, integer, out string? end, out reason))
            return false;
        string step = "1";
        if (arguments == 3 && !TryStandardArgument(state, first + 2, integer, out step!, out reason))
            return false;
        UseList(element);
        return TryStoreOwnedCall(index, first,
            $"froglet_std_range({start}, {end}, {step}, &{element.DefinitionName}, status)", out reason);
    }

    /// <summary>
    /// An argument converted to <paramref name="target"/>, refused when the conversion could fail: the typed forms
    /// only ever convert a typed number to a wider one, and the dynamic forms box.
    /// </summary>
    private bool TryStandardArgument(FlowState state, int depth, IlValueType target, out string? value,
        out FletCFallbackReason? reason)
    {
        value = null;
        IlValueType source = Effective(state, depth);
        if (ConversionCanFail(source, target))
            return RefuseStandard($"a '{source.DisplayName}' argument it would have to check as '{target.DisplayName}'",
                out reason);
        if (!TryPeek(state, depth, out string? raw, out reason))
            return false;
        return TryConvert(raw!, source, target, out value, out reason);
    }

    /// <summary>A scalar result in a variable of its own, the status checked when the helper can fail.</summary>
    private bool TryStoreStandardScalar(int index, int first, string expression, IlValueType result, bool fails,
        out FletCFallbackReason? reason)
    {
        if (!TryGetCType(result, "a standard function's result", out string? cType, out reason))
            return false;
        string variable = $"g{index}";
        Declare(variable, cType!, owned: false);
        _body.Append("    ").Append(variable).Append(" = ").Append(expression).AppendLine(";");
        if (fails)
            EmitStatusCheck();
        ForgetSlot(first);
        return TryStore(index, first, variable, result, owned: false, out reason);
    }

    private static bool RefuseStandard(string what, out FletCFallbackReason? reason)
    {
        reason = new FletCFallbackReason("FLETC1502", $"The C backend does not emit {what} yet.");
        return false;
    }
}
