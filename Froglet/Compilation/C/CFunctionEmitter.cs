using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Emits one Froglet function as a C function, from the same typed lowering the IL tier consumes.
/// </summary>
/// <remarks>
/// <para>
/// The bytecode is a stack machine and C is not, so the operand stack becomes ordinary C locals named by
/// depth and type. The typed lowering already states the type of every stack slot at every instruction, which
/// is what makes this possible without the emitter doing its own inference: whatever the IL tier believes
/// about a value, this emitter believes too, and a disagreement between the two backends would be a bug in
/// one emitter rather than a difference of opinion about the program.
/// </para>
/// <para>
/// Control flow is emitted as labels and <c>goto</c>. That reads oddly for hand-written C and is exactly
/// right for generated C: bytecode jumps are absolute instruction indices, so a label per target is a
/// faithful translation, and clang rebuilds the loops from it. Trying to recover structured <c>while</c> and
/// <c>if</c> would mean a control-flow analysis whose bugs would be silent.
/// </para>
/// <para>
/// Failure is propagated the way the virtual machine does, by returning early with a status set, so the two
/// agree on which error a program hits and not merely on whether it fails.
/// </para>
/// </remarks>
internal sealed class CFunctionEmitter(
    BytecodeModule module,
    TypedFunction typed,
    int functionId,
    Func<int, string?> calleeName)
{
    private readonly FletFunction _function = typed.Function;
    private readonly SortedDictionary<string, string> _declarations = new(StringComparer.Ordinal);
    private readonly HashSet<int> _labels = [];
    private readonly StringBuilder _body = new();

    /// <summary>The emitted function's C name.</summary>
    internal string Name { get; } = CTypeNames.FunctionName(typed.Function.Name, functionId);

    /// <summary>Emits the signature, for the forward declarations at the top of the unit.</summary>
    internal bool TryEmitSignature(out string? signature, out FletCFallbackReason? reason)
    {
        signature = null;
        if (!TryGetScalar(typed.ReturnType, "return type", out string? returnType, out reason))
            return false;

        StringBuilder builder = new();
        builder.Append(returnType).Append(' ').Append(Name).Append('(');
        for (int index = 0; index < typed.ParameterTypes.Length; index++)
        {
            if (!TryGetScalar(typed.ParameterTypes[index], $"parameter {index}", out string? parameter, out reason))
                return false;
            builder.Append(parameter).Append(' ').Append(CTypeNames.LocalName(index)).Append(", ");
        }

        signature = builder.Append("FrogletStatus *status)").ToString();
        return true;
    }

    /// <summary>Emits the whole function definition, or says why it cannot be emitted.</summary>
    internal bool TryEmit(out string? definition, out FletCFallbackReason? reason)
    {
        definition = null;
        if (!TryEmitSignature(out string? signature, out reason))
            return false;

        CollectLabels();
        if (!TryEmitBody(out reason))
            return false;

        StringBuilder builder = new();
        builder.Append(signature).AppendLine().AppendLine("{");
        foreach ((string name, string cType) in _declarations)
            builder.Append("    ").Append(cType).Append(' ').Append(name).AppendLine(" = 0;");
        if (_declarations.Count > 0)
            builder.AppendLine();
        builder.Append(_body);

        // A function whose last instruction is a jump leaves no fallthrough, but C still wants a return on
        // every path it can see. Returning the zero of the return type is unreachable by construction.
        if (!typed.ReturnType.IsVoid)
            builder.AppendLine("    return 0;");
        definition = builder.AppendLine("}").ToString();
        return true;
    }

    private void CollectLabels()
    {
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse)
                _labels.Add(instruction.Operand);
        }
    }

    private bool TryEmitBody(out FletCFallbackReason? reason)
    {
        reason = null;
        for (int index = _function.EntryPoint; index < typed.EndPoint; index++)
        {
            FlowState? state = typed.States[index - _function.EntryPoint];
            if (_labels.Contains(index))
                _body.Append('L').Append(index).AppendLine(":;");

            // No state means the lowering proved the instruction unreachable. Emitting it would need a type
            // for its operands that nothing established, so it is left out rather than guessed at.
            if (state is null)
                continue;

            if (!TryEmitInstruction(index, module.Instructions[index], state, out reason))
                return false;
        }

        return true;
    }

    private bool TryEmitInstruction(int index, Instruction instruction, FlowState state,
        out FletCFallbackReason? reason)
    {
        reason = null;
        int depth = state.Stack.Count;
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
                return TryEmitLoadConstant(index, instruction, depth, out reason);

            case OpCode.LoadLocal:
            {
                if (!TryPush(index, depth, out string? target, out reason))
                    return false;
                Assign(target!, CTypeNames.LocalName(instruction.Operand));
                return true;
            }

            case OpCode.StoreLocal:
            {
                if (!TryPeek(state, depth - 1, out string? source, out reason))
                    return false;
                if (!TryGetScalar(typed.LocalTypes[instruction.Operand] ?? state.Stack[depth - 1],
                        $"local {instruction.Operand}", out string? cType, out reason))
                    return false;
                Declare(CTypeNames.LocalName(instruction.Operand), cType!);
                Assign(CTypeNames.LocalName(instruction.Operand), source!);
                return true;
            }

            // For a scalar there is nothing to copy: the value is the bits, and an assignment already made a
            // copy of them. The opcode exists for the dynamic path, where a struct may be shared.
            case OpCode.CopyValue:
                return true;

            case OpCode.CheckType:
                return TryEmitTypeCheck(instruction, state, depth, out reason);

            case OpCode.Duplicate:
            {
                if (!TryPeek(state, depth - 1, out string? source, out reason))
                    return false;
                if (!TryPush(index, depth, out string? target, out reason))
                    return false;
                Assign(target!, source!);
                return true;
            }

            // The value stays in its C local and the stack depth is what the next instruction's state says,
            // so dropping it costs nothing and needs no code.
            case OpCode.Pop:
                return true;

            case OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder:
                return TryEmitArithmetic(index, instruction, state, depth, out reason);

            case OpCode.Negate:
                return TryEmitNegate(index, state, depth, out reason);

            case OpCode.Not:
            {
                if (!TryPeek(state, depth - 1, out string? source, out reason))
                    return false;
                if (!TryPush(index, depth - 1, out string? target, out reason))
                    return false;
                Assign(target!, $"!{source}");
                return true;
            }

            case OpCode.Equal or OpCode.NotEqual or OpCode.Less or OpCode.LessOrEqual
                or OpCode.Greater or OpCode.GreaterOrEqual:
                return TryEmitComparison(index, instruction, state, depth, out reason);

            case OpCode.Jump:
                _body.Append("    goto L").Append(instruction.Operand).AppendLine(";");
                return true;

            case OpCode.JumpIfFalse:
            {
                if (!TryPeek(state, depth - 1, out string? condition, out reason))
                    return false;
                if (!state.Stack[depth - 1].IsBoolean)
                {
                    reason = FletCFallbackReason.UnsupportedType(
                        state.Stack[depth - 1].DisplayName, "branch condition");
                    return false;
                }
                _body.Append("    if (!").Append(condition).Append(") goto L")
                    .Append(instruction.Operand).AppendLine(";");
                return true;
            }

            case OpCode.CallFlet:
                return TryEmitCall(index, instruction, state, depth, out reason);

            case OpCode.Return:
            {
                if (typed.ReturnType.IsVoid)
                {
                    _body.AppendLine("    return;");
                    return true;
                }
                if (!TryPeek(state, depth - 1, out string? result, out reason))
                    return false;
                _body.Append("    return ").Append(result).AppendLine(";");
                return true;
            }

            default:
                reason = FletCFallbackReason.UnsupportedOpCode(instruction.OpCode);
                return false;
        }
    }

    /// <summary>
    /// A type check whose contract the static type already proves. The typed IL tier treats this opcode as a
    /// conversion in that case rather than a test, because a value with a concrete type cannot fail it, and
    /// the C backend has to make the same judgement or the two would disagree about which programs run.
    /// </summary>
    private bool TryEmitTypeCheck(Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        string expectedName = module.Constants[instruction.Operand].AsString();

        // A record contract is nominal and no scalar can satisfy it, so a value reaching here with a scalar
        // type would be refused by the virtual machine. Leave it to the interpreter rather than decide.
        if (state.Stack[depth - 1].IsDynamic ||
            TypedBytecodeLowerer.ContainsRecordRuntimeType(module, expectedName))
        {
            reason = FletCFallbackReason.UnsupportedType(expectedName, "runtime type check");
            return false;
        }

        if (!TypedBytecodeLowerer.TryMapType(expectedName, out IlValueType expected))
        {
            reason = FletCFallbackReason.UnsupportedType(expectedName, "type check target");
            return false;
        }

        if (!TryGetScalar(state.Stack[depth - 1], "type check source", out string? sourceType, out reason))
            return false;
        if (expected.IsVoid)
        {
            reason = FletCFallbackReason.UnsupportedType(expectedName, "type check target");
            return false;
        }
        if (!TryGetScalar(expected, "type check target", out string? targetType, out reason))
            return false;

        if (string.Equals(sourceType, targetType, StringComparison.Ordinal))
            return true;

        // A conversion between two different widths is where the two backends could quietly part company:
        // Froglet may check the range, C's cast never does. Refused until that rule is pinned by a
        // differential test rather than assumed.
        reason = new FletCFallbackReason(
            "FLETC1508",
            $"The C backend does not emit the numeric conversion from '{state.Stack[depth - 1].DisplayName}' " +
            $"to '{expectedName}' yet; a C cast does not check a range and the virtual machine may.");
        return false;
    }

    private bool TryEmitLoadConstant(int index, Instruction instruction, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryPush(index, depth, out string? target, out reason))
            return false;
        FletValue constant = module.Constants[instruction.Operand];
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (!TryRenderLiteral(constant, pushed, out string? literal))
        {
            reason = FletCFallbackReason.UnsupportedType(
                pushed.DisplayName, $"constant of kind {constant.Kind}");
            return false;
        }

        Assign(target!, literal!);
        return true;
    }

    private bool TryEmitArithmetic(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryPeek(state, depth - 2, out string? left, out reason) ||
            !TryPeek(state, depth - 1, out string? right, out reason))
            return false;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (CTypeNames.TryGetHelperSuffix(pushed) is not { } suffix)
        {
            reason = FletCFallbackReason.UnsupportedType(pushed.DisplayName, "arithmetic result");
            return false;
        }
        if (!TryPush(index, depth - 2, out string? target, out reason))
            return false;

        string helper = instruction.OpCode switch
        {
            OpCode.Add => "add",
            OpCode.Subtract => "sub",
            OpCode.Multiply => "mul",
            OpCode.Divide => "div",
            _ => "rem"
        };

        // Floating point addition, subtraction and multiplication cannot fail, so they are emitted as plain
        // operators; division and remainder are errors on zero in Froglet rather than infinities, which is
        // why those two go through the runtime on every type.
        if (pushed.NumericType is { IsFloatingPoint: true } && instruction.OpCode is
                OpCode.Add or OpCode.Subtract or OpCode.Multiply)
        {
            string @operator = instruction.OpCode switch
            {
                OpCode.Add => "+",
                OpCode.Subtract => "-",
                _ => "*"
            };
            Assign(target!, $"{left} {@operator} {right}");
            return true;
        }

        Assign(target!, $"froglet_{helper}_{suffix}({left}, {right}, status)");
        EmitStatusCheck();
        return true;
    }

    private bool TryEmitNegate(int index, FlowState state, int depth, out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryPeek(state, depth - 1, out string? source, out reason))
            return false;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (CTypeNames.TryGetHelperSuffix(pushed) is not { } suffix)
        {
            reason = FletCFallbackReason.UnsupportedType(pushed.DisplayName, "negation");
            return false;
        }
        if (!TryPush(index, depth - 1, out string? target, out reason))
            return false;

        if (pushed.NumericType is { IsFloatingPoint: true })
        {
            Assign(target!, $"-{source}");
            return true;
        }

        Assign(target!, $"froglet_neg_{suffix}({source}, status)");
        EmitStatusCheck();
        return true;
    }

    private bool TryEmitComparison(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (!TryPeek(state, depth - 2, out string? left, out reason) ||
            !TryPeek(state, depth - 1, out string? right, out reason))
            return false;
        IlValueType operandType = state.Stack[depth - 1];
        if (!TryPush(index, depth - 2, out string? target, out reason))
            return false;

        // Float equality follows .NET's double.Equals, under which NaN equals NaN. Emitting `==` here would
        // be a silent disagreement with the virtual machine on exactly one input, which is the worst kind.
        if (instruction.OpCode is OpCode.Equal or OpCode.NotEqual &&
            operandType.NumericType is { IsFloatingPoint: true } &&
            CTypeNames.TryGetHelperSuffix(operandType) is { } suffix)
        {
            string call = $"froglet_eq_{suffix}({left}, {right})";
            Assign(target!, instruction.OpCode == OpCode.Equal ? call : $"!{call}");
            return true;
        }

        if (!operandType.IsBoolean && operandType.NumericType is null)
        {
            reason = FletCFallbackReason.UnsupportedType(operandType.DisplayName, "comparison operand");
            return false;
        }

        string @operator = instruction.OpCode switch
        {
            OpCode.Equal => "==",
            OpCode.NotEqual => "!=",
            OpCode.Less => "<",
            OpCode.LessOrEqual => "<=",
            OpCode.Greater => ">",
            _ => ">="
        };
        Assign(target!, $"{left} {@operator} {right}");
        return true;
    }

    private bool TryEmitCall(int index, Instruction instruction, FlowState state, int depth,
        out FletCFallbackReason? reason)
    {
        reason = null;
        if (calleeName(instruction.Operand) is not { } callee)
        {
            reason = new FletCFallbackReason(
                "FLETC1505",
                $"'{_function.Name}' calls a function the C backend could not emit, so it cannot be emitted " +
                "either; a call into the interpreter would need both to agree on every live value.");
            return false;
        }

        FletFunction target = module.Functions[instruction.Operand];
        int argumentCount = target.ParameterCount;
        StringBuilder call = new(callee);
        call.Append('(');
        for (int argument = 0; argument < argumentCount; argument++)
        {
            if (!TryPeek(state, depth - argumentCount + argument, out string? value, out reason))
                return false;
            call.Append(value).Append(", ");
        }
        call.Append("status)");

        bool returnsValue = typed.States[index + 1 - _function.EntryPoint] is { } next &&
            next.Stack.Count > depth - argumentCount;
        if (!returnsValue)
        {
            _body.Append("    (void)").Append(call).AppendLine(";");
            EmitStatusCheck();
            return true;
        }

        if (!TryPush(index, depth - argumentCount, out string? result, out reason))
            return false;
        Assign(result!, call.ToString());
        EmitStatusCheck();
        return true;
    }

    // A failure is returned, not thrown, so every call that can fail is followed by the same two lines the
    // virtual machine's `if (error is not null) return error;` amounts to.
    private void EmitStatusCheck()
    {
        _body.Append("    if (status->code != NULL) return")
            .Append(typed.ReturnType.IsVoid ? string.Empty : " 0")
            .AppendLine(";");
    }

    private void Assign(string target, string expression) =>
        _body.Append("    ").Append(target).Append(" = ").Append(expression).AppendLine(";");

    private void Declare(string name, string cType) => _declarations[name] = cType;

    private bool TryPush(int index, int depth, out string? name, out FletCFallbackReason? reason)
    {
        name = null;
        if (!TryGetPushedType(index, out IlValueType pushed, out reason))
            return false;
        if (!TryGetScalar(pushed, $"stack slot {depth}", out string? cType, out reason))
            return false;

        name = CTypeNames.StackName(depth, cType!);
        Declare(name, cType!);
        return true;
    }

    private bool TryPeek(FlowState state, int depth, out string? name, out FletCFallbackReason? reason)
    {
        name = null;
        reason = null;
        if (depth < 0 || depth >= state.Stack.Count)
        {
            reason = FletCFallbackReason.UnexpectedStack(
                $"depth {depth} is outside a stack of {state.Stack.Count}");
            return false;
        }
        if (!TryGetScalar(state.Stack[depth], $"stack slot {depth}", out string? cType, out reason))
            return false;

        name = CTypeNames.StackName(depth, cType!);
        Declare(name, cType!);
        return true;
    }

    /// <summary>
    /// The type an instruction leaves on top of the stack, read from the next instruction's state rather
    /// than inferred here. The lowering is the authority on that, and duplicating its inference in the
    /// emitter is how two backends come to disagree.
    /// </summary>
    private bool TryGetPushedType(int index, out IlValueType pushed, out FletCFallbackReason? reason)
    {
        pushed = default;
        reason = null;
        int next = index + 1 - _function.EntryPoint;
        if (next < 0 || next >= typed.States.Length || typed.States[next] is not { } state ||
            state.Stack.Count == 0)
        {
            reason = FletCFallbackReason.UnexpectedStack(
                $"instruction {index} pushes a value no later state names");
            return false;
        }

        pushed = state.Stack[^1];
        return true;
    }

    private static bool TryGetScalar(IlValueType type, string where, out string? cType,
        out FletCFallbackReason? reason)
    {
        cType = CTypeNames.TryGetScalarType(type);
        reason = cType is null ? FletCFallbackReason.UnsupportedType(type.DisplayName, where) : null;
        return cType is not null;
    }

    private static bool TryRenderLiteral(FletValue constant, IlValueType pushed, out string? literal)
    {
        literal = null;
        switch (constant.Kind)
        {
            case FletValueKind.Bool:
                literal = constant.AsBoolean() ? "true" : "false";
                return true;

            case FletValueKind.Integer when pushed.NumericType is { IsInteger: true }:
            {
                long value = constant.AsInteger();
                // The most negative literal cannot be written in C: it parses as unary minus applied to a
                // value one past the maximum. The macro is the only portable spelling.
                literal = value == long.MinValue
                    ? "INT64_MIN"
                    : value.ToString(CultureInfo.InvariantCulture) + (pushed.NumericType.IsSigned
                        ? "LL"
                        : "ULL");
                return true;
            }

            case FletValueKind.Float when pushed.NumericType is { IsFloatingPoint: true }:
            {
                double value = constant.AsFloat();
                string suffix = pushed.NumericType.BitWidth == 32 ? "f" : string.Empty;
                literal = double.IsNaN(value)
                    ? $"((double)NAN){suffix}"
                    : double.IsPositiveInfinity(value)
                        ? "INFINITY"
                        : double.IsNegativeInfinity(value)
                            ? "-INFINITY"
                            : value.ToString("R", CultureInfo.InvariantCulture) + suffix;
                if (literal.IndexOfAny(['.', 'e', 'E', 'N', 'I']) < 0)
                    literal += ".0" + suffix;
                return true;
            }

            default:
                return false;
        }
    }
}
