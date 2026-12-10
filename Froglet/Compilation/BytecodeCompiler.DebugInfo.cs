using Froglet.Bytecode;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

// Debug information: statement starts, named locals and captured names. Recording it changes no instruction,
// so the virtual machine and the IL and C backends run exactly the bytecode they ran before.
internal sealed partial class BytecodeCompiler
{
    private readonly List<FletSequencePoint> _sequencePoints = [];
    private readonly List<PendingDebugLocal> _debugLocals = [];
    private readonly List<FletValuePoint> _expressionValuePoints = [];

    /// <summary>Statements a user can stop on. Declarations run no code of their own at that point.</summary>
    private static bool IsSequencePointStatement(StatementSyntax statement) => statement is
        VariableDeclarationSyntax or
        IfStatementSyntax or
        MatchStatementSyntax or
        WhileStatementSyntax or
        ForStatementSyntax or
        BreakStatementSyntax or
        ContinueStatementSyntax or
        UsingStatementSyntax or
        ThrowStatementSyntax or
        ReturnStatementSyntax or
        EmitStatementSyntax or
        ExpressionStatementSyntax;

    /// <summary>Records that the next emitted instruction starts the statement at <paramref name="span"/>.</summary>
    private void MarkSequencePoint(TextSpan span)
    {
        if (_syntheticSpan is not null)
            return;
        SourceText text = _currentModule.Source.SyntaxTree.Text;
        TextPosition position = text.GetPosition(Math.Clamp(span.Start, 0, text.Length));
        FletSequencePoint point = new(
            _instructions.Count,
            _currentModule.Source.SourceIndex,
            position.Line,
            position.Column);

        // A statement that emitted nothing (a defer, a declaration-only line) leaves its index to the statement
        // that follows: that one owns the instruction.
        if (_sequencePoints.Count > 0 && _sequencePoints[^1].Instruction == point.Instruction)
            _sequencePoints[^1] = point;
        else
            _sequencePoints.Add(point);
    }

    /// <summary>
    /// Records where an expression statement's value can be read: on top of the stack before the Pop about to be
    /// emitted, and, when the statement is a call with one argument, before that call (what <c>print(x)</c> is
    /// about is <c>x</c>, since print returns nothing).
    /// </summary>
    private void MarkExpressionValuePoints(ExpressionStatementSyntax statement)
    {
        SourceText text = _currentModule.Source.SyntaxTree.Text;
        int line = text.GetPosition(Math.Clamp(statement.Span.Start, 0, text.Length)).Line;
        int sourceIndex = _currentModule.Source.SourceIndex;
        int result = _instructions.Count;
        _expressionValuePoints.Add(new FletValuePoint(result, sourceIndex, line, null, FletValuePointKind.Result));
        if (statement.Expression is CallExpressionSyntax { Arguments.Count: 1 } && result > 0 &&
            _instructions[result - 1].OpCode is OpCode.CallFlet or OpCode.CallNative or OpCode.CallExtern or
                OpCode.CallObjectMethod or OpCode.CallNativeMethod)
        {
            _expressionValuePoints.Add(new FletValuePoint(
                result - 1, sourceIndex, line, null, FletValuePointKind.Argument, result));
        }
    }

    /// <summary>Closes the innermost scope, remembering where its named variables stop being visible.</summary>
    private void PopScope()
    {
        Dictionary<string, VariableSymbol> scope = _scopes[^1];
        _scopes.RemoveAt(_scopes.Count - 1);
        if (ReferenceEquals(scope, _currentModule.GlobalScope))
            return;

        int end = _instructions.Count;
        foreach ((string name, VariableSymbol symbol) in scope)
        {
            if (symbol.Storage == VariableStorage.Local)
            {
                if (_currentFunction is null ||
                    symbol.Owner is not null && !ReferenceEquals(symbol.Owner, _currentFunction))
                    continue;

                int parameterCount = _currentFunction.Parameters.Count +
                    (_currentFunction.DeclaringClass is not null && !_currentFunction.IsStatic ? 1 : 0);
                _debugLocals.Add(new PendingDebugLocal(
                    _currentFunction.Id,
                    name,
                    symbol.Slot,
                    IsGlobalSlot: false,
                    symbol.TypeName ?? symbol.InferredTypeName,
                    IsParameter: symbol.Slot < parameterCount,
                    end));
            }
            else if (symbol.Storage == VariableStorage.Global && _currentFunction is null &&
                     (uint)symbol.Slot < (uint)_globalNames.Count && _globalNames[symbol.Slot].StartsWith('$'))
            {
                // A block-scoped variable of module code lives in a hidden global slot ("$local:…", "$for:…").
                // A top-level variable is a real global: the debugger lists it with the globals instead.
                _debugLocals.Add(new PendingDebugLocal(
                    FletDebugInfo.ModuleInitializer,
                    name,
                    symbol.Slot,
                    IsGlobalSlot: true,
                    symbol.TypeName ?? symbol.InferredTypeName,
                    IsParameter: false,
                    end));
            }
        }
    }

