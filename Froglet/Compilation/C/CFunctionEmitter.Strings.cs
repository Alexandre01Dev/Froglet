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

    /// <summary>
    /// The sum-types emitter keeps string constants as C literals beside the stack (<c>_staticStrings</c>) for
    /// Error and throw. A literal this file also put in the slot is recorded here with that same C text; a C
    /// string with no native String behind it — an Error's code read back — is not, and a String operation
    /// reaching such a slot is refused rather than reading a slot nothing wrote.
    /// </summary>
    private readonly Dictionary<int, string> _backedText = [];

    private bool IsBackedText(int depth) =>
        _staticStrings.TryGetValue(depth, out string? literal) && _backedText.TryGetValue(depth, out string? backed) &&
        literal == backed;

    private void BackText(int depth, string literal) => _backedText[depth] = literal;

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

        // An operand that is a C string only, which the sum-types emitter did not consume itself.
        int consumed = PopCount(instruction) ?? depth;
        for (int operand = Math.Max(0, depth - consumed); operand < depth; operand++)
        {
            if (_staticStrings.ContainsKey(operand) && !IsBackedText(operand))
            {
                reason = UnsupportedText("a String read from an Error, other than by comparing or throwing it");
                return false;
            }
        }

        bool? emitted = DispatchTextOrMap(index, instruction, state, depth, out reason);
        TrackAfter(index, instruction, state);
        return emitted;
    }

    private bool? DispatchTextOrMap(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        // Set, Deque, PriorityQueue and the others: CFunctionEmitter.Collections.cs.
        if (TryEmitCollectionInstruction(index, instruction, state, depth, out reason) is { } collection)
            return collection;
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

            case OpCode.GetNativeProperty when depth >= 1 && IsText(state, depth - 1):
                return TryEmitTextProperty(index, instruction, state, depth, out reason);

            case OpCode.CallNativeMethod when depth >= instruction.Operand2 + 1 &&
                                              IsText(state, depth - instruction.Operand2 - 1):
                return TryEmitTextMethod(index, instruction, state, depth, out reason);

            case OpCode.CallNativeMethod when instruction.Operand2 == 1 && depth >= 2 &&
                                              MemberName(instruction) == "toFixed" &&
                                              CValueModel.TryGetCType(module, Effective(state, depth - 2)) is
                                                  "double" or "float" or "int64_t" or "FrogletValue":
                return TryEmitToFixed(index, state, depth, out reason);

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
        if (_staticStrings.TryGetValue(depth, out string? literal))
            BackText(depth, literal);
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
        // The §13 globals, recognised by the standard module's own tag: CFunctionEmitter.Standard.cs.
        if (TryEmitStandardFunction(index, instruction.Operand, state, depth, arguments, out reason) is { } standard)
            return standard;
        switch (name)
        {
            case "std.str" when arguments == 1:
                return TryEmitStr(index, state, depth, out reason);
            case "std.print":
                return TryEmitPrint(index, state, depth, arguments, out reason);
            default:
                if (name is not null && CNativeFunctions.TryGet(name, arguments, out CNativeFunctions.Native? native))
                    return TryEmitTableNative(index, state, depth, arguments, native!, out reason);
                if (name is not null && HostCalls)
                    return TryEmitHostCall(index, name, state, depth, arguments, out reason);
                reason = new FletCFallbackReason(
                    "FLETC1502",
                    $"The C backend has no C implementation of the host function '{name ?? "(unknown)"}' with " +
                    $"{arguments} argument(s); one is declared in CNativeFunctions.");
                return false;
        }
    }

    /// <summary>A host function with a C implementation in <see cref="CNativeFunctions"/>: a direct call.</summary>
    private bool TryEmitTableNative(int index, FlowState state, int depth, int arguments,
        CNativeFunctions.Native native, out FletCFallbackReason? reason)
    {
        reason = null;
        int first = depth - arguments;
        if (native.Parameters.Length != arguments)
        {
            reason = FletCFallbackReason.UnexpectedStack($"'{native.CFunction}' takes {native.Parameters.Length} argument(s)");
            return false;
        }
        if (native.Definition is { } definition)
            _unitDefinitions.TryAdd(native.CFunction, definition);
        // A list the C implementation creates or reads is one of the unit's list definitions (std.toUtf8's
        // flet_list_uint8), defined before the unit's definitions that name it.
        foreach (IlValueType type in native.Parameters.Append(native.Result))
        {
            if (CValueModel.TryGetListElement(module, type.DynamicTypeName) is { } element)
                UseList(element);
        }

        List<string> values = [];
        for (int argument = 0; argument < arguments; argument++)
        {
            IlValueType source = Effective(state, first + argument);
            IlValueType target = native.Parameters[argument];
            // A typed list shares FrogletValue with Any and with every other list layout, so no conversion would
            // check it: the C implementation reads its items as that layout, and only that list may reach it.
            bool uncheckedList = CValueModel.TryGetListElement(module, target.DynamicTypeName) is not null &&
                                 source.DynamicTypeName != target.DynamicTypeName;
            // A page function given a dynamic value where it takes a String (`el.setAttribute(name, attrs[name])`):
            // the virtual machine hands the value to the page as it is, and a page reads it as text; natively anything
            // but a String fails first, with the contract failure FLET2005, rather than reach the page as another kind.
            if (!uncheckedList && ConversionCanFail(source, target) && target.IsString &&
                native.CFunction.StartsWith("froglet_dom_", StringComparison.Ordinal) &&
                CValueModel.TryGetCType(module, source) == "FrogletValue")
            {
                if (!TryPeek(state, first + argument, out string? dynamicText, out reason))
                    return false;
                _body.Append("    if (").Append(dynamicText).AppendLine(".kind != FROGLET_STRING) {");
                _body.Append("        froglet_fail(status, \"FLET2005\", ")
                    .Append(CStringLiteral($"Argument {argument + 1} of a page function expects 'String'.")).AppendLine(");");
                _body.Append("        goto ").Append(EpilogueLabel).AppendLine(";");
                _body.AppendLine("    }");
                values.Add(dynamicText!);
                continue;
            }
            if (uncheckedList || ConversionCanFail(source, target))
            {
                reason = UnsupportedText($"'{native.CFunction}' given a '{source.DisplayName}' it would have to check");
                return false;
            }
            if (!TryPeek(state, first + argument, out string? raw, out reason) ||
                !TryConvert(raw!, source, target, out string? converted, out reason))
                return false;
            values.Add(converted!);
        }
        if (native.TakesStatus)
            values.Add("status");
        string call = $"{native.CFunction}({string.Join(", ", values)})";

        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (native.Result.IsNull || native.Result.IsVoid)
        {
            _body.Append("    ").Append(call).AppendLine(";");
            if (native.TakesStatus)
                EmitStatusCheck();
            return TryStore(index, first, "froglet_null()", pushed, owned: false, out reason);
        }
        if (CValueModel.TryGetCType(module, native.Result) == "FrogletValue")
            return TryStoreOwnedCall(index, first, call, out reason);
        string result = $"g{index}";
        if (!TryGetCType(native.Result, "a host function's result", out string? resultCType, out reason))
            return false;
        Declare(result, resultCType!, owned: false);
        _body.Append("    ").Append(result).Append(" = ").Append(call).AppendLine(";");
        if (native.TakesStatus)
            EmitStatusCheck();
        ForgetSlot(first);
        return TryStore(index, first, result, native.Result, owned: false, out reason);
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

        if (TryDisplayExpression(index, type, cType, value!, print: false, out string? display, out reason) is not true)
            return false;
        return TryStoreOwnedCall(index, argument, display!, out reason);
    }

    /// <summary>
    /// The display of a value no fast path covers, as FletValue.ToDisplayString renders it (froglet-rt-text.h,
    /// "Display strings"): an expression giving the display string for <c>str</c>, or a statement writing it
    /// for <c>print</c>. A Float has its own formatter; any value held as a dynamic value — a record cell, a
    /// list, a map, a boxed enum, null, an Any — goes through the one function that reads what to write from
    /// the definitions the cells carry; a typed record held as its value struct is displayed from its
    /// members. A sum type held as its value struct is refused: its layout is the sum types' to display.
    /// </summary>
    private bool? TryDisplayExpression(int index, IlValueType type, string? cType, string value, bool print,
        out string? display, out FletCFallbackReason? reason)
    {
        reason = null;
        display = null;
        if (cType is "double" or "float")
        {
            display = print ? $"froglet_print_f64((double)({value}))" : $"froglet_text_from_f64((double)({value}), status)";
            return true;
        }
        if (cType == "FrogletValue")
        {
            display = print ? $"froglet_print_value({value}, status)" : $"froglet_text_display_value({value}, status)";
            return true;
        }
        if (cType is not null && !CValueModel.IsSumCType(cType) && CValueModel.TryGetByValueRecord(module, type) is var record &&
            record >= 0 && cType == CValueModel.RecordValueName(record))
        {
            string members = $"x{index}_shown";
            Declare(members, cType, owned: false);
            _body.Append("    ").Append(members).Append(" = ").Append(value).AppendLine(";");
            _usedRecords.Add(record);
            string definition = CValueModel.RecordDefinitionName(record);
            display = print
                ? $"froglet_print_record(&{definition}, &{members}, status)"
                : $"froglet_text_display_record(&{definition}, &{members}, status)";
            return true;
        }
        // An enum or a Result held as its value struct: CFunctionEmitter.SumTypes.cs.
        if (CValueModel.IsSumCType(cType))
            return TryDisplaySumType(type, value, print, out display, out reason);
        reason = UnsupportedText($"the display of a '{type.DisplayName}' natively");
        return false;
    }

    /// <summary>
    /// <c>print</c>: each argument's display string, separated by spaces, then a newline, on standard output.
    /// The arguments it can display exactly are the ones <c>str</c> can: an Int, a Bool, a String, null.
    /// </summary>
    private bool TryEmitPrint(int index, FlowState state, int depth, int arguments, out FletCFallbackReason? reason)
    {
        reason = null;
        EmitHostFlushBeforePrint();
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
            else if (TryDisplayExpression(index * 64 + argument, type, cType, value!, print: true, out string? display,
                         out reason) is true)
            {
                _body.Append("    ").Append(display).AppendLine(";");
                EmitStatusCheck();
            }
            else
                return false;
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
            "utf8Length" => $"froglet_text_utf8_length({text})",
            _ => null
        };
        if (expression is null)
        {
            reason = UnsupportedText($"the String property '{MemberName(instruction)}'");
            return false;
        }
        if (MemberName(instruction) == "utf8Length")
            _unitDefinitions.TryAdd("froglet_text_utf8_length", FletCUtf8.Measure);
        IlValueType type = MemberName(instruction) is "length" or "utf8Length" ? IntegerType : BooleanType;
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

    /// <summary>
    /// <c>x.toFixed(digits)</c> on an Int, a Float or a dynamic number: froglet_text_to_fixed (froglet-rt.h), which
    /// writes what FletStandardFunctions.FormatFixed and the web build's $tf write.
    /// </summary>
    private bool TryEmitToFixed(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        int receiver = depth - 2;
        if (!TryPeek(state, receiver, out string? number, out reason))
            return false;
        if (TryIntegerArgument(state, depth - 1, out reason) is not { } digits)
            return false;
        string call = CValueModel.TryGetCType(module, Effective(state, receiver)) == "FrogletValue"
            ? $"froglet_text_to_fixed_value({number}, {digits}, status)"
            : $"froglet_text_to_fixed((double)({number}), {digits}, status)";
        return TryStoreOwnedCall(index, receiver, call, out reason);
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
            // `Map<K, V>?` narrowed to `Map<K, V>`: held the same way, null or the map, so only null can fail.
            if (source.DynamicTypeName is { Length: > 1 } nullableName && nullableName.EndsWith('?') &&
                CValueModel.TryGetMapLayout(module, nullableName[..^1]) is { } nullableMap &&
                nullableMap.DefinitionName == expectedMap.DefinitionName)
            {
                if (!TryPeek(state, depth - 1, out string? map, out reason))
                    return false;
                EmitNullContractFailure(map!, expectedName);
                return true;
            }
            if (IsDynamicValue(source) && CValueModel.TryGetMapLayout(module, source.DynamicTypeName) is null)
                return null;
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
    /// <summary>
    /// A conversion into or out of the gradual <c>List</c>, or null when neither side is one. A dynamic value
    /// read as a <c>List</c> — a whole program's global — is checked for the kind and the layout, as a map is:
    /// every list of another layout reaches a <c>List</c> slot only through a check or a conversion this
    /// refuses, so the test fails only on a compiler bug (FLET9031). Between this layout and another, a
    /// conversion would make one list two, so it is refused; a literal is built in the layout instead.
    /// </summary>
    private bool? TryConvertBareList(string expression, IlValueType source, IlValueType target,
        out string? converted, out FletCFallbackReason? reason)
    {
        converted = expression;
        reason = null;
        CValueModel.ListElement? to = CValueModel.TryGetListElement(module, target.DynamicTypeName);
        CValueModel.ListElement? from = CValueModel.TryGetListElement(module, source.DynamicTypeName);
        if (!CValueModel.IsBareList(to) && !CValueModel.IsBareList(from))
            return null;
        if (CValueModel.IsBareList(to) && CValueModel.IsBareList(from))
            return true;
        if (CValueModel.IsBareList(to) && from is null && !source.IsNull &&
            CValueModel.TryGetCType(module, source) == "FrogletValue")
        {
            UseList(CValueModel.BareListElement);
            converted = $"froglet_expect_list({expression}, &{CValueModel.BareListElement.DefinitionName}, status)";
            return true;
        }
        if (CValueModel.IsBareList(from) && to is null)
            return null;
        // A list of references (List<StreamCell>, List<Future<Int>>) seen as the gradual List: both hold their
        // elements as dynamic values, one FrogletValue each, so the same cell reads the same through either, and
        // the cell keeps its own definition for whatever reads it dynamically. The gradual view is what the
        // standard library takes its lists of streams and waiters as.
        if (CValueModel.IsBareList(to) && from is { HoldsReferences: true, IsRecord: false })
        {
            UseList(CValueModel.BareListElement);
            return true;
        }
        if (CValueModel.IsBareList(from) && to is { HoldsReferences: true, IsRecord: false })
        {
            UseList(to);
            return true;
        }
        reason = UnsupportedList($"a conversion from '{source.DisplayName}' to '{target.DisplayName}', which would " +
            "read one list as two layouts");
        return false;
    }

    private bool IsCheckedTextConversion(IlValueType source, IlValueType target) =>
        (target.IsString && !source.IsString && !source.IsNull &&
         CValueModel.TryGetCType(module, source) == "FrogletValue") ||
        (CValueModel.IsBareList(CValueModel.TryGetListElement(module, target.DynamicTypeName)) &&
         CValueModel.TryGetListElement(module, source.DynamicTypeName) is null && !source.IsNull &&
         CValueModel.TryGetCType(module, source) == "FrogletValue") ||
        (CValueModel.TryGetMapLayout(module, target.DynamicTypeName) is not null &&
         CValueModel.TryGetMapLayout(module, source.DynamicTypeName) is null && !source.IsNull &&
         CValueModel.TryGetCType(module, source) == "FrogletValue") ||
        IsCheckedCollectionConversion(source, target);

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
        if (TryConvertBareList(expression, source, target, out converted, out reason) is { } list)
            return list;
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
            if (CValueModel.TryGetMapLayout(module, source.DynamicTypeName) is { } sourceMap)
            {
                if (sourceMap.DefinitionName == targetMap.DefinitionName)
                    return true;
                reason = UnsupportedMap($"a conversion from '{source.DisplayName}' to '{target.DisplayName}'");
                return false;
            }
            // A dynamic value read as a map — a global, which a whole program holds as a dynamic value. Every
            // store of a map of another layout into a slot of this type was refused where it was made, so the
            // check, like reading an Int out of a dynamic value, only fails on a compiler bug: FLET9031.
            if (CValueModel.TryGetCType(module, source) == "FrogletValue" && !source.IsNull && !source.IsString)
            {
                UseMap(targetMap);
                converted = $"froglet_expect_map({expression}, &{targetMap.DefinitionName}, status)";
                return true;
            }
            reason = UnsupportedMap($"a conversion from '{source.DisplayName}' to '{target.DisplayName}'");
            return false;
        }

        return TryConvertCollection(expression, source, target, out converted, out reason);
    }
}
