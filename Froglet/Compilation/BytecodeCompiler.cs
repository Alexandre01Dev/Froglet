using Froglet.Bytecode;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed class BytecodeCompiler
{
    private readonly SourceModuleGraph _sourceGraph;
    private readonly FletHost _host;
    private readonly DiagnosticBag _diagnostics = new();
    private readonly List<FletValue> _constants = [];
    private readonly List<Instruction> _instructions = [];
    private readonly List<string> _globalNames = [];
    private readonly List<Dictionary<string, VariableSymbol>> _scopes = [];
    private readonly Dictionary<SourceModule, ModuleState> _modules = [];
    private readonly List<FunctionBuilder> _functionBuilders = [];
    private readonly List<ClassBuilder> _classBuilders = [];
    private readonly Dictionary<string, FunctionBuilder> _events = new(StringComparer.Ordinal);
    private readonly List<FunctionBuilder> _eventBuilders = [];
    private ModuleState _currentModule;
    private FunctionBuilder? _currentFunction;
    private FunctionBuilder? _currentValidationFunction;

    public BytecodeCompiler(SourceModuleGraph sourceGraph, FletHost host)
    {
        _sourceGraph = sourceGraph;
        _host = host;
        foreach (SourceModule sourceModule in sourceGraph.Modules)
            _modules.Add(sourceModule, new ModuleState(sourceModule));
        _currentModule = _modules[sourceGraph.Entry];
    }

    public FletCompilationResult Compile()
    {
        SetCurrentModule(_modules[_sourceGraph.Entry]);
        foreach (StatementSyntax statement in _sourceGraph.Entry.SyntaxTree.Root.Statements)
        {
            if (UnwrapExport(statement) is ClassDeclarationSyntax classDeclaration)
                PredeclareClass(classDeclaration);
        }

        foreach (SourceModule sourceModule in _sourceGraph.Modules)
        {
            SetCurrentModule(_modules[sourceModule]);
            foreach (StatementSyntax statement in sourceModule.SyntaxTree.Root.Statements)
            {
                StatementSyntax declaration = UnwrapExport(statement);
                switch (declaration)
                {
                    case FunctionDeclarationSyntax function:
                        DeclareFunction(function);
                        break;
                    case ClassDeclarationSyntax classDeclaration when sourceModule.IsEntry:
                        DeclareClassMembers(classDeclaration);
                        break;
                    case EventDeclarationSyntax eventDeclaration when sourceModule.IsEntry:
                        DeclareEvent(eventDeclaration);
                        break;
                }
            }
        }

        LinkImports();

        SetCurrentModule(_modules[_sourceGraph.Entry]);
        _scopes.Add(_currentModule.GlobalScope);
        foreach (StatementSyntax statement in _sourceGraph.Entry.SyntaxTree.Root.Statements)
            CompileStatement(statement);

        ValidateRealTimeCallbacks();
        Emit(OpCode.Halt, _sourceGraph.Entry.SyntaxTree.Root.EndOfFileToken.Span);

        foreach (FunctionBuilder function in _functionBuilders)
            CompileFunction(function);

        if (_diagnostics.Count > 0)
            return new FletCompilationResult(null, _diagnostics.ToArray());

        BytecodeModule module = new(
            _sourceGraph.Sources.ToArray(),
            _constants.ToArray(),
            _instructions.ToArray(),
            _globalNames.ToArray(),
            _functionBuilders.Select(function => function.ToFunction()).ToArray(),
            _classBuilders.Select(classBuilder => classBuilder.ToClass()).ToArray(),
            _eventBuilders.Select(function => function.ToEventHandler()).ToArray());
        return new FletCompilationResult(module, Array.Empty<Diagnostic>());
    }

    private void LinkImports()
    {
        foreach (SourceModule sourceModule in _sourceGraph.Modules)
        {
            ModuleState module = _modules[sourceModule];
            SetCurrentModule(module);
            foreach (ResolvedModuleImport import in sourceModule.Imports)
            {
                if (module.Functions.ContainsKey(import.LocalName) ||
                    module.NativeFunctions.ContainsKey(import.LocalName) ||
                    module.Classes.ContainsKey(import.LocalName))
                {
                    Report(
                        "FLET1308",
                        $"Import name '{import.LocalName}' conflicts with another symbol.",
                        import.Syntax.Span);
                    continue;
                }

                if (import.NativeFunction is not null)
                {
                    module.NativeFunctions.Add(import.LocalName, import.NativeFunction);
                    continue;
                }

                ModuleState target = _modules[import.SourceModule!];
                FunctionBuilder function = target.LocalFunctions[import.SourceSymbolName!];
                module.Functions.Add(import.LocalName, function);
            }
        }
    }

    private void CompileStatement(StatementSyntax statement)
    {
        switch (statement)
        {
            case ImportDeclarationSyntax:
                if (_currentFunction is not null || _scopes.Count != 1)
                    Report("FLET1309", "Imports are only allowed at module scope.", statement.Span);
                break;
            case ExportDeclarationSyntax export:
                if (_currentFunction is not null || _scopes.Count != 1)
                {
                    Report("FLET1309", "Exports are only allowed at module scope.", export.Span);
                    break;
                }
                CompileStatement(export.Declaration);
                break;
            case ClassDeclarationSyntax classDeclaration:
                CompileClassDeclaration(classDeclaration);
                break;
            case VariableDeclarationSyntax variable:
                CompileVariableDeclaration(variable);
                break;
            case BlockStatementSyntax block:
                CompileBlockStatement(block);
                break;
            case IfStatementSyntax ifStatement:
                CompileIfStatement(ifStatement);
                break;
            case WhileStatementSyntax whileStatement:
                CompileWhileStatement(whileStatement);
                break;
            case FunctionDeclarationSyntax function:
                CompileFunctionDeclaration(function);
                break;
            case ReturnStatementSyntax returnStatement:
                CompileReturnStatement(returnStatement);
                break;
            case EventDeclarationSyntax eventDeclaration:
                CompileEventDeclaration(eventDeclaration);
                break;
            case ExpressionStatementSyntax expressionStatement:
                CompileExpression(expressionStatement.Expression);
                Emit(OpCode.Pop, expressionStatement.Span);
                break;
            default:
                Report("FLET9001", $"Unsupported statement node '{statement.Kind}'.", statement.Span);
                break;
        }
    }

    private void CompileVariableDeclaration(VariableDeclarationSyntax variable)
    {
        ValidateTypeReference(variable.Type);
        string name = variable.Identifier.Text;
        Dictionary<string, VariableSymbol> currentScope = _scopes[^1];
        if (currentScope.ContainsKey(name))
        {
            Report("FLET1201", $"Variable '{name}' is already declared.", variable.Identifier.Span);
            CompileExpression(variable.Initializer);
            Emit(OpCode.Pop, variable.Initializer.Span);
            return;
        }

        CompileExpression(variable.Initializer);
        ValidateExpressionType(variable.Initializer, variable.Type, "variable", variable.Identifier.Text);
        if (variable.Type is not null)
            EmitTypeCheck(variable.Type, variable.Identifier.Span);

        bool isReadOnly = variable.Keyword?.Kind == SyntaxKind.ConstKeyword;
        string? typeName = variable.Type?.Name;
        string inferredExpressionType = InferExpressionType(variable.Initializer);
        bool isKnownReferenceType = _currentModule.Classes.ContainsKey(inferredExpressionType) ||
            _host.IsKnownType(inferredExpressionType) && !FletTypeFacts.IsBuiltIn(inferredExpressionType);
        string? inferredTypeName = isKnownReferenceType
            ? inferredExpressionType
            : null;
        if (_currentFunction is not null)
        {
            int localSlot = _currentFunction.NextLocalSlot++;
            currentScope.Add(name, new VariableSymbol(
                localSlot,
                isReadOnly,
                VariableStorage.Local,
                typeName,
                inferredTypeName));
            Emit(OpCode.StoreLocal, localSlot, variable.Span);
            return;
        }

        int slot = _globalNames.Count;
        bool isTopLevel = _scopes.Count == 1;
        VariableSymbol symbol = new(
            slot,
            isReadOnly,
            VariableStorage.Global,
            typeName,
            inferredTypeName);
        currentScope.Add(name, symbol);
        _globalNames.Add(isTopLevel ? name : $"$local:{slot}:{name}");
        Emit(OpCode.StoreGlobal, slot, variable.Span);
    }

    private void DeclareFunction(FunctionDeclarationSyntax function)
    {
        string name = function.Identifier.Text;
        if (_currentModule.LocalFunctions.ContainsKey(name) || _currentModule.Classes.ContainsKey(name))
        {
            Report("FLET1207", $"Function '{name}' is already declared.", function.Identifier.Span);
            return;
        }

        FunctionBuilder builder = new(
            _functionBuilders.Count,
            function.Identifier.Text,
            function.Parameters,
            function.Body,
            _currentModule,
            function.ReturnType);
        ValidateParameters(function.Parameters);
        ValidateTypeReference(function.ReturnType);
        _currentModule.LocalFunctions.Add(name, builder);
        _currentModule.Functions.Add(name, builder);
        _functionBuilders.Add(builder);
    }

    private void PredeclareClass(ClassDeclarationSyntax declaration)
    {
        string name = declaration.Identifier.Text;
        if (_currentModule.Classes.ContainsKey(name))
        {
            Report("FLET1402", $"Class '{name}' is already declared.", declaration.Identifier.Span);
            return;
        }

        ClassBuilder builder = new(_classBuilders.Count, name, _currentModule, declaration);
        _currentModule.Classes.Add(name, builder);
        _classBuilders.Add(builder);
    }

    private void DeclareClassMembers(ClassDeclarationSyntax declaration)
    {
        if (!_currentModule.Classes.TryGetValue(declaration.Identifier.Text, out ClassBuilder? classBuilder))
            return;

        foreach (StatementSyntax member in declaration.Members)
        {
            switch (member)
            {
                case VariableDeclarationSyntax field:
                    DeclareField(classBuilder, field);
                    break;
                case FunctionDeclarationSyntax method:
                    DeclareMethod(classBuilder, method);
                    break;
                default:
                    Report("FLET1401", "A class can contain only fields and methods.", member.Span);
                    break;
            }
        }
    }

    private void DeclareField(ClassBuilder classBuilder, VariableDeclarationSyntax field)
    {
        string name = field.Identifier.Text;
        if (classBuilder.Fields.ContainsKey(name) || classBuilder.Methods.ContainsKey(name))
        {
            Report("FLET1402", $"Class member '{name}' is already declared.", field.Identifier.Span);
            return;
        }

        ValidateTypeReference(field.Type);
        if (!TryGetFieldDefault(field.Initializer, out FletValue defaultValue))
        {
            Report(
                "FLET1405",
                "Class field defaults must be literals in this class milestone.",
                field.Initializer.Span);
            defaultValue = FletValue.Null;
        }
        ValidateExpressionType(field.Initializer, field.Type, "field", name);

        FieldBuilder builder = new(
            classBuilder.Fields.Count,
            name,
            field.Type?.Name,
            field.Keyword?.Kind == SyntaxKind.ConstKeyword,
            defaultValue);
        classBuilder.Fields.Add(name, builder);
    }

    private void DeclareMethod(ClassBuilder classBuilder, FunctionDeclarationSyntax method)
    {
        string name = method.Identifier.Text;
        if (classBuilder.Fields.ContainsKey(name) || classBuilder.Methods.ContainsKey(name))
        {
            Report("FLET1402", $"Class member '{name}' is already declared.", method.Identifier.Span);
            return;
        }

        FunctionBuilder builder = new(
            _functionBuilders.Count,
            $"{classBuilder.Name}.{name}",
            method.Parameters,
            method.Body,
            classBuilder.Module,
            method.ReturnType,
            declaringClass: classBuilder);
        ValidateParameters(method.Parameters);
        ValidateTypeReference(method.ReturnType);
        classBuilder.Methods.Add(name, builder);
        _functionBuilders.Add(builder);
    }

    private void CompileClassDeclaration(ClassDeclarationSyntax declaration)
    {
        if (_currentFunction is null && _scopes.Count == 1)
            return;

        Report("FLET1401", "Classes are only allowed at module scope.", declaration.Span);
    }

    private void DeclareEvent(EventDeclarationSyntax eventDeclaration)
    {
        string eventName = eventDeclaration.EventName;
        if (_events.ContainsKey(eventName))
        {
            Report("FLET1211", $"Event '{eventName}' is already declared.", eventDeclaration.Span);
            return;
        }

        bool isRealTime = eventName is FletEventNames.GameUpdate or FletEventNames.GameFixedUpdate;
        FunctionBuilder builder = new(
            _functionBuilders.Count,
            $"<event {eventName}>",
            eventDeclaration.Parameters,
            eventDeclaration.Body,
            _currentModule,
            eventName: eventName,
            eventSpan: eventDeclaration.Span,
            isRealTime: isRealTime);
        ValidateParameters(eventDeclaration.Parameters);
        _events.Add(eventName, builder);
        _eventBuilders.Add(builder);
        _functionBuilders.Add(builder);
    }

    private void CompileFunctionDeclaration(FunctionDeclarationSyntax function)
    {
        if (_currentFunction is null && _scopes.Count == 1)
            return;

        Report("FLET1208", "Nested functions and closures are not supported yet.", function.Span);
    }

    private void CompileEventDeclaration(EventDeclarationSyntax eventDeclaration)
    {
        if (_currentFunction is null && _scopes.Count == 1)
            return;

        Report("FLET1212", "Event declarations are only allowed at module scope.", eventDeclaration.Span);
    }

    private void CompileFunction(FunctionBuilder function)
    {
        SetCurrentModule(function.Module);
        _scopes.Clear();
        _scopes.Add(_currentModule.GlobalScope);
        function.EntryPoint = _instructions.Count;
        int parameterOffset = function.DeclaringClass is null ? 0 : 1;
        function.NextLocalSlot = function.Parameters.Count + parameterOffset;
        _currentFunction = function;
        Dictionary<string, VariableSymbol> functionScope = new(StringComparer.Ordinal);
        _scopes.Add(functionScope);

        if (function.DeclaringClass is not null)
        {
            functionScope.Add("this", new VariableSymbol(
                0,
                true,
                VariableStorage.Local,
                function.DeclaringClass.Name,
                function.DeclaringClass.Name));
        }

        for (int index = 0; index < function.Parameters.Count; index++)
        {
            ParameterSyntax parameter = function.Parameters[index];
            VariableSymbol symbol = new(
                index + parameterOffset,
                false,
                VariableStorage.Local,
                parameter.Type?.Name,
                parameter.Type?.Name);
            if (!functionScope.TryAdd(parameter.Identifier.Text, symbol))
            {
                Report("FLET1209",
                    $"Parameter '{parameter.Identifier.Text}' is already declared.",
                    parameter.Identifier.Span);
            }
        }

        CompileBlockStatement(function.Body);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), function.Body.CloseBraceToken.Span);
        Emit(OpCode.Return, function.Body.CloseBraceToken.Span);

        function.LocalCount = function.NextLocalSlot;
        _scopes.RemoveAt(_scopes.Count - 1);
        _currentFunction = null;
    }

    private void CompileReturnStatement(ReturnStatementSyntax returnStatement)
    {
        if (_currentFunction is null)
        {
            Report("FLET1210", "A return statement can only be used inside a function.", returnStatement.Span);
            if (returnStatement.Expression is not null)
            {
                CompileExpression(returnStatement.Expression);
                Emit(OpCode.Pop, returnStatement.Expression.Span);
            }
            return;
        }

        if (returnStatement.Expression is null)
        {
            ValidateReturnType(FletTypeFacts.Null, returnStatement.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), returnStatement.Span);
        }
        else
        {
            string expressionType = InferExpressionType(returnStatement.Expression);
            ValidateReturnType(expressionType, returnStatement.Expression.Span);
            CompileExpression(returnStatement.Expression);
        }

        Emit(OpCode.Return, returnStatement.Span);
    }

    private void CompileBlockStatement(BlockStatementSyntax block)
    {
        _scopes.Add(new Dictionary<string, VariableSymbol>(StringComparer.Ordinal));
        foreach (StatementSyntax statement in block.Statements)
            CompileStatement(statement);
        _scopes.RemoveAt(_scopes.Count - 1);
    }

    private void CompileIfStatement(IfStatementSyntax ifStatement)
    {
        CompileExpression(ifStatement.Condition);
        int jumpToElse = EmitJump(OpCode.JumpIfFalse, ifStatement.Condition.Span);
        CompileBlockStatement(ifStatement.ThenStatement);

        if (ifStatement.ElseStatement is null)
        {
            PatchJump(jumpToElse, _instructions.Count);
            return;
        }

        int jumpToEnd = EmitJump(OpCode.Jump, ifStatement.Span);
        PatchJump(jumpToElse, _instructions.Count);
        CompileStatement(ifStatement.ElseStatement);
        PatchJump(jumpToEnd, _instructions.Count);
    }

    private void CompileWhileStatement(WhileStatementSyntax whileStatement)
    {
        int loopStart = _instructions.Count;
        CompileExpression(whileStatement.Condition);
        int jumpToEnd = EmitJump(OpCode.JumpIfFalse, whileStatement.Condition.Span);
        CompileBlockStatement(whileStatement.Body);
        Emit(OpCode.Jump, loopStart, whileStatement.Span);
        PatchJump(jumpToEnd, _instructions.Count);
    }

    private void CompileExpression(ExpressionSyntax expression)
    {
        switch (expression)
        {
            case LiteralExpressionSyntax literal:
                Emit(OpCode.LoadConstant, AddConstant(ToFletValue(literal.Value)), literal.Span);
                break;
            case NameExpressionSyntax name:
                CompileNameExpression(name);
                break;
            case AssignmentExpressionSyntax assignment:
                CompileAssignmentExpression(assignment);
                break;
            case MemberAssignmentExpressionSyntax memberAssignment:
                CompileMemberAssignmentExpression(memberAssignment);
                break;
            case ParenthesizedExpressionSyntax parenthesized:
                CompileExpression(parenthesized.Expression);
                break;
            case MemberAccessExpressionSyntax memberAccess:
                CompileMemberAccessExpression(memberAccess);
                break;
            case UnaryExpressionSyntax unary:
                CompileUnaryExpression(unary);
                break;
            case BinaryExpressionSyntax binary:
                CompileBinaryExpression(binary);
                break;
            case CallExpressionSyntax call:
                CompileCallExpression(call);
                break;
            default:
                Report("FLET9002", $"Unsupported expression node '{expression.Kind}'.", expression.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), expression.Span);
                break;
        }
    }

    private void CompileNameExpression(NameExpressionSyntax name)
    {
        if (TryLookupVariable(name.IdentifierToken.Text, out VariableSymbol? symbol) && symbol is not null)
        {
            OpCode opCode = symbol.Storage == VariableStorage.Local ? OpCode.LoadLocal : OpCode.LoadGlobal;
            Emit(opCode, symbol.Slot, name.Span);
            return;
        }

        Report("FLET1202", $"Undefined name '{name.IdentifierToken.Text}'.", name.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), name.Span);
    }

    private void CompileAssignmentExpression(AssignmentExpressionSyntax assignment)
    {
        CompileExpression(assignment.Expression);
        string name = assignment.IdentifierToken.Text;
        if (!TryLookupVariable(name, out VariableSymbol? symbol) || symbol is null)
        {
            Report("FLET1202", $"Undefined name '{name}'.", assignment.IdentifierToken.Span);
            return;
        }

        if (symbol.IsReadOnly)
            Report("FLET1206", $"Cannot assign to constant '{name}'.", assignment.IdentifierToken.Span);

        ValidateTypeCompatibility(
            InferExpressionType(assignment.Expression),
            symbol.TypeName,
            "variable",
            name,
            assignment.Expression.Span);
        if (symbol.TypeName is not null)
            EmitTypeCheck(symbol.TypeName, assignment.IdentifierToken.Span);

        Emit(OpCode.Duplicate, assignment.Span);
        OpCode opCode = symbol.Storage == VariableStorage.Local ? OpCode.StoreLocal : OpCode.StoreGlobal;
        Emit(opCode, symbol.Slot, assignment.Span);
    }

    private void CompileMemberAssignmentExpression(MemberAssignmentExpressionSyntax assignment)
    {
        MemberAccessExpressionSyntax target = assignment.Target;
        if (!TryResolveReceiverClass(target.Receiver, out ClassBuilder? classBuilder) || classBuilder is null)
        {
            Report(
                "FLET1403",
                "Field assignment requires a statically known Froglet class receiver.",
                target.Span);
            CompileExpression(assignment.Expression);
            return;
        }
        if (!classBuilder.Fields.TryGetValue(target.NameToken.Text, out FieldBuilder? field))
        {
            Report(
                "FLET1403",
                $"Class '{classBuilder.Name}' has no field '{target.NameToken.Text}'.",
                target.NameToken.Span);
            CompileExpression(assignment.Expression);
            return;
        }

        if (field.IsReadOnly)
            Report("FLET1404", $"Cannot assign to constant field '{field.Name}'.", target.NameToken.Span);
        ValidateTypeCompatibility(
            InferExpressionType(assignment.Expression),
            field.TypeName,
            "field",
            field.Name,
            assignment.Expression.Span);

        CompileExpression(target.Receiver);
        CompileExpression(assignment.Expression);
        _instructions.Add(new Instruction(
            OpCode.SetObjectField,
            field.Slot,
            classBuilder.Id,
            assignment.Span,
            _currentModule.Source.SourceIndex));
    }

    private void CompileUnaryExpression(UnaryExpressionSyntax unary)
    {
        CompileExpression(unary.Operand);
        if (unary.OperatorToken.Kind == SyntaxKind.MinusToken)
            Emit(OpCode.Negate, unary.Span);
        else if (unary.OperatorToken.Kind == SyntaxKind.BangToken)
            Emit(OpCode.Not, unary.Span);
    }

    private void CompileBinaryExpression(BinaryExpressionSyntax binary)
    {
        if (binary.OperatorToken.Kind is SyntaxKind.AmpersandAmpersandToken or SyntaxKind.PipePipeToken)
        {
            CompileLogicalExpression(binary);
            return;
        }

        CompileExpression(binary.Left);
        CompileExpression(binary.Right);

        OpCode? opCode = binary.OperatorToken.Kind switch
        {
            SyntaxKind.PlusToken => OpCode.Add,
            SyntaxKind.MinusToken => OpCode.Subtract,
            SyntaxKind.StarToken => OpCode.Multiply,
            SyntaxKind.SlashToken => OpCode.Divide,
            SyntaxKind.PercentToken => OpCode.Remainder,
            SyntaxKind.EqualsEqualsToken => OpCode.Equal,
            SyntaxKind.BangEqualsToken => OpCode.NotEqual,
            SyntaxKind.LessToken => OpCode.Less,
            SyntaxKind.LessOrEqualsToken => OpCode.LessOrEqual,
            SyntaxKind.GreaterToken => OpCode.Greater,
            SyntaxKind.GreaterOrEqualsToken => OpCode.GreaterOrEqual,
            _ => null
        };

        if (opCode is null)
        {
            Report("FLET9003", $"Unsupported binary operator '{binary.OperatorToken.Text}'.",
                binary.OperatorToken.Span);
            return;
        }

        Emit(opCode.Value, binary.Span);
    }

    private void CompileLogicalExpression(BinaryExpressionSyntax binary)
    {
        CompileExpression(binary.Left);
        int jumpOnFalse = EmitJump(OpCode.JumpIfFalse, binary.Left.Span);

        if (binary.OperatorToken.Kind == SyntaxKind.AmpersandAmpersandToken)
        {
            CompileExpression(binary.Right);
            Emit(OpCode.ToBoolean, binary.Right.Span);
            int jumpToEnd = EmitJump(OpCode.Jump, binary.Span);
            PatchJump(jumpOnFalse, _instructions.Count);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.False), binary.Left.Span);
            PatchJump(jumpToEnd, _instructions.Count);
            return;
        }

        Emit(OpCode.LoadConstant, AddConstant(FletValue.True), binary.Left.Span);
        int jumpPastRight = EmitJump(OpCode.Jump, binary.Span);
        PatchJump(jumpOnFalse, _instructions.Count);
        CompileExpression(binary.Right);
        Emit(OpCode.ToBoolean, binary.Right.Span);
        PatchJump(jumpPastRight, _instructions.Count);
    }

    private void CompileCallExpression(CallExpressionSyntax call)
    {
        if (call.Target is MemberAccessExpressionSyntax memberAccess)
        {
            CompileMemberMethodCall(call, memberAccess);
            return;
        }

        if (call.Target is not NameExpressionSyntax name)
        {
            Report("FLET1203", "Only direct function calls are supported in this compiler milestone.",
                call.Target.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        string functionName = name.IdentifierToken.Text;
        if (TryResolveClass(functionName, out ClassBuilder? classBuilder) && classBuilder is not null)
        {
            if (call.Arguments.Count != 0)
            {
                Report(
                    "FLET1406",
                    $"Class '{functionName}' currently expects no constructor arguments.",
                    call.Span);
            }
            foreach (ExpressionSyntax argument in call.Arguments)
            {
                CompileExpression(argument);
                Emit(OpCode.Pop, argument.Span);
            }
            Emit(OpCode.CreateObject, classBuilder.Id, call.Span);
            return;
        }

        if (TryResolveFunction(functionName, out FunctionBuilder? fletFunction) && fletFunction is not null)
        {
            int fletArgumentCount = call.Arguments.Count;
            int parameterCount = fletFunction.Parameters.Count;
            if (fletArgumentCount != parameterCount)
            {
                Report("FLET1205",
                    $"Function '{functionName}' expects {parameterCount} argument(s), " +
                    $"but received {fletArgumentCount}.",
                    call.Span);
            }

            foreach (ExpressionSyntax argument in call.Arguments)
                CompileExpression(argument);

            ValidateFunctionArguments(call, fletFunction);

            _instructions.Add(new Instruction(
                OpCode.CallFlet,
                fletFunction.Id,
                fletArgumentCount,
                call.Span,
                _currentModule.Source.SourceIndex));
            return;
        }

        if (!TryResolveNativeFunction(functionName, out NativeFunctionDescriptor? function) || function is null)
        {
            Report("FLET1204", $"Undefined function '{functionName}'.", name.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        int argumentCount = call.Arguments.Count;
        if (argumentCount < function.MinimumArguments || argumentCount > function.MaximumArguments)
        {
            string expected = function.MinimumArguments == function.MaximumArguments
                ? function.MinimumArguments.ToString()
                : $"between {function.MinimumArguments} and {function.MaximumArguments}";
            Report("FLET1205",
                $"Function '{functionName}' expects {expected} argument(s), but received {argumentCount}.",
                call.Span);
        }

        foreach (ExpressionSyntax argument in call.Arguments)
            CompileExpression(argument);

        ValidateNativeFunctionArguments(call, function);

        _instructions.Add(new Instruction(
            OpCode.CallNative,
            function.Id,
            argumentCount,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    private void CompileMemberAccessExpression(MemberAccessExpressionSyntax memberAccess)
    {
        if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) && classBuilder is not null)
        {
            CompileExpression(memberAccess.Receiver);
            if (!classBuilder.Fields.TryGetValue(memberAccess.NameToken.Text, out FieldBuilder? field))
            {
                Report(
                    "FLET1403",
                    $"Class '{classBuilder.Name}' has no field '{memberAccess.NameToken.Text}'.",
                    memberAccess.NameToken.Span);
                return;
            }

            _instructions.Add(new Instruction(
                OpCode.GetObjectField,
                field.Slot,
                classBuilder.Id,
                memberAccess.Span,
                _currentModule.Source.SourceIndex));
            return;
        }

        CompileExpression(memberAccess.Receiver);
        string memberName = memberAccess.NameToken.Text;
        IReadOnlyList<NativeMemberDescriptor> candidates = GetMemberCandidatesForReceiver(
            memberName,
            NativeMemberKind.Property,
            memberAccess.Receiver);
        if (candidates.Count == 0)
        {
            ReportMissingMember(memberName, NativeMemberKind.Property, memberAccess);
            return;
        }

        Emit(OpCode.GetNativeProperty, AddConstant(FletValue.FromString(memberName)), memberAccess.Span);
    }

    private void CompileMemberMethodCall(CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess)
    {
        if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) && classBuilder is not null)
        {
            CompileObjectMethodCall(call, memberAccess, classBuilder);
            return;
        }

        CompileNativeMethodCall(call, memberAccess);
    }

    private void CompileObjectMethodCall(
        CallExpressionSyntax call,
        MemberAccessExpressionSyntax memberAccess,
        ClassBuilder classBuilder)
    {
        if (!classBuilder.Methods.TryGetValue(memberAccess.NameToken.Text, out FunctionBuilder? method))
        {
            Report(
                "FLET1403",
                $"Class '{classBuilder.Name}' has no method '{memberAccess.NameToken.Text}'.",
                memberAccess.NameToken.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        if (call.Arguments.Count != method.Parameters.Count)
        {
            Report(
                "FLET1205",
                $"Method '{memberAccess.NameToken.Text}' expects {method.Parameters.Count} argument(s), " +
                $"but received {call.Arguments.Count}.",
                call.Span);
        }

        CompileExpression(memberAccess.Receiver);
        foreach (ExpressionSyntax argument in call.Arguments)
            CompileExpression(argument);
        ValidateFunctionArguments(call, method);
        _instructions.Add(new Instruction(
            OpCode.CallFlet,
            method.Id,
            call.Arguments.Count + 1,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    private void CompileNativeMethodCall(CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess)
    {
        CompileExpression(memberAccess.Receiver);
        foreach (ExpressionSyntax argument in call.Arguments)
            CompileExpression(argument);

        string memberName = memberAccess.NameToken.Text;
        IReadOnlyList<NativeMemberDescriptor> candidates = GetMemberCandidatesForReceiver(
            memberName,
            NativeMemberKind.Method,
            memberAccess.Receiver);
        if (candidates.Count == 0)
        {
            ReportMissingMember(memberName, NativeMemberKind.Method, memberAccess);
            return;
        }

        int argumentCount = call.Arguments.Count;
        if (!candidates.Any(candidate =>
                argumentCount >= candidate.MinimumArguments && argumentCount <= candidate.MaximumArguments))
        {
            string expected = FormatExpectedArguments(candidates);
            Report(
                "FLET1205",
                $"Method '{memberName}' expects {expected} argument(s), but received {argumentCount}.",
                call.Span);
        }

        _instructions.Add(new Instruction(
            OpCode.CallNativeMethod,
            AddConstant(FletValue.FromString(memberName)),
            argumentCount,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    private void ValidateRealTimeCallbacks()
    {
        HashSet<int> visitedFunctions = [];
        foreach (FunctionBuilder eventBuilder in _eventBuilders)
        {
            if (eventBuilder.IsRealTime)
            {
                SetCurrentModule(eventBuilder.Module);
                _currentValidationFunction = eventBuilder;
                ValidateRealTimeStatement(eventBuilder.Body, visitedFunctions);
            }
        }
        _currentValidationFunction = null;
    }

    private void ValidateRealTimeStatement(StatementSyntax statement, HashSet<int> visitedFunctions)
    {
        switch (statement)
        {
            case BlockStatementSyntax block:
                foreach (StatementSyntax child in block.Statements)
                    ValidateRealTimeStatement(child, visitedFunctions);
                break;
            case VariableDeclarationSyntax variable:
                ValidateRealTimeExpression(variable.Initializer, visitedFunctions);
                break;
            case ExpressionStatementSyntax expressionStatement:
                ValidateRealTimeExpression(expressionStatement.Expression, visitedFunctions);
                break;
            case IfStatementSyntax ifStatement:
                ValidateRealTimeExpression(ifStatement.Condition, visitedFunctions);
                ValidateRealTimeStatement(ifStatement.ThenStatement, visitedFunctions);
                if (ifStatement.ElseStatement is not null)
                    ValidateRealTimeStatement(ifStatement.ElseStatement, visitedFunctions);
                break;
            case WhileStatementSyntax whileStatement:
                ValidateRealTimeExpression(whileStatement.Condition, visitedFunctions);
                ValidateRealTimeStatement(whileStatement.Body, visitedFunctions);
                break;
            case ReturnStatementSyntax { Expression: not null } returnStatement:
                ValidateRealTimeExpression(returnStatement.Expression, visitedFunctions);
                break;
        }
    }

    private void ValidateRealTimeExpression(ExpressionSyntax expression, HashSet<int> visitedFunctions)
    {
        switch (expression)
        {
            case AssignmentExpressionSyntax assignment:
                ValidateRealTimeExpression(assignment.Expression, visitedFunctions);
                break;
            case MemberAssignmentExpressionSyntax assignment:
                ValidateRealTimeExpression(assignment.Target.Receiver, visitedFunctions);
                ValidateRealTimeExpression(assignment.Expression, visitedFunctions);
                break;
            case ParenthesizedExpressionSyntax parenthesized:
                ValidateRealTimeExpression(parenthesized.Expression, visitedFunctions);
                break;
            case MemberAccessExpressionSyntax memberAccess:
                ValidateRealTimeExpression(memberAccess.Receiver, visitedFunctions);
                ValidateRealTimeMember(
                    memberAccess.NameToken.Text,
                    NativeMemberKind.Property,
                    0,
                    memberAccess.Receiver,
                    memberAccess.Span);
                break;
            case UnaryExpressionSyntax unary:
                ValidateRealTimeExpression(unary.Operand, visitedFunctions);
                break;
            case BinaryExpressionSyntax binary:
                ValidateRealTimeExpression(binary.Left, visitedFunctions);
                ValidateRealTimeExpression(binary.Right, visitedFunctions);
                break;
            case CallExpressionSyntax call:
                ValidateRealTimeCall(call, visitedFunctions);
                break;
        }
    }

    private void ValidateRealTimeCall(CallExpressionSyntax call, HashSet<int> visitedFunctions)
    {
        if (call.Target is MemberAccessExpressionSyntax memberAccess)
        {
            ValidateRealTimeExpression(memberAccess.Receiver, visitedFunctions);
            foreach (ExpressionSyntax argument in call.Arguments)
                ValidateRealTimeExpression(argument, visitedFunctions);
            if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) &&
                classBuilder is not null)
            {
                if (classBuilder.Methods.TryGetValue(memberAccess.NameToken.Text, out FunctionBuilder? method) &&
                    visitedFunctions.Add(method.Id))
                {
                    ModuleState previousModule = _currentModule;
                    FunctionBuilder? previousFunction = _currentValidationFunction;
                    SetCurrentModule(method.Module);
                    _currentValidationFunction = method;
                    ValidateRealTimeStatement(method.Body, visitedFunctions);
                    SetCurrentModule(previousModule);
                    _currentValidationFunction = previousFunction;
                }
                return;
            }
            ValidateRealTimeMember(
                memberAccess.NameToken.Text,
                NativeMemberKind.Method,
                call.Arguments.Count,
                memberAccess.Receiver,
                call.Span);
            return;
        }

        foreach (ExpressionSyntax argument in call.Arguments)
            ValidateRealTimeExpression(argument, visitedFunctions);

        if (call.Target is not NameExpressionSyntax name)
            return;

        string functionName = name.IdentifierToken.Text;
        if (TryResolveClass(functionName, out ClassBuilder? constructorClass) && constructorClass is not null)
        {
            Report(
                "FLET5004",
                $"Creating '{constructorClass.Name}' allocates and is not allowed in a real-time callback.",
                call.Span);
            return;
        }
        if (TryResolveFunction(functionName, out FunctionBuilder? fletFunction) && fletFunction is not null)
        {
            if (visitedFunctions.Add(fletFunction.Id))
            {
                ModuleState previousModule = _currentModule;
                FunctionBuilder? previousFunction = _currentValidationFunction;
                SetCurrentModule(fletFunction.Module);
                _currentValidationFunction = fletFunction;
                ValidateRealTimeStatement(fletFunction.Body, visitedFunctions);
                SetCurrentModule(previousModule);
                _currentValidationFunction = previousFunction;
            }
            return;
        }

        if (TryResolveNativeFunction(functionName, out NativeFunctionDescriptor? function) &&
            function is not null &&
            !function.RealTimeSafe)
        {
            Report("FLET5004",
                $"Native function '{function.QualifiedName}' is not allowed in a real-time callback.",
                call.Span);
        }
    }

    private void ValidateRealTimeMember(
        string name,
        NativeMemberKind kind,
        int argumentCount,
        ExpressionSyntax receiver,
        TextSpan span)
    {
        IReadOnlyList<NativeMemberDescriptor> candidates = GetMemberCandidatesForReceiver(name, kind, receiver);
        NativeMemberDescriptor? unsafeMember = candidates.FirstOrDefault(member =>
            argumentCount >= member.MinimumArguments &&
            argumentCount <= member.MaximumArguments &&
            !member.RealTimeSafe);
        if (unsafeMember is not null)
        {
            Report(
                "FLET5004",
                $"Native member '{unsafeMember.QualifiedName}' is not allowed in a real-time callback.",
                span);
        }
    }

    private IReadOnlyList<NativeMemberDescriptor> GetMemberCandidates(string name, NativeMemberKind kind) =>
        _host.GetMemberCandidates(name).Where(member => member.Kind == kind).ToArray();

    private IReadOnlyList<NativeMemberDescriptor> GetMemberCandidatesForReceiver(
        string name,
        NativeMemberKind kind,
        ExpressionSyntax receiver)
    {
        IReadOnlyList<NativeMemberDescriptor> candidates = GetMemberCandidates(name, kind);
        string receiverType = InferExpressionType(receiver);
        return receiverType == FletTypeFacts.Any
            ? candidates
            : candidates.Where(member => member.TypeName == receiverType).ToArray();
    }

    private void ReportMissingMember(
        string memberName,
        NativeMemberKind kind,
        MemberAccessExpressionSyntax memberAccess)
    {
        string displayKind = kind == NativeMemberKind.Property ? "property" : "method";
        string receiverType = InferExpressionType(memberAccess.Receiver);
        bool memberExists = GetMemberCandidates(memberName, kind).Count > 0;
        if (receiverType != FletTypeFacts.Any && memberExists)
        {
            Report(
                "FLET1218",
                $"Type '{receiverType}' has no {displayKind} '{memberName}'.",
                memberAccess.NameToken.Span);
            return;
        }

        Report(
            "FLET1213",
            $"Undefined native {displayKind} '{memberName}'.",
            memberAccess.NameToken.Span);
    }

    private static string FormatExpectedArguments(IReadOnlyList<NativeMemberDescriptor> candidates)
    {
        int minimum = candidates.Min(candidate => candidate.MinimumArguments);
        int maximum = candidates.Max(candidate => candidate.MaximumArguments);
        return minimum == maximum ? minimum.ToString() : $"between {minimum} and {maximum}";
    }

    private void ValidateParameters(IReadOnlyList<ParameterSyntax> parameters)
    {
        foreach (ParameterSyntax parameter in parameters)
            ValidateTypeReference(parameter.Type);
    }

    private void ValidateTypeReference(TypeReferenceSyntax? type)
    {
        if (type is not null &&
            type.Name.Length > 0 &&
            !_host.IsKnownType(type.Name) &&
            !_currentModule.Classes.ContainsKey(type.Name))
        {
            Report("FLET1214", $"Unknown type '{type.Name}'.", type.Span);
        }
    }

    private void ValidateExpressionType(
        ExpressionSyntax expression,
        TypeReferenceSyntax? targetType,
        string targetKind,
        string targetName)
    {
        if (targetType is null)
            return;

        ValidateTypeCompatibility(
            InferExpressionType(expression),
            targetType.Name,
            targetKind,
            targetName,
            expression.Span);
    }

    private void ValidateTypeCompatibility(
        string sourceType,
        string? targetType,
        string targetKind,
        string targetName,
        TextSpan span)
    {
        if (targetType is null || FletTypeFacts.IsTypeAssignableTo(sourceType, targetType))
            return;

        Report(
            "FLET1215",
            $"Cannot assign a value of type '{sourceType}' to {targetKind} '{targetName}' of type '{targetType}'.",
            span);
    }

    private void ValidateFunctionArguments(CallExpressionSyntax call, FunctionBuilder function)
    {
        int count = Math.Min(call.Arguments.Count, function.Parameters.Count);
        for (int index = 0; index < count; index++)
        {
            ParameterSyntax parameter = function.Parameters[index];
            if (parameter.Type is null)
                continue;

            string argumentType = InferExpressionType(call.Arguments[index]);
            if (FletTypeFacts.IsTypeAssignableTo(argumentType, parameter.Type.Name))
                continue;

            Report(
                "FLET1216",
                $"Argument for parameter '{parameter.Identifier.Text}' expects '{parameter.Type.Name}', " +
                $"but received '{argumentType}'.",
                call.Arguments[index].Span);
        }
    }

    private void ValidateNativeFunctionArguments(
        CallExpressionSyntax call,
        NativeFunctionDescriptor function)
    {
        FletNativeFunctionInterface? functionInterface = function.Interface;
        if (functionInterface is null)
            return;

        for (int index = 0; index < call.Arguments.Count; index++)
        {
            int parameterIndex = functionInterface.IsVariadic
                ? Math.Min(index, functionInterface.Parameters.Count - 1)
                : index;
            if ((uint)parameterIndex >= (uint)functionInterface.Parameters.Count)
                break;

            FletNativeParameterInfo parameter = functionInterface.Parameters[parameterIndex];
            string argumentType = InferExpressionType(call.Arguments[index]);
            if (FletTypeFacts.IsTypeAssignableTo(argumentType, parameter.TypeName))
                continue;

            Report(
                "FLET1216",
                $"Argument for native parameter '{parameter.Name}' expects '{parameter.TypeName}', " +
                $"but received '{argumentType}'.",
                call.Arguments[index].Span);
        }
    }

    private void ValidateReturnType(string sourceType, TextSpan span)
    {
        string? returnType = _currentFunction?.ReturnType?.Name;
        if (returnType is null || FletTypeFacts.IsTypeAssignableTo(sourceType, returnType))
            return;

        Report(
            "FLET1217",
            $"Function '{_currentFunction!.Name}' returns '{returnType}', but this expression is '{sourceType}'.",
            span);
    }

    private string InferExpressionType(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal => InferLiteralType(literal.Value),
        NameExpressionSyntax name when TryLookupVariable(name.IdentifierToken.Text, out VariableSymbol? symbol) =>
            symbol?.TypeName ?? symbol?.InferredTypeName ?? FletTypeFacts.Any,
        AssignmentExpressionSyntax assignment
            when TryLookupVariable(assignment.IdentifierToken.Text, out VariableSymbol? symbol) =>
            symbol?.TypeName ?? symbol?.InferredTypeName ?? InferExpressionType(assignment.Expression),
        MemberAssignmentExpressionSyntax assignment => InferExpressionType(assignment.Expression),
        ParenthesizedExpressionSyntax parenthesized => InferExpressionType(parenthesized.Expression),
        UnaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.BangToken } => FletTypeFacts.Bool,
        UnaryExpressionSyntax unary => InferExpressionType(unary.Operand),
        BinaryExpressionSyntax binary => InferBinaryType(binary),
        CallExpressionSyntax { Target: NameExpressionSyntax name }
            when TryResolveFunction(name.IdentifierToken.Text, out FunctionBuilder? function) &&
                 function is not null =>
            function.ReturnType?.Name ?? FletTypeFacts.Any,
        CallExpressionSyntax { Target: NameExpressionSyntax name }
            when TryResolveClass(name.IdentifierToken.Text, out ClassBuilder? classBuilder) &&
                 classBuilder is not null =>
            classBuilder.Name,
        CallExpressionSyntax { Target: NameExpressionSyntax name }
            when TryResolveNativeFunction(name.IdentifierToken.Text, out NativeFunctionDescriptor? function) &&
                 function is not null =>
            function.ReturnTypeName ?? FletTypeFacts.Any,
        MemberAccessExpressionSyntax memberAccess => InferMemberAccessType(memberAccess),
        CallExpressionSyntax { Target: MemberAccessExpressionSyntax memberAccess } =>
            InferMethodCallType(memberAccess),
        _ => FletTypeFacts.Any
    };

    private string InferMemberAccessType(MemberAccessExpressionSyntax memberAccess)
    {
        if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) &&
            classBuilder is not null &&
            classBuilder.Fields.TryGetValue(memberAccess.NameToken.Text, out FieldBuilder? field))
        {
            return field.StaticTypeName;
        }

        return FletTypeFacts.Any;
    }

    private string InferMethodCallType(MemberAccessExpressionSyntax memberAccess)
    {
        if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) &&
            classBuilder is not null &&
            classBuilder.Methods.TryGetValue(memberAccess.NameToken.Text, out FunctionBuilder? method))
        {
            return method.ReturnType?.Name ?? FletTypeFacts.Any;
        }

        return FletTypeFacts.Any;
    }

    private string InferBinaryType(BinaryExpressionSyntax binary)
    {
        if (binary.OperatorToken.Kind is SyntaxKind.EqualsEqualsToken or SyntaxKind.BangEqualsToken or
            SyntaxKind.LessToken or SyntaxKind.LessOrEqualsToken or SyntaxKind.GreaterToken or
            SyntaxKind.GreaterOrEqualsToken or SyntaxKind.AmpersandAmpersandToken or SyntaxKind.PipePipeToken)
        {
            return FletTypeFacts.Bool;
        }

        string left = InferExpressionType(binary.Left);
        string right = InferExpressionType(binary.Right);
        if (binary.OperatorToken.Kind == SyntaxKind.PlusToken &&
            left == FletTypeFacts.String && right == FletTypeFacts.String)
        {
            return FletTypeFacts.String;
        }
        if (left == FletTypeFacts.Int && right == FletTypeFacts.Int)
            return FletTypeFacts.Int;
        if (left is FletTypeFacts.Int or FletTypeFacts.Float &&
            right is FletTypeFacts.Int or FletTypeFacts.Float)
        {
            return FletTypeFacts.Float;
        }
        if (left is FletTypeFacts.Int or FletTypeFacts.Float or FletTypeFacts.Number &&
            right is FletTypeFacts.Int or FletTypeFacts.Float or FletTypeFacts.Number)
        {
            return FletTypeFacts.Number;
        }

        return FletTypeFacts.Any;
    }

    private static string InferLiteralType(object? value) => value switch
    {
        null => FletTypeFacts.Null,
        long => FletTypeFacts.Int,
        double => FletTypeFacts.Float,
        bool => FletTypeFacts.Bool,
        string => FletTypeFacts.String,
        _ => FletTypeFacts.Any
    };

    private void EmitTypeCheck(TypeReferenceSyntax type, TextSpan span) =>
        EmitTypeCheck(type.Name, span);

    private void EmitTypeCheck(string typeName, TextSpan span) =>
        Emit(OpCode.CheckType, AddConstant(FletValue.FromString(typeName)), span);

    private int AddConstant(FletValue value)
    {
        int existing = _constants.IndexOf(value);
        if (existing >= 0)
            return existing;

        _constants.Add(value);
        return _constants.Count - 1;
    }

    private static FletValue ToFletValue(object? value) => value switch
    {
        null => FletValue.Null,
        long integer => FletValue.FromInteger(integer),
        double floatValue => FletValue.FromFloat(floatValue),
        bool boolValue => FletValue.FromBoolean(boolValue),
        string stringValue => FletValue.FromString(stringValue),
        _ => throw new InvalidOperationException($"Unsupported literal value type '{value.GetType().Name}'.")
    };

    private static bool TryGetFieldDefault(ExpressionSyntax expression, out FletValue value)
    {
        if (expression is LiteralExpressionSyntax literal)
        {
            value = ToFletValue(literal.Value);
            return true;
        }

        value = FletValue.Null;
        return false;
    }

    private void Emit(OpCode opCode, TextSpan span) =>
        _instructions.Add(new Instruction(opCode, span, _currentModule.Source.SourceIndex));

    private void Emit(OpCode opCode, int operand, TextSpan span) =>
        _instructions.Add(new Instruction(opCode, operand, span, _currentModule.Source.SourceIndex));

    private int EmitJump(OpCode opCode, TextSpan span)
    {
        int instructionIndex = _instructions.Count;
        Emit(opCode, -1, span);
        return instructionIndex;
    }

    private void PatchJump(int instructionIndex, int target)
    {
        Instruction instruction = _instructions[instructionIndex];
        _instructions[instructionIndex] = instruction with { Operand = target };
    }

    private bool TryLookupVariable(string name, out VariableSymbol? symbol)
    {
        for (int index = _scopes.Count - 1; index >= 0; index--)
        {
            if (_scopes[index].TryGetValue(name, out symbol))
                return true;
        }

        symbol = null;
        return false;
    }

    private bool TryResolveFunction(string name, out FunctionBuilder? function) =>
        _currentModule.Functions.TryGetValue(name, out function);

    private bool TryResolveClass(string name, out ClassBuilder? classBuilder) =>
        _currentModule.Classes.TryGetValue(name, out classBuilder);

    private bool TryResolveReceiverClass(ExpressionSyntax receiver, out ClassBuilder? classBuilder)
    {
        if (receiver is NameExpressionSyntax { IdentifierToken.Text: "this" })
        {
            classBuilder = _currentFunction?.DeclaringClass ?? _currentValidationFunction?.DeclaringClass;
            if (classBuilder is not null)
                return true;
        }

        string receiverType = InferExpressionType(receiver);
        return TryResolveClass(receiverType, out classBuilder);
    }

    private bool TryResolveNativeFunction(string name, out NativeFunctionDescriptor? function)
    {
        if (_currentModule.NativeFunctions.TryGetValue(name, out function))
            return true;

        return _host.TryResolveFunction(name, out function);
    }

    private void SetCurrentModule(ModuleState module)
    {
        _currentModule = module;
    }

    private static StatementSyntax UnwrapExport(StatementSyntax statement) =>
        statement is ExportDeclarationSyntax export ? export.Declaration : statement;

    private void Report(string code, string message, TextSpan span) =>
        _diagnostics.Report(code, message, _currentModule.Source.SyntaxTree.Text, span);

    private enum VariableStorage : byte
    {
        Global,
        Local
    }

    private sealed record VariableSymbol(
        int Slot,
        bool IsReadOnly,
        VariableStorage Storage,
        string? TypeName,
        string? InferredTypeName);

    private sealed class ModuleState(SourceModule source)
    {
        public SourceModule Source { get; } = source;

        public Dictionary<string, FunctionBuilder> LocalFunctions { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, FunctionBuilder> Functions { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, NativeFunctionDescriptor> NativeFunctions { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, ClassBuilder> Classes { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, VariableSymbol> GlobalScope { get; } = new(StringComparer.Ordinal);
    }

    private sealed class FunctionBuilder(
        int id,
        string name,
        IReadOnlyList<ParameterSyntax> parameters,
        BlockStatementSyntax body,
        ModuleState module,
        TypeReferenceSyntax? returnType = null,
        string? eventName = null,
        TextSpan eventSpan = default,
        bool isRealTime = false,
        ClassBuilder? declaringClass = null)
    {
        public int Id { get; } = id;

        public string Name { get; } = name;

        public IReadOnlyList<ParameterSyntax> Parameters { get; } = parameters;

        public BlockStatementSyntax Body { get; } = body;

        public ModuleState Module { get; } = module;

        public TypeReferenceSyntax? ReturnType { get; } = returnType;

        public string? EventName { get; } = eventName;

        public TextSpan EventSpan { get; } = eventSpan;

        public bool IsRealTime { get; } = isRealTime;

        public ClassBuilder? DeclaringClass { get; } = declaringClass;

        public int EntryPoint { get; set; }

        public int LocalCount { get; set; }

        public int NextLocalSlot { get; set; }

        public FletFunction ToFunction()
        {
            IEnumerable<FletParameterInfo> parameters = Parameters.Select(parameter => new FletParameterInfo(
                parameter.Identifier.Text,
                parameter.Type?.Name));
            if (DeclaringClass is not null)
                parameters = [new FletParameterInfo("this", DeclaringClass.Name), .. parameters];

            return new FletFunction(
                Name,
                EntryPoint,
                parameters.ToArray(),
                LocalCount,
                ReturnType?.Name);
        }

        public FletEventHandler ToEventHandler() => new(
            EventName ?? throw new InvalidOperationException("The function is not an event handler."),
            Id,
            Parameters.Count,
            EventSpan,
            Module.Source.SourceIndex);
    }

    private sealed class ClassBuilder(
        int id,
        string name,
        ModuleState module,
        ClassDeclarationSyntax declaration)
    {
        public int Id { get; } = id;

        public string Name { get; } = name;

        public ModuleState Module { get; } = module;

        public ClassDeclarationSyntax Declaration { get; } = declaration;

        public Dictionary<string, FieldBuilder> Fields { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, FunctionBuilder> Methods { get; } = new(StringComparer.Ordinal);

        public FletClass ToClass() => new(
            Id,
            Name,
            Fields.Values
                .OrderBy(field => field.Slot)
                .Select(field => new FletField(
                    field.Name,
                    field.TypeName,
                    field.IsReadOnly,
                    field.DefaultValue))
                .ToArray(),
            Methods.Select(method => new FletMethod(
                method.Key,
                method.Value.Id,
                method.Value.Parameters.Count,
                method.Value.ReturnType?.Name)).ToArray());
    }

    private sealed record FieldBuilder(
        int Slot,
        string Name,
        string? TypeName,
        bool IsReadOnly,
        FletValue DefaultValue)
    {
        public string StaticTypeName => TypeName ?? InferLiteralType(DefaultValue);

        private static string InferLiteralType(FletValue value) => FletTypeFacts.GetTypeName(value);
    }
}