    private FletDebugInfo BuildDebugInfo(FletFunction[] functions)
    {
        List<FletLocalVariableInfo> moduleLocals = [];
        List<FletLocalVariableInfo>[] functionLocals = new List<FletLocalVariableInfo>[functions.Length];
        for (int index = 0; index < functionLocals.Length; index++)
            functionLocals[index] = [];

        // A refined binding ("if (x != null)") re-declares the same slot in a narrower scope: one variable, so the
        // entries merge, keeping the widest scope and the type that scope declared.
        foreach (IGrouping<(int FunctionId, int Slot, bool IsGlobalSlot), PendingDebugLocal> group in _debugLocals
                     .GroupBy(local => (local.FunctionId, local.Slot, local.IsGlobalSlot)))
        {
            PendingDebugLocal widest = group.MaxBy(local => local.EndInstruction)!;
            int functionStart = group.Key.FunctionId == FletDebugInfo.ModuleInitializer
                ? 0
                : functions[group.Key.FunctionId].EntryPoint;
            int start = widest.IsParameter
                ? functionStart
                : FindFirstStore(group.Key.Slot, group.Key.IsGlobalSlot, functionStart, widest.EndInstruction);
            FletLocalVariableInfo info = new(
                widest.Name,
                widest.Slot,
                widest.IsGlobalSlot,
                widest.TypeName,
                widest.IsParameter,
                start,
                widest.EndInstruction);
            if (group.Key.FunctionId == FletDebugInfo.ModuleInitializer)
                moduleLocals.Add(info);
            else
                functionLocals[group.Key.FunctionId].Add(info);
        }

        moduleLocals.Sort(CompareLocals);
        foreach (List<FletLocalVariableInfo> locals in functionLocals)
            locals.Sort(CompareLocals);

        IReadOnlyList<string?>[] upvalueNames = _functionBuilders
            .Select(builder => (IReadOnlyList<string?>)Enumerable.Range(0, builder.Captures.Count)
                .Select(index => builder.CaptureNames.GetValueOrDefault(index))
                .ToArray())
            .ToArray();

        string?[] globalTypeNames = new string?[_globalNames.Count];
        foreach (ModuleState state in _modules.Values)
        {
            foreach (VariableSymbol symbol in state.GlobalScope.Values)
            {
                if (symbol.Storage == VariableStorage.Global && (uint)symbol.Slot < (uint)globalTypeNames.Length)
                    globalTypeNames[symbol.Slot] ??= symbol.TypeName ?? symbol.InferredTypeName;
            }
        }

        int moduleEnd = functions.Length == 0 ? _instructions.Count : functions.Min(function => function.EntryPoint);
        int[] globalDeclarations = new int[_globalNames.Count];
        for (int index = moduleEnd - 1; index >= 0; index--)
        {
            Instruction instruction = _instructions[index];
            if (instruction.OpCode == OpCode.StoreGlobal && (uint)instruction.Operand < (uint)globalDeclarations.Length)
                globalDeclarations[instruction.Operand] = index + 1;
        }

        return new FletDebugInfo(
            _sequencePoints.ToArray(),
            moduleLocals,
            functionLocals.Select(locals => (IReadOnlyList<FletLocalVariableInfo>)locals).ToArray(),
            upvalueNames,
            _instructions.Count,
            globalTypeNames,
            globalDeclarations,
            BuildValuePoints(functions, moduleLocals, functionLocals, upvalueNames));
    }

