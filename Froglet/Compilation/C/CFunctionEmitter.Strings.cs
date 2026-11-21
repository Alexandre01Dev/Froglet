using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Strings: literals, concatenation and interpolation, <c>str</c>, <c>print</c>, equality, and every member
/// the standard library gives <c>String</c>. The runtime half is <c>froglet-rt-text.h</c>.
/// </summary>
/// <remarks>
/// <para>
/// A string slot is a <c>FrogletValue</c>, so ownership is the emitter's ordinary machinery: a literal is lent
/// from static storage, a local is lent or taken at its last read, and every operation that builds a string
/// hands back a count of its own. The one thing strings add is reuse. An operation whose input it owns — a
/// slot that holds its own count rather than a loan — passes that count to the runtime, which writes the
/// result into the same cell when the count is the only one: <c>line = line + digit</c> appends in place,
/// and <c>word.toUpper()</c> on a word nobody else holds rewrites it. A string has no identity a program can
/// observe, so nothing can tell.
/// </para>
/// <para>
/// <c>str(n)</c> followed by a concatenation is one operation: the digits are written straight into the
/// result, with no string of their own. That is the shape interpolation compiles to, so <c>"${a}:${n}"</c>
/// costs one allocation, or none when <c>a</c> can be appended to.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    private readonly SortedDictionary<string, string> _unitDefinitions = new(StringComparer.Ordinal);

    /// <summary>The string literals, map definitions and case tables this function needs, by C name.</summary>
    internal IReadOnlyDictionary<string, string> UnitDefinitions => _unitDefinitions;

    private static readonly IlValueType BooleanType = IlValueType.Boolean;

    private static FletCFallbackReason UnsupportedText(string where) => new(
        "FLETC1511",
        $"The C backend does not emit {where}: it emits what it can give the virtual machine's exact answer for.");

    /// <summary>
    /// Emits an instruction that involves a string, a map or a slice, or returns null when the instruction
    /// is none of those and the general emitter should have it.
    /// </summary>
    private bool? TryEmitTextOrMapInstruction(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        // The map lookups this straight-line code remembers: CFunctionEmitter.MapLookups.cs.
        TrackBefore(index);
        _currentState = state;
        bool? emitted = DispatchTextOrMap(index, instruction, state, depth, out reason);
        TrackAfter(index, instruction, state);
        return emitted;
    }

    private bool? DispatchTextOrMap(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (TryEmitSliceViewInstruction(index, instruction, state, depth, out reason) is { } view)
            return view;
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant when module.Constants[instruction.Operand].Kind == FletValueKind.String:
                return TryEmitTextLiteral(index, instruction, depth, out reason);

            case OpCode.Add when depth >= 2 && IsText(state, depth - 2) && IsText(state, depth - 1):
                return TryEmitConcat(index, state, depth, out reason);

            case OpCode.Add when depth >= 2 && IsDynamicSum(index, state, depth):
                return TryEmitDynamicSum(index, state, depth, out reason);

            case OpCode.Equal or OpCode.NotEqual when depth >= 2 && IsText(state, depth - 2) && IsText(state, depth - 1):
            {
                if (!TryPeek(state, depth - 2, out string? left, out reason) ||
                    !TryPeek(state, depth - 1, out string? right, out reason))
                    return false;
                string equal = $"froglet_text_equal({left}, {right})";
                return TryStore(index, depth - 2, instruction.OpCode == OpCode.Equal ? equal : $"!{equal}",
                    BooleanType, owned: false, out reason);
            }

            case OpCode.CallNative:
                return TryEmitNativeFunction(index, instruction, state, depth, out reason);

            // `&&` and `||` test their operands' truth, which for a string is being non-empty.
            case OpCode.ToBoolean when depth >= 1:
                return TryEmitTruth(index, state, depth, out reason);

            case OpCode.GetNativeProperty when depth >= 1 && IsText(state, depth - 1):
                return TryEmitTextProperty(index, instruction, state, depth, out reason);

            case OpCode.CallNativeMethod when depth >= instruction.Operand2 + 1 &&
                                              IsText(state, depth - instruction.Operand2 - 1):
                return TryEmitTextMethod(index, instruction, state, depth, out reason);

            case OpCode.GetNativeProperty when depth >= 1 && IsDynamicValue(Effective(state, depth - 1)) &&
                                               MemberName(instruction) == "length" &&
                                               CValueModel.TryGetListElement(module, Effective(state, depth - 1).DynamicTypeName) is null &&
                                               CValueModel.TryGetMapLayout(module, Effective(state, depth - 1).DynamicTypeName) is null:
                return TryEmitDynamicLength(index, state, depth, out reason);

            case OpCode.CheckType when depth >= 1:
                return TryEmitTextOrMapTypeCheck(index, instruction, state, depth, out reason);

            default:
                return TryEmitMapOrSliceInstruction(index, instruction, state, depth, out reason);
        }
    }

    /// <summary>
    /// FletValue.IsTruthy: a Bool is itself, a number is not zero, a string or a collection is not empty, null
    /// is false and anything else is true. A statically typed operand is decided in C; a dynamic one by its kind.
    /// </summary>
    private bool TryEmitTruth(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        IlValueType type = Effective(state, depth - 1);
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        string? cType = CValueModel.TryGetCType(module, type);
        string truth = cType switch
        {
            "bool" => value!,
            "FrogletValue" when type.IsString => $"(froglet_text_length({value}) != 0)",
            "FrogletValue" => $"froglet_truthy({value})",
            _ when CValueModel.IsFloatingPoint(cType) || CValueModel.WidenedCType(cType) is not null || cType == "int64_t"
                => $"(({value}) != 0)",
            _ => string.Empty
        };
        if (truth.Length == 0)
        {
            reason = FletCFallbackReason.UnsupportedType(type.DisplayName, "a truth test");
            return false;
        }
        ForgetSlot(depth - 1);
        return TryStore(index, depth - 1, truth, BooleanType, owned: false, out reason);
    }

    private bool IsText(FlowState state, int depth) =>
        depth >= 0 && depth < state.Stack.Count && Effective(state, depth).IsString;

    private string MemberName(Instruction instruction) =>
        (uint)instruction.Operand < (uint)module.Constants.Count &&
        module.Constants[instruction.Operand].Kind == FletValueKind.String
            ? module.Constants[instruction.Operand].AsString()
            : string.Empty;

    /// <summary>
    /// The slot's value with its count handed to the callee, or null when the slot only lends it. A runtime
    /// function given a count it owns may reuse the cell; one given a loan never writes it.
    /// </summary>
    private string? TakeIfOwned(int depth, string name) =>
        IsBorrowed(depth) ? null : $"froglet_take(&{name})";

    /// <summary>
    /// A runtime call that hands back a value with a count of its own, stored at <paramref name="resultDepth"/>
    /// as the instruction at <paramref name="pushedBy"/> leaves it — straight into a local when the next
    /// instruction stores it there.
    /// </summary>
    private bool TryStoreOwnedCall(int pushedBy, int resultDepth, string call, out FletCFallbackReason? reason)
    {
        string scratch = Scratch(resultDepth);
        _body.Append("    froglet_move(&").Append(scratch).Append(", ").Append(call).AppendLine(");");
        EmitStatusCheck();
        ForgetSlot(resultDepth);
        return TryStoreOwnedFromScratch(pushedBy, resultDepth, scratch, out reason);
    }

    // ---------------------------------------------------------------------------------------------------
    // Literals, concatenation, str and print
    // ---------------------------------------------------------------------------------------------------

    /// <summary>A literal is static data lent to the stack: loading one is a store of 16 bytes.</summary>
    private bool TryEmitTextLiteral(int index, Instruction instruction, int depth, out FletCFallbackReason? reason)
    {
        string text = module.Constants[instruction.Operand].AsString();
        string value;
        if (text.Length == 0)
        {
            value = "froglet_from_text(&froglet_empty_text)";
        }
        else
        {
            string name = CValueModel.TextLiteralName(instruction.Operand);
            _unitDefinitions.TryAdd(name, CValueModel.RenderTextLiteral(name, text));
            value = $"froglet_from_text(&{name}.header)";
        }
        ForgetSlot(depth);
        return TryBorrow(index, depth, value, IlValueType.String, out reason);
    }

    private bool TryEmitConcat(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 2, out string? left, out reason) ||
            !TryPeek(state, depth - 1, out string? right, out reason))
            return false;
        string target = TextTarget(index, depth - 2);
        string call = TakeIfOwned(depth - 2, left!) is { } taken
            ? $"froglet_text_append({taken}, {right}, {target}, status)"
            : $"froglet_text_concat({left}, {right}, {target}, status)";
        return TryStoreOwnedCall(index, depth - 2, call, out reason);
    }

    /// <summary>
    /// An addition the lowering could not type, of two dynamic values. It may be two strings at runtime — an
    /// <c>Any</c> holding one — and the virtual machine concatenates those, so the runtime checks for that
    /// before doing the arithmetic.
    /// </summary>
    private bool IsDynamicSum(int index, FlowState state, int depth) =>
        TryGetPushedType(index, out IlValueType pushed, out _) && IsDynamicValue(pushed) &&
        IsDynamicValue(Effective(state, depth - 2)) && IsDynamicValue(Effective(state, depth - 1));

    private bool TryEmitDynamicSum(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 2, out string? left, out reason) ||
            !TryPeek(state, depth - 1, out string? right, out reason))
            return false;
        return TryStoreOwnedCall(index, depth - 2, $"froglet_dyn_add_text({left}, {right}, status)", out reason);
    }

    private bool? TryEmitNativeFunction(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string? name = nativeFunctionName?.Invoke(instruction.Operand);
        int arguments = instruction.Operand2;
        switch (name)
        {
            case "std.str" when arguments == 1:
                return TryEmitStr(index, state, depth, out reason);
            case "std.print":
                return TryEmitPrint(index, state, depth, arguments, out reason);
            default:
                reason = FletCFallbackReason.UnsupportedOpCode(OpCode.CallNative);
                return false;
        }
    }

    /// <summary>
    /// <c>str</c>, as FletValue.ToDisplayString writes it: an Int's invariant digits, <c>true</c> or
    /// <c>false</c>, a string itself. A Float is refused: .NET's shortest round-trip formatting is not one a C
    /// library reproduces digit for digit, and a close answer would be a wrong one.
    /// </summary>
    private bool TryEmitStr(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        int argument = depth - 1;
        IlValueType type = Effective(state, argument);

        string? cType = CValueModel.TryGetCType(module, type);
        if (!TryPeek(state, argument, out string? value, out reason))
            return false;

        // A string is its own display string — unless it is longer than one rendering may be, when the
        // virtual machine cuts it: froglet_text_display.
        if (type.IsString)
            return TryStoreOwnedCall(index, argument, $"froglet_text_display({value}, status)", out reason);

        if (cType == "bool")
            return TryStoreOwnedCall(index, argument, $"froglet_text_from_bool({value})", out reason);

        if (cType is not null && CValueModel.WidenedCType(cType) == "int64_t" || cType == "int64_t")
        {
            string number = cType == "int64_t" ? value! : $"((int64_t)({value}))";
            // str(n) followed by a concatenation that puts it on the right: the digits go straight into the
            // result. This is what an interpolation compiles to.
            if (index + 2 < typed.EndPoint && !_labels.Contains(index + 1) &&
                module.Instructions[index + 1].OpCode == OpCode.Add && argument >= 1 && IsText(state, argument - 1) &&
                typed.States[index + 2 - _function.EntryPoint] is { } after && after.Stack.Count == argument &&
                after.Stack[^1].IsString)
            {
                if (!TryPeek(state, argument - 1, out string? left, out reason))
                    return false;
                string target = TextTarget(index + 1, argument - 1);
                string call = TakeIfOwned(argument - 1, left!) is { } taken
                    ? $"froglet_text_append_i64({taken}, {number}, {target}, status)"
                    : $"froglet_text_concat_i64({left}, {number}, {target}, status)";
                _fused.Add(index + 1);
                return TryStoreOwnedCall(index + 1, argument - 1, call, out reason);
            }
            return TryStoreOwnedCall(index, argument,
                $"froglet_text_from_i64({number}, {TextTarget(index, argument)}, status)", out reason);
        }

        reason = UnsupportedText($"str of a '{type.DisplayName}' natively");
        return false;
    }

    /// <summary>
    /// <c>print</c>: each argument's display string, separated by spaces, then a newline, on standard output.
    /// The arguments it can display exactly are the ones <c>str</c> can: an Int, a Bool, a String, null.
    /// </summary>
    private bool TryEmitPrint(int index, FlowState state, int depth, int arguments, out FletCFallbackReason? reason)
    {
        reason = null;
        int first = depth - arguments;
        for (int argument = 0; argument < arguments; argument++)
        {
            int slot = first + argument;
            IlValueType type = Effective(state, slot);
            string? cType = CValueModel.TryGetCType(module, type);
            if (!TryPeek(state, slot, out string? value, out reason))
                return false;
            if (argument > 0)
                _body.AppendLine("    froglet_print_space();");
            if (type.IsString)
                _body.Append("    froglet_print_text(").Append(value).AppendLine(");");
            else if (type.IsNull)
                _body.AppendLine("    froglet_print_null();");
            else if (cType == "bool")
                _body.Append("    froglet_print_bool(").Append(value).AppendLine(");");
            else if (cType == "int64_t" || CValueModel.WidenedCType(cType) == "int64_t")
                _body.Append("    froglet_print_i64((int64_t)(").Append(value).AppendLine("));");
            else
            {
                reason = UnsupportedText($"print of a '{type.DisplayName}' natively");
                return false;
            }
        }
        _body.AppendLine("    froglet_print_end();");
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        return TryStore(index, first, "froglet_null()", pushed, owned: false, out reason);
    }

    // ---------------------------------------------------------------------------------------------------
    // Members
    // ---------------------------------------------------------------------------------------------------

    private bool TryEmitTextProperty(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 1, out string? text, out reason))
            return false;
        string? expression = MemberName(instruction) switch
        {
            "length" => $"froglet_text_length({text})",
            "isEmpty" => $"(froglet_text_length({text}) == 0)",
            _ => null
        };
        if (expression is null)
        {
            reason = UnsupportedText($"the String property '{MemberName(instruction)}'");
            return false;
        }
        IlValueType type = MemberName(instruction) == "length" ? IntegerType : BooleanType;
        ForgetSlot(depth - 1);
        return TryStore(index, depth - 1, expression, type, owned: false, out reason);
    }

    /// <summary>
    /// <c>length</c> on a value the lowering could not type — an Any holding a string, a list or a map. The
    /// runtime looks at the kind, as the virtual machine resolves the member by the receiver's runtime type,
    /// and any other kind is its FLET3004.
    /// </summary>
    private bool TryEmitDynamicLength(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, depth - 1, out string? value, out reason))
            return false;
        string variable = $"g{index}";
        Declare(variable, "int64_t", owned: false);
        _body.Append("    ").Append(variable).Append(" = froglet_dyn_length(").Append(value).AppendLine(", status);");
        EmitStatusCheck();
        ForgetSlot(depth - 1);
        return TryStore(index, depth - 1, variable, IntegerType, owned: false, out reason);
    }

    /// <summary>
    /// The value of a String argument, or null with a reason. A String member takes a String: a statically
    /// typed one is passed as it is, one held in a dynamic slot is checked first, with FLET3002 and the
    /// interpreter's own message when it is not one.
    /// </summary>
    private string? TryTextArgument(FlowState state, int slot, string message, out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, slot, out string? value, out reason))
            return null;
        IlValueType type = Effective(state, slot);
        if (type.IsString)
            return value;
        if (IsDynamicValue(type))
        {
            _body.Append("    if (!froglet_text_require(").Append(value).Append(", \"")
                .Append(message).AppendLine("\", status)) goto " + EpilogueLabel + ";");
            return value;
        }
        reason = UnsupportedText($"a String member given a '{type.DisplayName}'");
        return null;
    }

    /// <summary>An Int argument as an int64_t, or null with a reason.</summary>
    private string? TryIntegerArgument(FlowState state, int slot, out FletCFallbackReason? reason)
    {
        if (!TryPeek(state, slot, out string? value, out reason))
            return null;
        IlValueType type = Effective(state, slot);
        string? cType = CValueModel.TryGetCType(module, type);
        if (cType == "int64_t")
            return value;
        if (CValueModel.WidenedCType(cType) == "int64_t")
            return $"((int64_t)({value}))";
        reason = UnsupportedText($"a String member given a '{type.DisplayName}' where it takes an Int");
        return null;
    }

    private bool TryEmitTextMethod(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        string name = MemberName(instruction);
        int arguments = instruction.Operand2;
        int receiver = depth - arguments - 1;
        if (!TryPeek(state, receiver, out string? text, out reason))
            return false;

        switch (name, arguments)
        {
            case ("contains" or "startsWith" or "endsWith" or "indexOf", 1):
            {
                if (TryTextArgument(state, depth - 1, $"{name} expects a String argument.", out reason) is not { } search)
                    return false;
                string helper = name switch
                {
                    "contains" => "froglet_text_contains",
                    "startsWith" => "froglet_text_starts_with",
                    "endsWith" => "froglet_text_ends_with",
                    _ => "froglet_text_index_of"
                };
                ForgetSlot(receiver);
                return TryStore(index, receiver, $"{helper}({text}, {search})",
                    name == "indexOf" ? IntegerType : BooleanType, owned: false, out reason);
            }

            case ("substring", 1 or 2):
            {
                if (TryIntegerArgument(state, receiver + 1, out reason) is not { } start)
                    return false;
                string length = "0";
                if (arguments == 2)
                {
                    if (TryIntegerArgument(state, receiver + 2, out reason) is not { } count)
                        return false;
                    length = count;
                }
                return TryStoreOwnedCall(index, receiver,
                    $"froglet_text_substring({text}, {start}, {(arguments == 2 ? "true" : "false")}, {length}, " +
                    $"{TextTarget(index, receiver)}, status)", out reason);
            }

            case ("replace", 2):
            {
                const string message = "replace expects two Strings and a non-empty search value.";
                if (TryTextArgument(state, receiver + 1, message, out reason) is not { } search ||
                    TryTextArgument(state, receiver + 2, message, out reason) is not { } replacement)
                    return false;
                return TryStoreOwnedCall(index, receiver,
                    $"froglet_text_replace({text}, {search}, {replacement}, {TextTarget(index, receiver)}, status)",
                    out reason);
            }

            case ("trim", 0):
                return TryStoreOwnedCall(index, receiver,
                    $"froglet_text_trim({text}, {TextTarget(index, receiver)}, status)", out reason);

            case ("toUpper" or "toLower", 0):
            {
                bool upper = name == "toUpper";
                if (CTextCasing.Definition(upper) is not { } table)
                {
                    reason = UnsupportedText($"'{name}': this .NET runtime maps a code point to another length");
                    return false;
                }
                _unitDefinitions.TryAdd(CTextCasing.MapName(upper), table);
                string map = CTextCasing.MapName(upper);
                string target = TextTarget(index, receiver);
                string call = TakeIfOwned(receiver, text!) is { } taken
                    ? $"froglet_text_change_case({taken}, true, &{map}, {target}, status)"
                    : $"froglet_text_change_case({text}, false, &{map}, {target}, status)";
                return TryStoreOwnedCall(index, receiver, call, out reason);
            }

            default:
                reason = UnsupportedText($"the String method '{name}' with {arguments} argument(s)");
                return false;
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Type checks and conversions
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A check a string or a map already satisfies by its static type emits nothing; a check of a dynamic
    /// value against String is the general emitter's, through the String contract table.
    /// </summary>
    private bool? TryEmitTextOrMapTypeCheck(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string expectedName = MemberName(instruction);
        IlValueType source = Effective(state, depth - 1);
        if (CValueModel.TryGetMapLayout(module, expectedName) is { } expectedMap)
        {
            if (CValueModel.TryGetMapLayout(module, source.DynamicTypeName) is { } sourceMap &&
                sourceMap.DefinitionName == expectedMap.DefinitionName)
                return true;
            reason = UnsupportedMap($"a runtime check against '{expectedName}'");
            return false;
        }

        FletRuntimeTypeCheck resolved = module.GetRuntimeTypeCheck(expectedName);
        if (source.IsString && resolved.Shape is FletRuntimeTypeCheck.Kind.ExactKind &&
            resolved.ValueKind == FletValueKind.String)
            return true;
        return null;
    }

    /// <summary>Whether a conversion reads a String out of a dynamic slot, which checks the kind and can fail.</summary>
    private bool IsCheckedTextConversion(IlValueType source, IlValueType target) =>
        target.IsString && !source.IsString && !source.IsNull &&
        CValueModel.TryGetCType(module, source) == "FrogletValue";

    /// <summary>
    /// A conversion into a String or a map, or null when neither is involved. Both are dynamic values
    /// natively, so the general rule — the same C type is no conversion — would read any dynamic value as a
    /// string; a String target therefore checks the kind, as reading an Int out of a dynamic value does, and
    /// a map target accepts only a map of the same layout.
    /// </summary>
    private bool? TryConvertTextOrMap(string expression, IlValueType source, IlValueType target,
        out string? converted, out FletCFallbackReason? reason)
    {
        converted = expression;
        reason = null;
        if (target.IsString)
        {
            if (source.IsString)
                return true;
            if (CValueModel.TryGetCType(module, source) == "FrogletValue" && !source.IsNull)
            {
                converted = $"froglet_unbox_text({expression}, status)";
                return true;
            }
            reason = FletCFallbackReason.UnsupportedType(source.DisplayName, "a conversion to String");
            return false;
        }

        if (CValueModel.TryGetMapLayout(module, target.DynamicTypeName) is { } targetMap)
        {
            if (CValueModel.TryGetMapLayout(module, source.DynamicTypeName) is { } sourceMap &&
                sourceMap.DefinitionName == targetMap.DefinitionName)
                return true;
            reason = UnsupportedMap($"a conversion from '{source.DisplayName}' to '{target.DisplayName}'");
            return false;
        }

        return null;
    }
}
