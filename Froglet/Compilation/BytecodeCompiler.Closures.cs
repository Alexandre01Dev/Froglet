using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private readonly List<(int Instruction, FunctionBuilder? Owner, int Slot)> _loopCellPatches = [];
    private readonly HashSet<int> _loopGlobalSlots = [];
    private readonly HashSet<int> _capturedGlobalSlots = [];

    // parameterTypeNames types parameters the lambda left unannotated, where the context fixes them: the
    // callback of a Future's then, the continuation of an await (BytecodeCompiler.Futures.cs).
    private void CompileAnonymousFunction(
        AnonymousFunctionExpressionSyntax syntax,
        IReadOnlyList<string?>? parameterTypeNames = null)
    {
        BlockStatementSyntax body = syntax.Body ?? MakeExpressionBody(syntax.ExpressionBody!);
        FunctionBuilder builder = CreateClosureBuilder($"$lambda:{_functionBuilders.Count}", syntax.Parameters,
            syntax.ReturnType, body, parameterTypeNames, syntax.IsAsync);
        _lambdaBuilders[syntax] = builder;
        Emit(OpCode.MakeClosure, builder.Id, syntax.Span);
    }

    private void CompileLocalFunction(FunctionDeclarationSyntax syntax)
    {
        if (syntax.IsExtern)
        {
            Report("FLET1854",
                $"Extern function '{syntax.Identifier.Text}' must be declared at module scope, not inside a " +
                "function or block.",
                syntax.Span);
            return;
        }
        if (!syntax.HasBody)
        {
            Report("FLET1417", $"Function '{syntax.Identifier.Text}' requires a body.", syntax.Span);
            return;
        }
        string name = syntax.Identifier.Text;
        RejectTypeParameterList(syntax.TypeParameters, $"Local function '{name}'");
        if (_scopes[^1].ContainsKey(name))
        {
            Report("FLET1201", $"Variable '{name}' is already declared.", syntax.Identifier.Span);
            return;
        }
        VariableSymbol binding = AllocateTemporary("local-function", null) with { IsReadOnly = true };
        _scopes[^1].Add(name, binding);
        FunctionBuilder builder = CreateClosureBuilder($"$local:{_functionBuilders.Count}:{name}", syntax.Parameters,
            syntax.ReturnType, syntax.Body!, declaredAsync: syntax.IsAsync);
        ReserveFreshLoopCell(binding, syntax.Span, includeGlobal: _loopContexts.Count > 0);
        Emit(OpCode.MakeClosure, builder.Id, syntax.Span);
        EmitStore(binding, syntax.Span);
    }

    private FunctionBuilder CreateClosureBuilder(string name, IReadOnlyList<ParameterSyntax> parameters,
        TypeReferenceSyntax? returnType, BlockStatementSyntax body,
        IReadOnlyList<string?>? parameterTypeNames = null, bool declaredAsync = false)
    {
        ValidateParameters(parameters);
        ValidateParameterDefaults(parameters, allowDefaults: false);
        ValidateTypeReference(returnType);
        (returnType, BlockStatementSyntax? asyncBody) =
            PrepareFunctionSignature(declaredAsync, returnType, body, name, body.Span);
        body = asyncBody!;
        FunctionBuilder builder = new(_functionBuilders.Count, name, parameters, body, _currentModule, returnType,
            parameterTypeNames: parameterTypeNames is null
                ? null
                : parameters.Select((parameter, index) =>
                    parameter.Type?.Name ?? (index < parameterTypeNames.Count ? parameterTypeNames[index] : null))
                    .ToArray())
        {
            Parent = _currentFunction,
            EnclosingScopes = SnapshotEnclosingScopes()
        };
        _functionBuilders.Add(builder);
        return builder;
    }

    private List<Dictionary<string, VariableSymbol>> SnapshotEnclosingScopes()
    {
        List<Dictionary<string, VariableSymbol>> scopes = [];
        foreach (Dictionary<string, VariableSymbol> scope in _scopes.Skip(1))
        {
            Dictionary<string, VariableSymbol> snapshot = new(StringComparer.Ordinal);
            foreach ((string name, VariableSymbol symbol) in scope)
            {
                snapshot.Add(name, symbol.Storage == VariableStorage.Local && symbol.Owner is null
                    ? symbol with { Owner = _currentFunction }
                    : symbol);
            }
            scopes.Add(snapshot);
        }
        return scopes;
    }

    private VariableSymbol CaptureVariable(FunctionBuilder function, VariableSymbol symbol, string? name = null)
    {
        FunctionBuilder owner = symbol.Owner!;
        (int FunctionId, int Slot) key = (owner.Id, symbol.Slot);
        if (!function.CaptureSlots.TryGetValue(key, out int index))
        {
            if (symbol.IsReference)
                Report("FLET1287", "A ref alias or ref parameter cannot be captured by a closure.", function.Body.Span);
            FunctionBuilder parent = function.Parent ?? throw new InvalidOperationException("Missing closure parent.");
            FletCapture capture;
            if (ReferenceEquals(parent, owner))
            {
                owner.CapturedLocals.Add(symbol.Slot);
                if (owner.DeclaredLocalTypes.TryGetValue(symbol.Slot, out string? cellType))
                    owner.CellTypeNames[symbol.Slot] = cellType;
                capture = new FletCapture(FletCaptureSource.Local, symbol.Slot);
            }
            else
            {
                VariableSymbol parentCapture = CaptureVariable(parent, symbol, name);
                capture = new FletCapture(FletCaptureSource.Upvalue, parentCapture.Slot);
            }
            index = function.Captures.Count;
            function.Captures.Add(capture);
            function.CaptureSlots.Add(key, index);
            function.CapturedSymbols[index] = symbol;
            if (owner.DeclaredLocalTypes.TryGetValue(symbol.Slot, out string? captureType))
                function.CaptureTypeNames[index] = captureType;
            if (name is not null)
                function.CaptureNames[index] = name;
        }
        return symbol with { Slot = index, Storage = VariableStorage.Upvalue, Owner = function };
    }

    private static BlockStatementSyntax MakeExpressionBody(ExpressionSyntax expression)
    {
        SyntaxToken open = new(SyntaxKind.OpenBraceToken, expression.Span.Start, string.Empty);
        SyntaxToken keyword = new(SyntaxKind.ReturnKeyword, expression.Span.Start, string.Empty);
        SyntaxToken close = new(SyntaxKind.CloseBraceToken, expression.Span.End, string.Empty);
        return new BlockStatementSyntax(open, [new ReturnStatementSyntax(keyword, expression)], close);
    }

    private void CompileCallValue(CallExpressionSyntax call)
    {
        call = RejectNamedArguments(call, "function values require positional arguments.");
        ValidateReferenceArgumentAliasing(call);
        bool typed = FletTypeFacts.TryGetFunctionType(InferExpressionType(call.Target), out string[] types, out _);
        if (typed && types.Length != call.Arguments.Count)
            Report("FLET1205", $"Function value expects {types.Length} argument(s), but received " +
                $"{call.Arguments.Count}.", call.Span);
        CompileExpression(call.Target);
        for (int index = 0; index < call.Arguments.Count; index++)
        {
            ExpressionSyntax argument = call.Arguments[index];
            if (typed && index < types.Length)
                ValidateTypeCompatibility(InferExpressionType(argument), types[index], "parameter", $"{index + 1}",
                    argument.Span);
            if (argument is ReferenceExpressionSyntax reference && !typed)
                CompileReferenceTarget(reference.Target);
            else
                CompileValueArgument(argument, typed && index < types.Length ? types[index] : null);
        }
        _instructions.Add(new Instruction(OpCode.CallValue, 0, call.Arguments.Count, call.Span,
            _currentModule.Source.SourceIndex));
    }

    private string InferFunctionType(
        IReadOnlyList<ParameterSyntax> parameters,
        TypeReferenceSyntax? result,
        ModuleState? declaringModule = null)
    {
        if (result is null || parameters.Any(parameter => parameter.Type is null || parameter.IsReference))
            return FletTypeFacts.Any;
        ModuleState module = declaringModule ?? _currentModule;
        string[] parameterTypes = parameters.Select(parameter =>
            ResolveVisibleTypeName(module, parameter.Type!.Name)).ToArray();
        string returnType = ResolveVisibleTypeName(module, result.Name);
        return FletTypeFacts.MakeFunctionType(parameterTypes, returnType);
    }

    private bool TryInferFunctionValueCall(CallExpressionSyntax call, out string result)
    {
        result = FletTypeFacts.Any;
        if (call.Target is NameExpressionSyntax name && !TryLookupVariable(name.IdentifierToken.Text, out _))
            return false;
        if (call.Target is MemberAccessExpressionSyntax member &&
            TryGetQualifiedModuleMemberName(member, out string? qualifiedName) &&
            TryResolveFunction(qualifiedName, out FunctionBuilder? function) && function is not null &&
            IsGenericFunction(function))
        {
            result = InferFletCallReturnType(call, function);
            return true;
        }
        return FletTypeFacts.TryGetFunctionType(InferExpressionType(call.Target), out _, out result);
    }

    private void ReserveFreshLoopCell(VariableSymbol symbol, TextSpan span, bool includeGlobal = false)
    {
        if (_currentFunction is not null && !_currentFunction.MayCreateClosures)
            return;
        if (_currentFunction is null && (!includeGlobal || symbol.Storage != VariableStorage.Global))
            return;
        if (_currentFunction is null)
            _loopGlobalSlots.Add(symbol.Slot);
        int index = _instructions.Count;
        Emit(OpCode.Jump, index + 1, span);
        _loopCellPatches.Add((index, _currentFunction, symbol.Slot));
    }

    private VariableSymbol CaptureGlobalVariable(FunctionBuilder function, VariableSymbol symbol, string? name = null)
    {
        (int FunctionId, int Slot) key = (-1, symbol.Slot);
        if (!function.CaptureSlots.TryGetValue(key, out int index))
        {
            FletCapture capture;
            if (function.Parent is null)
            {
                _capturedGlobalSlots.Add(symbol.Slot);
                capture = new FletCapture(FletCaptureSource.Global, symbol.Slot);
            }
            else
            {
                VariableSymbol parentCapture = CaptureGlobalVariable(function.Parent, symbol, name);
                capture = new FletCapture(FletCaptureSource.Upvalue, parentCapture.Slot);
            }
            index = function.Captures.Count;
            function.Captures.Add(capture);
            function.CaptureSlots.Add(key, index);
            function.CapturedSymbols[index] = symbol;
            if (name is not null)
                function.CaptureNames[index] = name;
        }
        return symbol with { Slot = index, Storage = VariableStorage.Upvalue, Owner = function };
    }

    // Dynamic calls cannot be proven real-time safe. Walk reachable bytecode so helpers cannot bypass the policy.
    private void ValidateRealTimeClosureBytecode()
    {
        HashSet<int> visited = [];
        Stack<FunctionBuilder> pending = new(_eventBuilders.Where(function => function.IsRealTime));
        ModuleState previousModule = _currentModule;
        while (pending.Count > 0)
        {
            FunctionBuilder function = pending.Pop();
            if (!visited.Add(function.Id))
                continue;
            SetCurrentModule(function.Module);
            int end = function.Id + 1 < _functionBuilders.Count
                ? _functionBuilders[function.Id + 1].EntryPoint : _instructions.Count;
            for (int index = function.EntryPoint; index < end; index++)
            {
                Instruction instruction = _instructions[index];
                if (instruction.OpCode is OpCode.MakeClosure or OpCode.CallValue)
                    Report("FLET5004", "Function values cannot be created or called in a real-time callback.",
                        instruction.Span);
                else if (instruction.OpCode == OpCode.CallFlet &&
                    (uint)instruction.Operand < (uint)_functionBuilders.Count)
                    pending.Push(_functionBuilders[instruction.Operand]);
                else if (instruction.OpCode == OpCode.CallObjectMethod)
                {
                    foreach (FunctionBuilder method in _functionBuilders.Where(candidate => candidate.DeclaringClass is not null))
                        pending.Push(method);
                }
            }
        }
        SetCurrentModule(previousModule);
    }

    private void PatchCapturedLoopCells()
    {
        foreach ((int index, FunctionBuilder? owner, int slot) in _loopCellPatches)
        {
            if (owner?.CapturedLocals.Contains(slot) == true)
                _instructions[index] = _instructions[index] with { OpCode = OpCode.FreshLocalCell, Operand = slot };
            else if (owner is null && _capturedGlobalSlots.Contains(slot))
                _instructions[index] = _instructions[index] with { OpCode = OpCode.FreshGlobalCell, Operand = slot };
        }
    }
}