    /// <summary>
    /// Every store into a variable the source named (a local, a module variable, a captured one), with the line of
    /// the statement that makes it, then the points expression statements recorded. A name the compiler made up
    /// ("$for:…") is left out.
    /// </summary>
    private FletValuePoint[] BuildValuePoints(
        IReadOnlyList<FletFunction> functions,
        List<FletLocalVariableInfo> moduleLocals,
        List<FletLocalVariableInfo>[] functionLocals,
        IReadOnlyList<string?>[] upvalueNames)
    {
        FletSequencePoint[] statements = [.. _sequencePoints.OrderBy(point => point.Instruction)];
        int[] entries = functions.Select(function => function.EntryPoint).ToArray();
        List<FletValuePoint> points = [];
        for (int index = 0; index < _instructions.Count; index++)
        {
            Instruction instruction = _instructions[index];
            string? name = instruction.OpCode switch
            {
                OpCode.StoreLocal => LocalName(index, instruction.Operand, isGlobalSlot: false),
                OpCode.StoreGlobal => LocalName(index, instruction.Operand, isGlobalSlot: true) ??
                    ((uint)instruction.Operand < (uint)_globalNames.Count ? _globalNames[instruction.Operand] : null),
                OpCode.StoreUpvalue => UpvalueName(index, instruction.Operand),
                _ => null
            };
            if (name is null || name.Length == 0 || name.StartsWith('$') || name.Contains('.') ||
                !TryEnclosingStatement(statements, index, out FletSequencePoint statement))
                continue;
            points.Add(new FletValuePoint(index, statement.SourceIndex, statement.Line, name, FletValuePointKind.Assignment));
        }
        points.AddRange(_expressionValuePoints);
        return [.. points];

        // A store before the instruction at which the variable starts to hold its value is its first one.
        string? LocalName(int instruction, int slot, bool isGlobalSlot)
        {
            FletLocalVariableInfo? best = null;
            int bestEntry = int.MinValue;
            Consider(moduleLocals, 0);
            for (int function = 0; function < functionLocals.Length; function++)
                Consider(functionLocals[function], entries[function]);
            return best?.Name;

            void Consider(List<FletLocalVariableInfo> locals, int entry)
            {
                if (entry > instruction || entry < bestEntry)
                    return;
                foreach (FletLocalVariableInfo local in locals)
                {
                    if (local.Slot == slot && local.IsGlobalSlot == isGlobalSlot &&
                        instruction + 1 >= local.StartInstruction && instruction < local.EndInstruction)
                    {
                        best = local;
                        bestEntry = entry;
                        return;
                    }
                }
            }
        }

        string? UpvalueName(int instruction, int index)
        {
            int function = -1;
            for (int candidate = 0; candidate < entries.Length; candidate++)
            {
                if (entries[candidate] <= instruction && (function < 0 || entries[candidate] > entries[function]))
                    function = candidate;
            }
            return function >= 0 && (uint)index < (uint)upvalueNames[function].Count ? upvalueNames[function][index] : null;
        }
    }

    private static bool TryEnclosingStatement(FletSequencePoint[] statements, int instruction, out FletSequencePoint point)
    {
        int low = 0, high = statements.Length - 1, found = -1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            if (statements[middle].Instruction <= instruction)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }
        point = found >= 0 ? statements[found] : default;
        return found >= 0;
    }

    // Slots are never reused within a function, so the first store to a slot is its declaration (or, for a loop
    // variable, its first iteration): the variable holds a value from the instruction after it.
    private int FindFirstStore(int slot, bool isGlobalSlot, int start, int end)
    {
        OpCode store = isGlobalSlot ? OpCode.StoreGlobal : OpCode.StoreLocal;
        for (int index = start; index < end && index < _instructions.Count; index++)
        {
            Instruction instruction = _instructions[index];
            if (instruction.OpCode == store && instruction.Operand == slot)
                return index + 1;
        }

        return start;
    }

    private static int CompareLocals(FletLocalVariableInfo left, FletLocalVariableInfo right)
    {
        if (left.IsParameter != right.IsParameter)
            return left.IsParameter ? -1 : 1;
        int byStart = left.StartInstruction.CompareTo(right.StartInstruction);
        return byStart != 0 ? byStart : left.Slot.CompareTo(right.Slot);
    }

    private readonly record struct PendingDebugLocal(
        int FunctionId,
        string Name,
        int Slot,
        bool IsGlobalSlot,
        string? TypeName,
        bool IsParameter,
        int EndInstruction);
}
