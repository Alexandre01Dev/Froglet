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
    private readonly List<LoopContext> _loopContexts = [];
    private ModuleState _currentModule;
    private FunctionBuilder? _currentFunction;
    private FunctionBuilder? _currentValidationFunction;
    private int _temporaryCounter;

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
            switch (UnwrapExport(statement))
            {
                case ClassDeclarationSyntax classDeclaration:
                    PredeclareClass(classDeclaration, statement is ExportDeclarationSyntax);
                    break;
                case InterfaceDeclarationSyntax interfaceDeclaration:
                    PredeclareInterface(interfaceDeclaration, statement is ExportDeclarationSyntax);
                    break;
            }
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
                    case InterfaceDeclarationSyntax interfaceDeclaration when sourceModule.IsEntry:
                        DeclareInterfaceMembers(interfaceDeclaration);
                        break;
                    case EventDeclarationSyntax eventDeclaration when sourceModule.IsEntry:
                        DeclareEvent(eventDeclaration);
                        break;
                }
            }
        }

        ResolveTypeHierarchies();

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
            BuildExportedGlobals(),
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
                    if (import.IsAutomatic)
                        continue;

                    Report(
                        "FLET1308",
                        $"Import name '{import.LocalName}' conflicts with another symbol.",
                        import.Span);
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
            case ExcludeDeclarationSyntax:
                if (_currentFunction is not null || _scopes.Count != 1)
                    Report("FLET1309", "Auto-include exclusions are only allowed at module scope.", statement.Span);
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
            case InterfaceDeclarationSyntax interfaceDeclaration:
                CompileInterfaceDeclaration(interfaceDeclaration);
                break;
            case ConstructorDeclarationSyntax constructor:
                Report("FLET1407", "Constructors are only allowed directly inside a class.", constructor.Span);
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
            case ForStatementSyntax forStatement:
                CompileForStatement(forStatement);
                break;
            case BreakStatementSyntax breakStatement:
                CompileBreakStatement(breakStatement);
                break;
            case ContinueStatementSyntax continueStatement:
                CompileContinueStatement(continueStatement);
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
                CompileExpressionStatement(expressionStatement);
                break;
            default:
                Report("FLET9001", $"Unsupported statement node '{statement.Kind}'.", statement.Span);
                break;
        }
    }

    private void CompileExpressionStatement(ExpressionStatementSyntax statement)
    {
        if (statement.Expression is AssignmentExpressionSyntax assignment)
        {
            CompileAssignmentExpression(assignment, valueRequired: false);
            return;
        }
        if (statement.Expression is MemberAssignmentExpressionSyntax memberAssignment)
        {
            CompileMemberAssignmentExpression(memberAssignment, valueRequired: false);
            return;
        }
        if (statement.Expression is IndexAssignmentExpressionSyntax indexAssignment)
        {
            CompileIndexAssignmentExpression(indexAssignment, valueRequired: false);
            return;
        }

        CompileExpression(statement.Expression);
        Emit(OpCode.Pop, statement.Span);
    }

    private void CompileVariableDeclaration(VariableDeclarationSyntax variable)
    {
        ValidateTypeReference(variable.Type);
        if (variable.IsReference)
        {
            CompileReferenceVariableDeclaration(variable);
            return;
        }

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

        string inferredExpressionType = InferExpressionType(variable.Initializer);
        bool isReadOnly = variable.Keyword?.Kind == SyntaxKind.ConstKeyword;
        string? typeName = variable.Type?.Name;
        if (typeName == FletTypeFacts.List && FletTypeFacts.IsListType(inferredExpressionType))
            typeName = inferredExpressionType;
        bool isKnownReferenceType = _currentModule.Classes.ContainsKey(inferredExpressionType) ||
            _host.IsKnownType(inferredExpressionType) && !FletTypeFacts.IsBuiltIn(inferredExpressionType) ||
            inferredExpressionType == FletTypeFacts.String ||
            FletTypeFacts.IsListType(inferredExpressionType) ||
            inferredExpressionType == FletTypeFacts.Map;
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

    private void CompileReferenceVariableDeclaration(VariableDeclarationSyntax variable)
    {
        string name = variable.Identifier.Text;
        Dictionary<string, VariableSymbol> currentScope = _scopes[^1];
        if (currentScope.ContainsKey(name))
        {
            Report("FLET1201", $"Variable '{name}' is already declared.", variable.Identifier.Span);
            CompileExpression(variable.Initializer);
            Emit(OpCode.Pop, variable.Initializer.Span);
            return;
        }
        if (_currentFunction is null)
        {
            Report("FLET1228", "A ref alias can only be declared inside a function or event.", variable.Span);
            CompileExpression(variable.Initializer);
            Emit(OpCode.Pop, variable.Initializer.Span);
            return;
        }
        if (variable.Keyword?.Kind == SyntaxKind.ConstKeyword)
            Report("FLET1228", "A ref alias cannot be declared const.", variable.Keyword.Span);

        string targetType = InferExpressionType(variable.Initializer);
        string? declaredType = variable.Type?.Name;
        if (declaredType is not null &&
            declaredType != FletTypeFacts.Any &&
            targetType != FletTypeFacts.Any &&
            declaredType != targetType)
        {
            Report(
                "FLET1230",
                $"Ref alias '{name}' expects exactly '{declaredType}', but its target is '{targetType}'.",
                variable.Initializer.Span);
        }

        CompileReferenceTarget(variable.Initializer);
        int localSlot = _currentFunction.NextLocalSlot++;
        string? typeName = declaredType ?? (targetType == FletTypeFacts.Any ? null : targetType);
        currentScope.Add(name, new VariableSymbol(
            localSlot,
            false,
            VariableStorage.Local,
            typeName,
            typeName,
            true));
        Emit(OpCode.StoreLocal, localSlot, variable.Span);
    }

    private void CompileReferenceTarget(ExpressionSyntax target)
    {
        if (target is NameExpressionSyntax name)
        {
            if (!TryLookupVariable(name.IdentifierToken.Text, out VariableSymbol? symbol) || symbol is null)
            {
                Report("FLET1202", $"Undefined name '{name.IdentifierToken.Text}'.", name.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), name.Span);
                return;
            }
            if (symbol.IsReadOnly)
            {
                Report("FLET1231", $"Cannot reference constant '{name.IdentifierToken.Text}'.", name.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), name.Span);
                return;
            }
            if (symbol.IsReference)
            {
                EmitRawLoad(symbol, name.Span);
                return;
            }

            OpCode opCode = symbol.Storage == VariableStorage.Local
                ? OpCode.CreateLocalReference
                : OpCode.CreateGlobalReference;
            Emit(opCode, symbol.Slot, name.Span);
            return;
        }

        if (target is MemberAccessExpressionSyntax memberAccess)
        {
            if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) &&
                classBuilder is not null)
            {
                if (!classBuilder.Fields.TryGetValue(memberAccess.NameToken.Text, out FieldBuilder? field))
                {
                    Report(
                        "FLET1403",
                        $"Class '{classBuilder.Name}' has no field '{memberAccess.NameToken.Text}'.",
                        memberAccess.NameToken.Span);
                    Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                    return;
                }
                if (!CanAccessField(field, classBuilder))
                {
                    Report(
                        "FLET1411",
                        $"Field '{field.Name}' is private to class '{classBuilder.Name}'.",
                        memberAccess.Span);
                    Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                    return;
                }
                if (field.IsConst)
                {
                    Report("FLET1231", $"Cannot reference constant field '{field.Name}'.", memberAccess.Span);
                    Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                    return;
                }
                if (field.IsReadOnly && !CanWriteField(field, classBuilder))
                {
                    Report(
                        "FLET1412",
                        $"Readonly field '{field.Name}' can be referenced only inside class '{classBuilder.Name}'.",
                        memberAccess.Span);
                    Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                    return;
                }

                CompileExpression(memberAccess.Receiver);
                _instructions.Add(new Instruction(
                    OpCode.CreateObjectFieldReference,
                    field.Slot,
                    classBuilder.Id,
                    memberAccess.Span,
                    _currentModule.Source.SourceIndex));
                return;
            }

            string receiverType = FletTypeFacts.GetRuntimeTypeName(InferExpressionType(memberAccess.Receiver));
            if (!_host.TryResolveMember(
                    receiverType,
                    memberAccess.NameToken.Text,
                    out NativeMemberDescriptor? member) ||
                member is null ||
                member.Kind != NativeMemberKind.Property ||
                !member.IsWritable)
            {
                Report(
                    "FLET1231",
                    $"Property '{receiverType}.{memberAccess.NameToken.Text}' is not writable by ref.",
                    memberAccess.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                return;
            }

            CompileExpression(memberAccess.Receiver);
            Emit(
                OpCode.CreateNativePropertyReference,
                AddConstant(FletValue.FromString(memberAccess.NameToken.Text)),
                memberAccess.Span);
            return;
        }

        if (target is IndexExpressionSyntax index)
        {
            ValidateIndexType(index.Receiver, index.Index);
            CompileExpression(index.Receiver);
            CompileExpression(index.Index);
            Emit(OpCode.CreateIndexReference, index.Span);
            return;
        }

        Report(
            "FLET1231",
            "A ref target must be a variable, field, index, or writable native property.",
            target.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), target.Span);
    }

    private void DeclareFunction(FunctionDeclarationSyntax function)
    {
        string name = function.Identifier.Text;
        if (_currentModule.LocalFunctions.ContainsKey(name) || _currentModule.Classes.ContainsKey(name))
        {
            Report("FLET1207", $"Function '{name}' is already declared.", function.Identifier.Span);
            return;
        }
        if (function.IsAbstract)
        {
            Report("FLET1418", $"Function '{name}' can be abstract only in an abstract class or interface.",
                function.Span);
        }
        if (function.IsOverride)
        {
            Report("FLET1432", $"Method '{name}' marked override must be declared inside a class.", function.Span);
        }
        if (!function.HasBody)
        {
            Report("FLET1417", $"Function '{name}' requires a body.", function.Span);
            return;
        }

        FunctionBuilder builder = new(
            _functionBuilders.Count,
            function.Identifier.Text,
            function.Parameters,
            function.Body!,
            _currentModule,
            function.ReturnType);
        ValidateParameters(function.Parameters);
        ValidateTypeReference(function.ReturnType);
        _currentModule.LocalFunctions.Add(name, builder);
        _currentModule.Functions.Add(name, builder);
        _functionBuilders.Add(builder);
    }

    private void PredeclareClass(ClassDeclarationSyntax declaration, bool isExported)
    {
        string name = declaration.Identifier.Text;
        if (_currentModule.Classes.ContainsKey(name))
        {
            Report("FLET1402", $"Class '{name}' is already declared.", declaration.Identifier.Span);
            return;
        }

        ClassBuilder builder = new(
            _classBuilders.Count,
            name,
            declaration.Identifier.Span,
            _currentModule,
            isExported,
            isInterface: false,
            declaration.IsAbstract,
            declaration.BaseType,
            declaration.InterfaceTypes);
        _currentModule.Classes.Add(name, builder);
        _classBuilders.Add(builder);
    }

    private void PredeclareInterface(InterfaceDeclarationSyntax declaration, bool isExported)
    {
        string name = declaration.Identifier.Text;
        if (_currentModule.Classes.ContainsKey(name))
        {
            Report("FLET1402", $"Interface '{name}' is already declared.", declaration.Identifier.Span);
            return;
        }

        ClassBuilder builder = new(
            _classBuilders.Count,
            name,
            declaration.Identifier.Span,
            _currentModule,
            isExported,
            isInterface: true,
            isAbstract: true,
            baseType: null,
            declaration.BaseInterfaces);
        _currentModule.Classes.Add(name, builder);
        _classBuilders.Add(builder);
    }

    private void DeclareClassMembers(ClassDeclarationSyntax declaration)
    {
        if (!_currentModule.Classes.TryGetValue(declaration.Identifier.Text, out ClassBuilder? classBuilder))
            return;
        classBuilder.MembersDeclared = true;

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
                case ConstructorDeclarationSyntax constructor:
                    DeclareConstructor(classBuilder, constructor);
                    break;
                default:
                    Report("FLET1401", "A class can contain only fields, a constructor, and methods.", member.Span);
                    break;
            }
        }

        ValidateValueMethods(classBuilder, declaration);
    }

    private void DeclareInterfaceMembers(InterfaceDeclarationSyntax declaration)
    {
        if (!_currentModule.Classes.TryGetValue(declaration.Identifier.Text, out ClassBuilder? interfaceBuilder))
            return;
        interfaceBuilder.MembersDeclared = true;

        foreach (StatementSyntax member in declaration.Members)
        {
            if (member is FunctionDeclarationSyntax method)
            {
                DeclareMethod(interfaceBuilder, method);
                continue;
            }

            Report("FLET1401", "An interface can contain only methods.", member.Span);
        }
    }

    private void ValidateValueMethods(ClassBuilder classBuilder, ClassDeclarationSyntax declaration)
    {
        FunctionDeclarationSyntax? toString = null;
        FunctionDeclarationSyntax? equals = null;
        FunctionDeclarationSyntax? hashCode = null;
        foreach (FunctionDeclarationSyntax method in declaration.Members.OfType<FunctionDeclarationSyntax>())
        {
            switch (method.Identifier.Text)
            {
                case "toString":
                    toString = method;
                    break;
                case "equals":
                    equals = method;
                    break;
                case "hashCode":
                    hashCode = method;
                    break;
            }
        }

        if (toString is not null &&
            (toString.Parameters.Count != 0 || toString.ReturnType?.Name != FletTypeFacts.String))
        {
            Report(
                "FLET1409",
                $"Value method '{classBuilder.Name}.toString' must have signature toString(): String.",
                toString.Span);
        }
        if (equals is not null &&
            (equals.Parameters.Count != 1 ||
             equals.Parameters[0].IsReference ||
             equals.Parameters[0].Type?.Name != classBuilder.Name ||
             equals.ReturnType?.Name != FletTypeFacts.Bool))
        {
            Report(
                "FLET1409",
                $"Value method '{classBuilder.Name}.equals' must have signature " +
                $"equals(other: {classBuilder.Name}): Bool.",
                equals.Span);
        }
        if (hashCode is not null &&
            (hashCode.Parameters.Count != 0 || hashCode.ReturnType?.Name != FletTypeFacts.Int))
        {
            Report(
                "FLET1409",
                $"Value method '{classBuilder.Name}.hashCode' must have signature hashCode(): Int.",
                hashCode.Span);
        }
        if ((equals is null) != (hashCode is null))
        {
            Report(
                "FLET1410",
                $"Class '{classBuilder.Name}' must declare equals and hashCode together.",
                (equals ?? hashCode)!.Span);
        }
    }

    private void ResolveTypeHierarchies()
    {
        foreach (ClassBuilder classBuilder in _classBuilders)
            ResolveTypeHierarchy(classBuilder, []);
    }

    private void ResolveTypeHierarchy(ClassBuilder classBuilder, HashSet<int> visiting)
    {
        if (classBuilder.HierarchyResolved)
            return;
        if (!visiting.Add(classBuilder.Id))
        {
            Report("FLET1420", $"Type '{classBuilder.Name}' participates in an inheritance cycle.",
                classBuilder.BaseType?.Span ?? classBuilder.InterfaceTypes.FirstOrDefault()?.Span ?? default);
            return;
        }

        if (classBuilder.BaseType is not null)
        {
            if (!classBuilder.Module.Classes.TryGetValue(classBuilder.BaseType.Name, out ClassBuilder? baseClass))
            {
                Report("FLET1421", $"Unknown base class '{classBuilder.BaseType.Name}'.", classBuilder.BaseType.Span);
            }
            else if (baseClass!.IsInterface)
            {
                Report("FLET1422", $"Type '{classBuilder.BaseType.Name}' is an interface and cannot be extended as a class.",
                    classBuilder.BaseType.Span);
            }
            else
            {
                ResolveTypeHierarchy(baseClass, visiting);
                classBuilder.BaseClass = baseClass;
            }
        }

        classBuilder.Interfaces.Clear();
        foreach (TypeReferenceSyntax interfaceType in classBuilder.InterfaceTypes)
        {
            if (!classBuilder.Module.Classes.TryGetValue(interfaceType.Name, out ClassBuilder? resolvedInterface))
            {
                Report("FLET1423", $"Unknown interface '{interfaceType.Name}'.", interfaceType.Span);
                continue;
            }
            if (!resolvedInterface!.IsInterface)
            {
                Report("FLET1424", $"Type '{interfaceType.Name}' is not an interface.", interfaceType.Span);
                continue;
            }

            ResolveTypeHierarchy(resolvedInterface, visiting);
            classBuilder.Interfaces.Add(resolvedInterface);
        }

        classBuilder.Fields.Clear();
        classBuilder.Methods.Clear();

        if (classBuilder.BaseClass is not null)
        {
            foreach ((string name, FieldBuilder field) in classBuilder.BaseClass.Fields)
                classBuilder.Fields.Add(name, field);
            foreach ((string name, MethodBuilder method) in classBuilder.BaseClass.Methods)
                classBuilder.Methods.Add(name, method);
        }

        foreach (ClassBuilder interfaceType in classBuilder.Interfaces)
            MergeInterfaceMethods(classBuilder, interfaceType);

        foreach ((string name, FieldBuilder field) in classBuilder.DeclaredFields)
        {
            if (classBuilder.Fields.ContainsKey(name) || classBuilder.Methods.ContainsKey(name))
            {
                Report("FLET1402", $"Class member '{name}' is already declared.", classBuilder.NameSpan);
                continue;
            }

            classBuilder.Fields.Add(name, field with { Slot = classBuilder.Fields.Count });
        }

        foreach ((string name, MethodBuilder method) in classBuilder.DeclaredMethods)
        {
            if (classBuilder.Fields.ContainsKey(name))
            {
                Report("FLET1402", $"Class member '{name}' is already declared.", method.DeclarationSpan);
                continue;
            }

            if (classBuilder.Methods.TryGetValue(name, out MethodBuilder? inherited) &&
                !HaveMatchingSignatures(inherited, method))
            {
                Report(
                    "FLET1425",
                    $"Method '{classBuilder.Name}.{name}' must match the inherited signature.",
                    method.DeclarationSpan);
            }
            else if (method.IsOverride && inherited is null)
            {
                Report(
                    "FLET1430",
                    $"Method '{classBuilder.Name}.{name}' is marked override but no inherited method was found.",
                    method.DeclarationSpan);
            }

            classBuilder.Methods[name] = method;
        }

        if (!classBuilder.IsInterface && !classBuilder.IsAbstract)
        {
            foreach (MethodBuilder method in classBuilder.Methods.Values)
            {
                if (!method.IsAbstract)
                    continue;
                Report(
                    "FLET1426",
                    $"Class '{classBuilder.Name}' must implement abstract method '{method.Name}'.",
                    classBuilder.NameSpan);
            }
        }

        classBuilder.HierarchyResolved = true;
        visiting.Remove(classBuilder.Id);
    }

    private void MergeInterfaceMethods(ClassBuilder classBuilder, ClassBuilder interfaceType)
    {
        foreach (MethodBuilder method in interfaceType.Methods.Values)
        {
            if (classBuilder.Methods.TryGetValue(method.Name, out MethodBuilder? existing))
            {
                if (!HaveMatchingSignatures(existing, method))
                {
                    Report(
                        "FLET1425",
                        $"Method '{classBuilder.Name}.{method.Name}' must match the inherited signature.",
                        classBuilder.NameSpan);
                }
                continue;
            }

            classBuilder.Methods.Add(method.Name, method);
        }
    }

    private static bool HaveMatchingSignatures(MethodBuilder left, MethodBuilder right)
    {
        if (left.Parameters.Count != right.Parameters.Count)
            return false;
        if (!string.Equals(left.ReturnType?.Name ?? FletTypeFacts.Any, right.ReturnType?.Name ?? FletTypeFacts.Any,
                StringComparison.Ordinal))
        {
            return false;
        }

        for (int index = 0; index < left.Parameters.Count; index++)
        {
            ParameterSyntax leftParameter = left.Parameters[index];
            ParameterSyntax rightParameter = right.Parameters[index];
            if (leftParameter.IsReference != rightParameter.IsReference)
                return false;
            string leftType = leftParameter.Type?.Name ?? FletTypeFacts.Any;
            string rightType = rightParameter.Type?.Name ?? FletTypeFacts.Any;
            if (!string.Equals(leftType, rightType, StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private void DeclareField(ClassBuilder classBuilder, VariableDeclarationSyntax field)
    {
        if (classBuilder.IsInterface)
        {
            Report("FLET1414", $"Interface '{classBuilder.Name}' cannot declare fields.", field.Span);
            return;
        }

        string name = field.Identifier.Text;
        if (classBuilder.DeclaredFields.ContainsKey(name) || classBuilder.DeclaredMethods.ContainsKey(name))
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
        if (field.Keyword?.Kind == SyntaxKind.ConstKeyword && field.IsReadonly)
        {
            Report(
                "FLET1413",
                $"Field '{name}' cannot be both const and readonly.",
                field.Span);
        }

        FieldBuilder builder = new(
            classBuilder.Fields.Count,
            name,
            field.Type?.Name,
            field.Keyword?.Kind == SyntaxKind.ConstKeyword,
            field.IsReadonly,
            field.IsPrivate,
            defaultValue,
            classBuilder);
        classBuilder.DeclaredFields.Add(name, builder);
    }

    private void DeclareMethod(ClassBuilder classBuilder, FunctionDeclarationSyntax method)
    {
        string name = method.Identifier.Text;
        if (classBuilder.DeclaredFields.ContainsKey(name) || classBuilder.DeclaredMethods.ContainsKey(name))
        {
            Report("FLET1402", $"Class member '{name}' is already declared.", method.Identifier.Span);
            return;
        }
        ValidateParameters(method.Parameters);
        ValidateTypeReference(method.ReturnType);
        if (method.IsAbstract && method.HasBody)
            Report("FLET1415", $"Abstract method '{classBuilder.Name}.{name}' cannot declare a body.", method.Span);
        if (classBuilder.IsInterface && method.HasBody)
            Report("FLET1416", $"Interface method '{classBuilder.Name}.{name}' cannot declare a body.", method.Span);
        if (!classBuilder.IsInterface && !method.IsAbstract && !method.HasBody)
            Report("FLET1417", $"Method '{classBuilder.Name}.{name}' requires a body.", method.Span);
        if (method.IsAbstract && !classBuilder.IsAbstract)
            Report("FLET1418", $"Method '{classBuilder.Name}.{name}' can be abstract only in an abstract class.",
                method.Span);
        if (classBuilder.IsInterface && method.IsOverride)
        {
            Report(
                "FLET1431",
                $"Interface method '{classBuilder.Name}.{name}' cannot use the override modifier.",
                method.Span);
        }

        FunctionBuilder? implementation = null;
        if (method.HasBody)
        {
            implementation = new FunctionBuilder(
                _functionBuilders.Count,
                $"{classBuilder.Name}.{name}",
                method.Parameters,
                method.Body!,
                classBuilder.Module,
                method.ReturnType,
                declaringClass: classBuilder);
            _functionBuilders.Add(implementation);
        }

            classBuilder.DeclaredMethods.Add(name, new MethodBuilder(
                name,
                method.Parameters,
                method.ReturnType,
                implementation,
                classBuilder.IsInterface || method.IsAbstract,
                method.IsOverride,
                method.Span,
                classBuilder));
    }

    private void DeclareConstructor(ClassBuilder classBuilder, ConstructorDeclarationSyntax constructor)
    {
        if (classBuilder.IsInterface)
        {
            Report("FLET1419", $"Interface '{classBuilder.Name}' cannot declare a constructor.", constructor.Span);
            return;
        }
        if (classBuilder.Constructor is not null)
        {
            Report("FLET1402", $"Class '{classBuilder.Name}' already has a constructor.", constructor.Span);
            return;
        }

        FunctionBuilder builder = new(
            _functionBuilders.Count,
            $"{classBuilder.Name}.init",
            constructor.Parameters,
            constructor.Body,
            classBuilder.Module,
            declaringClass: classBuilder,
            isConstructor: true);
        ValidateParameters(constructor.Parameters);
        classBuilder.Constructor = builder;
        _functionBuilders.Add(builder);
    }

    private void CompileClassDeclaration(ClassDeclarationSyntax declaration)
    {
        if (_currentFunction is null && _scopes.Count == 1)
            return;

        Report("FLET1401", "Classes are only allowed at module scope.", declaration.Span);
    }

    private void CompileInterfaceDeclaration(InterfaceDeclarationSyntax declaration)
    {
        if (_currentFunction is null && _scopes.Count == 1)
            return;

        Report("FLET1401", "Interfaces are only allowed at module scope.", declaration.Span);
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
        foreach (ParameterSyntax parameter in eventDeclaration.Parameters.Where(parameter => parameter.IsReference))
        {
            Report(
                "FLET1229",
                "Event parameters cannot use ref because the host supplies event values.",
                parameter.Span);
        }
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
                parameter.Type?.Name,
                parameter.IsReference);
            if (!functionScope.TryAdd(parameter.Identifier.Text, symbol))
            {
                Report("FLET1209",
                    $"Parameter '{parameter.Identifier.Text}' is already declared.",
                    parameter.Identifier.Span);
            }
        }

        CompileBlockStatement(function.Body);
        if (function.IsConstructor)
        {
            Emit(OpCode.LoadLocal, 0, function.Body.CloseBraceToken.Span);
        }
        else
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), function.Body.CloseBraceToken.Span);
        }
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

        if (_currentFunction.IsConstructor)
        {
            if (returnStatement.Expression is not null)
            {
                Report("FLET1408", "A constructor cannot return an explicit value.", returnStatement.Expression.Span);
                CompileExpression(returnStatement.Expression);
                Emit(OpCode.Pop, returnStatement.Expression.Span);
            }
            Emit(OpCode.LoadLocal, 0, returnStatement.Span);
            Emit(OpCode.Return, returnStatement.Span);
            return;
        }

        if (returnStatement.Expression is null)
        {
            ValidateReturnType(FletTypeFacts.Null, returnStatement.Span);
            _currentFunction.ObserveReturnType(FletTypeFacts.Void);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), returnStatement.Span);
        }
        else
        {
            string expressionType = InferExpressionType(returnStatement.Expression);
            ValidateReturnType(expressionType, returnStatement.Expression.Span);
            _currentFunction.ObserveReturnType(expressionType);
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
        LoopContext loopContext = PushLoop(loopStart);
        CompileBlockStatement(whileStatement.Body);
        Emit(OpCode.Jump, loopStart, whileStatement.Span);
        PopLoop(loopContext, _instructions.Count);
        PatchJump(jumpToEnd, _instructions.Count);
    }

    private void CompileForStatement(ForStatementSyntax forStatement)
    {
        if (forStatement.Collection is RangeExpressionSyntax range)
        {
            CompileRangeForStatement(forStatement, range);
            return;
        }

        string collectionType = InferExpressionType(forStatement.Collection);
        string runtimeCollectionType = FletTypeFacts.GetRuntimeTypeName(collectionType);
        if (runtimeCollectionType is not FletTypeFacts.Any and not FletTypeFacts.List and not FletTypeFacts.Map)
        {
            Report(
                "FLET1219",
                $"Cannot iterate over '{collectionType}'. A for-in collection must be a List or Map.",
                forStatement.Collection.Span);
        }

        VariableSymbol collection = AllocateTemporary("collection", collectionType);
        VariableSymbol version = AllocateTemporary("version", FletTypeFacts.Int);
        VariableSymbol index = AllocateTemporary("index", FletTypeFacts.Int);

        CompileExpression(forStatement.Collection);
        EmitStore(collection, forStatement.Collection.Span);
        EmitLoad(collection, forStatement.Collection.Span);
        Emit(OpCode.GetIterationVersion, forStatement.Collection.Span);
        EmitStore(version, forStatement.Collection.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(0)), forStatement.ForKeyword.Span);
        EmitStore(index, forStatement.ForKeyword.Span);

        int loopStart = _instructions.Count;
        EmitLoad(index, forStatement.Identifier.Span);
        EmitLoad(collection, forStatement.Collection.Span);
        EmitLoad(version, forStatement.Collection.Span);
        Emit(OpCode.GetIterationCount, forStatement.Collection.Span);
        Emit(OpCode.Less, forStatement.Span);
        int jumpToEnd = EmitJump(OpCode.JumpIfFalse, forStatement.Span);
        LoopContext loopContext = PushLoop();

        Dictionary<string, VariableSymbol> loopScope = new(StringComparer.Ordinal);
        _scopes.Add(loopScope);
        string itemType = FletTypeFacts.TryGetListElementType(collectionType, out string listElementType)
            ? listElementType
            : FletTypeFacts.Any;
        VariableSymbol item = AllocateTemporary("item", itemType);
        loopScope.Add(forStatement.Identifier.Text, item);

        EmitLoad(collection, forStatement.Collection.Span);
        EmitLoad(index, forStatement.Identifier.Span);
        EmitLoad(version, forStatement.Collection.Span);
        Emit(OpCode.GetIterationItem, forStatement.Identifier.Span);
        EmitStore(item, forStatement.Identifier.Span);
        CompileBlockStatement(forStatement.Body);
        _scopes.RemoveAt(_scopes.Count - 1);

        PatchLoopContinues(loopContext, _instructions.Count);
        EmitLoad(index, forStatement.Identifier.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(1)), forStatement.Identifier.Span);
        Emit(OpCode.Add, forStatement.Identifier.Span);
        EmitStore(index, forStatement.Identifier.Span);
        Emit(OpCode.Jump, loopStart, forStatement.Span);
        PopLoop(loopContext, _instructions.Count);
        PatchJump(jumpToEnd, _instructions.Count);
    }

    private void CompileRangeForStatement(ForStatementSyntax forStatement, RangeExpressionSyntax range)
    {
        ValidateRangeExpression(range);
        VariableSymbol index = AllocateTemporary("range-index", FletTypeFacts.Int);
        VariableSymbol end = AllocateTemporary("range-end", FletTypeFacts.Int);
        VariableSymbol step = AllocateTemporary("range-step", FletTypeFacts.Int);

        CompileExpression(range.Start);
        EmitTypeCheck(FletTypeFacts.Int, range.Start.Span);
        EmitStore(index, range.Start.Span);
        CompileExpression(range.End);
        EmitTypeCheck(FletTypeFacts.Int, range.End.Span);
        EmitStore(end, range.End.Span);
        if (range.Step is null)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(1)), range.DotDotToken.Span);
        }
        else
        {
            CompileExpression(range.Step);
            EmitTypeCheck(FletTypeFacts.Int, range.Step.Span);
        }
        Emit(OpCode.CheckRangeStep, range.Step?.Span ?? range.DotDotToken.Span);
        EmitStore(step, range.Step?.Span ?? range.DotDotToken.Span);

        int loopStart = _instructions.Count;
        EmitLoad(step, range.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(0)), range.Span);
        Emit(OpCode.Greater, range.Span);
        int jumpToDescendingCondition = EmitJump(OpCode.JumpIfFalse, range.Span);
        EmitLoad(index, range.Start.Span);
        EmitLoad(end, range.End.Span);
        Emit(OpCode.Less, range.Span);
        int jumpPastCondition = EmitJump(OpCode.Jump, range.Span);
        PatchJump(jumpToDescendingCondition, _instructions.Count);
        EmitLoad(index, range.Start.Span);
        EmitLoad(end, range.End.Span);
        Emit(OpCode.Greater, range.Span);
        PatchJump(jumpPastCondition, _instructions.Count);
        int jumpToEnd = EmitJump(OpCode.JumpIfFalse, forStatement.Span);
        LoopContext loopContext = PushLoop();

        Dictionary<string, VariableSymbol> loopScope = new(StringComparer.Ordinal);
        _scopes.Add(loopScope);
        VariableSymbol item = AllocateTemporary("range-item", FletTypeFacts.Int);
        loopScope.Add(forStatement.Identifier.Text, item);
        EmitLoad(index, forStatement.Identifier.Span);
        EmitStore(item, forStatement.Identifier.Span);
        CompileBlockStatement(forStatement.Body);
        _scopes.RemoveAt(_scopes.Count - 1);

        PatchLoopContinues(loopContext, _instructions.Count);
        EmitLoad(index, forStatement.Identifier.Span);
        EmitLoad(step, range.Span);
        Emit(OpCode.Add, forStatement.Identifier.Span);
        EmitStore(index, forStatement.Identifier.Span);
        Emit(OpCode.Jump, loopStart, forStatement.Span);
        PopLoop(loopContext, _instructions.Count);
        PatchJump(jumpToEnd, _instructions.Count);
    }

    private void CompileBreakStatement(BreakStatementSyntax breakStatement)
    {
        if (_loopContexts.Count == 0)
        {
            Report("FLET1222", "A break statement can only be used inside a loop.", breakStatement.Span);
            return;
        }

        int jump = EmitJump(OpCode.Jump, breakStatement.Span);
        _loopContexts[^1].BreakPatches.Add(jump);
    }

    private void CompileContinueStatement(ContinueStatementSyntax continueStatement)
    {
        if (_loopContexts.Count == 0)
        {
            Report("FLET1223", "A continue statement can only be used inside a loop.", continueStatement.Span);
            return;
        }

        LoopContext loopContext = _loopContexts[^1];
        int jump = EmitJump(OpCode.Jump, continueStatement.Span);
        if (loopContext.ContinueTarget.HasValue)
        {
            PatchJump(jump, loopContext.ContinueTarget.Value);
            return;
        }

        loopContext.ContinuePatches.Add(jump);
    }

    private void ValidateRangeExpression(RangeExpressionSyntax range)
    {
        ValidateRangeInteger(range.Start, "start");
        ValidateRangeInteger(range.End, "end");
        if (range.Step is not null)
            ValidateRangeInteger(range.Step, "step");
        if (range.Step is LiteralExpressionSyntax { Value: long step } && step == 0)
        {
            Report("FLET1221", "A range step cannot be zero.", range.Step.Span);
        }
    }

    private void ValidateRangeInteger(ExpressionSyntax expression, string role)
    {
        string typeName = InferExpressionType(expression);
        if (typeName == FletTypeFacts.Any || FletTypeFacts.IsIntegerType(typeName))
            return;

        Report("FLET1220", $"A range {role} must be an Int, but this expression is '{typeName}'.", expression.Span);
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
            case ReferenceExpressionSyntax reference:
                Report(
                    "FLET1233",
                    "The 'ref' modifier is only valid for a ref function argument.",
                    reference.RefKeyword.Span);
                CompileExpression(reference.Target);
                break;
            case AssignmentExpressionSyntax assignment:
                CompileAssignmentExpression(assignment);
                break;
            case MemberAssignmentExpressionSyntax memberAssignment:
                CompileMemberAssignmentExpression(memberAssignment);
                break;
            case IndexAssignmentExpressionSyntax indexAssignment:
                CompileIndexAssignmentExpression(indexAssignment);
                break;
            case ParenthesizedExpressionSyntax parenthesized:
                CompileExpression(parenthesized.Expression);
                break;
            case MemberAccessExpressionSyntax memberAccess:
                CompileMemberAccessExpression(memberAccess);
                break;
            case IndexExpressionSyntax index:
                CompileIndexExpression(index);
                break;
            case SliceExpressionSyntax slice:
                CompileSliceExpression(slice);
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
            case ListExpressionSyntax list:
                CompileListExpression(list);
                break;
            case MapExpressionSyntax map:
                CompileMapExpression(map);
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
            if (symbol.IsReference)
                Emit(OpCode.LoadReference, name.Span);
            return;
        }

        Report("FLET1202", $"Undefined name '{name.IdentifierToken.Text}'.", name.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), name.Span);
    }

    private void CompileAssignmentExpression(AssignmentExpressionSyntax assignment, bool valueRequired = true)
    {
        string name = assignment.IdentifierToken.Text;
        if (!TryLookupVariable(name, out VariableSymbol? symbol) || symbol is null)
        {
            Report("FLET1202", $"Undefined name '{name}'.", assignment.IdentifierToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }

        if (symbol.IsReadOnly)
            Report("FLET1206", $"Cannot assign to constant '{name}'.", assignment.IdentifierToken.Span);

        if (symbol.IsReference)
            EmitRawLoad(symbol, assignment.Span);

        string assignedType;
        if (assignment.OperatorToken.Kind == SyntaxKind.EqualsToken)
        {
            CompileExpression(assignment.Expression);
            assignedType = InferExpressionType(assignment.Expression);
        }
        else
        {
            BinaryExpressionSyntax binary = CreateCompoundAssignmentExpression(
                new NameExpressionSyntax(assignment.IdentifierToken),
                assignment.OperatorToken,
                assignment.Expression);
            CompileBinaryExpression(binary);
            assignedType = InferBinaryType(binary);
        }

        ValidateTypeCompatibility(
            assignedType,
            symbol.TypeName,
            "variable",
            name,
            assignment.Expression.Span);
        if (symbol.TypeName is not null &&
            (assignedType == FletTypeFacts.Any || RequiresNumericRuntimeTypeCheck(assignedType, symbol.TypeName)))
        {
            EmitTypeCheck(symbol.TypeName!, assignment.IdentifierToken.Span);
        }

        if (symbol.IsReference)
        {
            Emit(valueRequired ? OpCode.StoreReference : OpCode.StoreReferenceDiscard, assignment.Span);
        }
        else
        {
            if (valueRequired)
                Emit(OpCode.Duplicate, assignment.Span);
            OpCode opCode = symbol.Storage == VariableStorage.Local ? OpCode.StoreLocal : OpCode.StoreGlobal;
            Emit(opCode, symbol.Slot, assignment.Span);
        }
    }

    private static BinaryExpressionSyntax CreateCompoundAssignmentExpression(
        ExpressionSyntax target,
        SyntaxToken operatorToken,
        ExpressionSyntax expression)
    {
        SyntaxKind binaryKind = operatorToken.Kind switch
        {
            SyntaxKind.PlusEqualsToken => SyntaxKind.PlusToken,
            SyntaxKind.MinusEqualsToken => SyntaxKind.MinusToken,
            SyntaxKind.StarEqualsToken => SyntaxKind.StarToken,
            SyntaxKind.SlashEqualsToken => SyntaxKind.SlashToken,
            SyntaxKind.PercentEqualsToken => SyntaxKind.PercentToken,
            _ => throw new InvalidOperationException(
                $"Unsupported compound assignment operator '{operatorToken.Kind}'.")
        };
        SyntaxToken binaryToken = new(
            binaryKind,
            operatorToken.Position,
            operatorToken.Text[..1]);
        return new BinaryExpressionSyntax(target, binaryToken, expression);
    }

    private void CompileMemberAssignmentExpression(
        MemberAssignmentExpressionSyntax assignment,
        bool valueRequired = true)
    {
        MemberAccessExpressionSyntax target = assignment.Target;
        if (!TryResolveReceiverClass(target.Receiver, out ClassBuilder? classBuilder) || classBuilder is null)
        {
            CompileReferenceAssignment(
                target,
                assignment.OperatorToken,
                assignment.Expression,
                InferExpressionType(target),
                "property",
                target.NameToken.Text,
                valueRequired);
            return;
        }
        if (!classBuilder.Fields.TryGetValue(target.NameToken.Text, out FieldBuilder? field))
        {
            Report(
                "FLET1403",
                $"Class '{classBuilder.Name}' has no field '{target.NameToken.Text}'.",
                target.NameToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (!CanAccessField(field, classBuilder))
        {
            Report(
                "FLET1411",
                $"Field '{field.Name}' is private to class '{classBuilder.Name}'.",
                target.NameToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (field.IsConst)
        {
            Report("FLET1404", $"Cannot assign to constant field '{field.Name}'.", target.NameToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (field.IsReadOnly && !CanWriteField(field, classBuilder))
        {
            Report(
                "FLET1412",
                $"Readonly field '{field.Name}' can be written only inside class '{classBuilder.Name}'.",
                target.NameToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }

        CompileReferenceAssignment(
            target,
            assignment.OperatorToken,
            assignment.Expression,
            field.TypeName,
            "field",
            field.Name,
            valueRequired);
    }

    private void CompileIndexAssignmentExpression(
        IndexAssignmentExpressionSyntax assignment,
        bool valueRequired = true)
    {
        ValidateIndexType(assignment.Target.Receiver, assignment.Target.Index);
        if (assignment.OperatorToken.Kind == SyntaxKind.EqualsToken)
            ValidateListElementAssignment(assignment.Target.Receiver, assignment.Expression);
        CompileReferenceAssignment(
            assignment.Target,
            assignment.OperatorToken,
            assignment.Expression,
            InferExpressionType(assignment.Target),
            "indexed value",
            "index",
            valueRequired);
    }

    private void CompileReferenceAssignment(
        ExpressionSyntax target,
        SyntaxToken operatorToken,
        ExpressionSyntax expression,
        string? targetType,
        string targetKind,
        string targetName,
        bool valueRequired)
    {
        CompileReferenceTarget(target);
        string assignedType;
        if (operatorToken.Kind == SyntaxKind.EqualsToken)
        {
            CompileExpression(expression);
            assignedType = InferExpressionType(expression);
        }
        else
        {
            Emit(OpCode.Duplicate, target.Span);
            Emit(OpCode.LoadReference, target.Span);
            CompileExpression(expression);
            BinaryExpressionSyntax binary = CreateCompoundAssignmentExpression(target, operatorToken, expression);
            ValidateBinaryOperator(binary);
            EmitBinaryOperator(binary);
            assignedType = InferBinaryType(binary);
        }

        ValidateTypeCompatibility(
            assignedType,
            targetType,
            targetKind,
            targetName,
            expression.Span);
        if (RequiresNumericRuntimeTypeCheck(assignedType, targetType))
            EmitTypeCheck(targetType!, expression.Span);
        Emit(
            valueRequired ? OpCode.StoreReference : OpCode.StoreReferenceDiscard,
            TextSpan.FromBounds(target.Span.Start, expression.Span.End));
    }

    private void CompileIndexExpression(IndexExpressionSyntax index)
    {
        ValidateIndexType(index.Receiver, index.Index);
        CompileExpression(index.Receiver);
        CompileExpression(index.Index);
        Emit(OpCode.GetIndex, index.Span);
    }

    private void CompileSliceExpression(SliceExpressionSyntax slice)
    {
        ValidateSlicePart(slice.Start);
        ValidateSlicePart(slice.End);
        ValidateSlicePart(slice.Step);
        CompileExpression(slice.Receiver);
        CompileOptionalSlicePart(slice.Start, slice.FirstColonToken.Span);
        CompileOptionalSlicePart(slice.End, slice.FirstColonToken.Span);
        CompileOptionalSlicePart(slice.Step, slice.SecondColonToken?.Span ?? slice.FirstColonToken.Span);
        Emit(OpCode.SliceList, slice.Span);
    }

    private void CompileOptionalSlicePart(ExpressionSyntax? expression, TextSpan span)
    {
        if (expression is null)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
            return;
        }

        CompileExpression(expression);
    }

    private void CompileListExpression(ListExpressionSyntax list)
    {
        foreach (ExpressionSyntax element in list.Elements)
        {
            CompileExpression(element);
        }
        Emit(OpCode.CreateList, list.Elements.Count, list.Span);
    }

    private void CompileMapExpression(MapExpressionSyntax map)
    {
        foreach (MapEntrySyntax entry in map.Entries)
        {
            CompileExpression(entry.Key);
            CompileExpression(entry.Value);
        }
        Emit(OpCode.CreateMap, map.Entries.Count, map.Span);
    }

    private void CompileUnaryExpression(UnaryExpressionSyntax unary)
    {
        ValidateUnaryOperator(unary);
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

        ValidateBinaryOperator(binary);
        CompileExpression(binary.Left);
        CompileExpression(binary.Right);

        EmitBinaryOperator(binary);
    }

    private void EmitBinaryOperator(BinaryExpressionSyntax binary)
    {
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

    private void ValidateUnaryOperator(UnaryExpressionSyntax unary)
    {
        if (unary.OperatorToken.Kind != SyntaxKind.MinusToken)
        {
            return;
        }

        string operandType = InferExpressionType(unary.Operand);
        if (operandType == FletTypeFacts.Any || operandType == FletTypeFacts.Number)
        {
            return;
        }
        if (FletTypeFacts.TryGetNumericType(operandType, out FletNumericType? numericType))
        {
            if (numericType!.IsUnsigned)
            {
                Report(
                    "FLET1224",
                    $"Unary '-' cannot be applied to unsigned type '{operandType}'.",
                    unary.Operand.Span);
            }
            return;
        }

        Report(
            "FLET1224",
            $"Unary '-' requires a numeric operand, but found '{operandType}'.",
            unary.Operand.Span);
    }

    private void ValidateBinaryOperator(BinaryExpressionSyntax binary)
    {
        SyntaxKind operatorKind = binary.OperatorToken.Kind;
        if (operatorKind is SyntaxKind.EqualsEqualsToken or SyntaxKind.BangEqualsToken)
        {
            return;
        }

        string leftType = InferExpressionType(binary.Left);
        string rightType = InferExpressionType(binary.Right);
        if (leftType == FletTypeFacts.Any || rightType == FletTypeFacts.Any)
        {
            return;
        }

        bool isValid = operatorKind == SyntaxKind.PlusToken
            ? FletTypeFacts.IsNumericType(leftType) && FletTypeFacts.IsNumericType(rightType) ||
              leftType == FletTypeFacts.String && rightType == FletTypeFacts.String
            : FletTypeFacts.IsNumericType(leftType) && FletTypeFacts.IsNumericType(rightType);
        if (isValid)
        {
            return;
        }

        string message = operatorKind == SyntaxKind.PlusToken
            ? $"Operator '+' requires two numbers or two Strings, but found '{leftType}' and '{rightType}'."
            : $"Operator '{binary.OperatorToken.Text}' requires numeric operands, but found " +
              $"'{leftType}' and '{rightType}'.";
        Report("FLET1224", message, binary.Span);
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
            if (classBuilder.IsInterface)
            {
                Report("FLET1427", $"Interface '{functionName}' cannot be instantiated.", call.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
                return;
            }
            if (classBuilder.IsAbstract)
            {
                Report("FLET1428", $"Abstract class '{functionName}' cannot be instantiated.", call.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
                return;
            }

            FunctionBuilder? constructor = classBuilder.Constructor;
            int parameterCount = constructor?.Parameters.Count ?? 0;
            if (call.Arguments.Count != parameterCount)
            {
                Report(
                    "FLET1205",
                    $"Constructor '{functionName}' expects {parameterCount} argument(s), " +
                    $"but received {call.Arguments.Count}.",
                    call.Span);
            }

            Emit(OpCode.CreateObject, classBuilder.Id, call.Span);
            if (constructor is null)
            {
                foreach (ExpressionSyntax argument in call.Arguments)
                {
                    CompileValueArgument(argument);
                    Emit(OpCode.Pop, argument.Span);
                }
                return;
            }

            CompileFunctionArguments(call, constructor);
            ValidateFunctionArguments(call, constructor);
            _instructions.Add(new Instruction(
                OpCode.CallFlet,
                constructor.Id,
                call.Arguments.Count + 1,
                call.Span,
                _currentModule.Source.SourceIndex));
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

            CompileFunctionArguments(call, fletFunction);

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
            CompileValueArgument(argument);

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
            if (!classBuilder.Fields.TryGetValue(memberAccess.NameToken.Text, out FieldBuilder? field))
            {
                Report(
                    "FLET1403",
                    $"Class '{classBuilder.Name}' has no field '{memberAccess.NameToken.Text}'.",
                    memberAccess.NameToken.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                return;
            }
            if (!CanAccessField(field, classBuilder))
            {
                Report(
                    "FLET1411",
                    $"Field '{field.Name}' is private to class '{classBuilder.Name}'.",
                    memberAccess.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                return;
            }

            CompileExpression(memberAccess.Receiver);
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
        if (memberAccess.Receiver is NameExpressionSyntax { IdentifierToken.Text: "super" })
        {
            CompileSuperMethodCall(call, memberAccess);
            return;
        }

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
        if (!classBuilder.Methods.TryGetValue(memberAccess.NameToken.Text, out MethodBuilder? method))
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
        CompileFunctionArguments(call, method.Parameters);
        ValidateFunctionArguments(call, method.Parameters);
        _instructions.Add(new Instruction(
            OpCode.CallObjectMethod,
            AddConstant(FletValue.FromString(method.Name)),
            call.Arguments.Count,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    private void CompileSuperMethodCall(CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess)
    {
        if (!TryResolveSuperMethod(memberAccess.NameToken.Text, out _, out MethodBuilder? method) ||
            method is null)
        {
            Report(
                "FLET1434",
                $"No inherited method '{memberAccess.NameToken.Text}' is available through super.",
                memberAccess.NameToken.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        if (method.Implementation is null)
        {
            Report(
                "FLET1433",
                $"Cannot call abstract inherited method '{memberAccess.NameToken.Text}' through super.",
                memberAccess.NameToken.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        if (!TryLookupVariable("this", out VariableSymbol? thisSymbol) || thisSymbol is null)
        {
            Report("FLET1434", "The super keyword is only valid inside an instance method.", call.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        EmitLoad(thisSymbol, memberAccess.Receiver.Span);
        CompileFunctionArguments(call, method.Implementation);
        ValidateFunctionArguments(call, method.Implementation);
        _instructions.Add(new Instruction(
            OpCode.CallFlet,
            method.Implementation.Id,
            call.Arguments.Count + 1,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    private void CompileNativeMethodCall(CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess)
    {
        CompileExpression(memberAccess.Receiver);
        foreach (ExpressionSyntax argument in call.Arguments)
            CompileValueArgument(argument);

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

        ValidateNativeMemberArguments(call, candidates);
        ValidateTypedListMemberArguments(call, memberAccess);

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
            case ForStatementSyntax forStatement:
                ValidateRealTimeExpression(forStatement.Collection, visitedFunctions);
                ValidateRealTimeStatement(forStatement.Body, visitedFunctions);
                break;
            case BreakStatementSyntax:
            case ContinueStatementSyntax:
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
            case IndexAssignmentExpressionSyntax assignment:
                ValidateRealTimeExpression(assignment.Target.Receiver, visitedFunctions);
                ValidateRealTimeExpression(assignment.Target.Index, visitedFunctions);
                ValidateRealTimeExpression(assignment.Expression, visitedFunctions);
                if (InferExpressionType(assignment.Target.Receiver) == FletTypeFacts.Map)
                {
                    Report(
                        "FLET5004",
                        "Map insertion may allocate and is not allowed in a real-time callback.",
                        assignment.Span);
                }
                break;
            case ParenthesizedExpressionSyntax parenthesized:
                ValidateRealTimeExpression(parenthesized.Expression, visitedFunctions);
                break;
            case ReferenceExpressionSyntax reference:
                ValidateRealTimeExpression(reference.Target, visitedFunctions);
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
            case IndexExpressionSyntax index:
                ValidateRealTimeExpression(index.Receiver, visitedFunctions);
                ValidateRealTimeExpression(index.Index, visitedFunctions);
                break;
            case SliceExpressionSyntax slice:
                ValidateRealTimeExpression(slice.Receiver, visitedFunctions);
                if (slice.Start is not null)
                    ValidateRealTimeExpression(slice.Start, visitedFunctions);
                if (slice.End is not null)
                    ValidateRealTimeExpression(slice.End, visitedFunctions);
                if (slice.Step is not null)
                    ValidateRealTimeExpression(slice.Step, visitedFunctions);
                Report("FLET5004", "List slicing allocates and is not allowed in a real-time callback.", slice.Span);
                break;
            case RangeExpressionSyntax range:
                ValidateRealTimeExpression(range.Start, visitedFunctions);
                ValidateRealTimeExpression(range.End, visitedFunctions);
                if (range.Step is not null)
                    ValidateRealTimeExpression(range.Step, visitedFunctions);
                break;
            case UnaryExpressionSyntax unary:
                ValidateRealTimeExpression(unary.Operand, visitedFunctions);
                break;
            case BinaryExpressionSyntax binary:
                ValidateRealTimeExpression(binary.Left, visitedFunctions);
                ValidateRealTimeExpression(binary.Right, visitedFunctions);
                if (binary.OperatorToken.Kind is SyntaxKind.EqualsEqualsToken or SyntaxKind.BangEqualsToken &&
                    TryResolveReceiverClass(binary.Left, out ClassBuilder? equalityClass) &&
                    equalityClass is not null &&
                    equalityClass.Methods.TryGetValue("equals", out MethodBuilder? equalsMethod) &&
                    equalsMethod.Implementation is not null)
                {
                    ValidateRealTimeFunction(equalsMethod.Implementation, visitedFunctions);
                }
                break;
            case CallExpressionSyntax call:
                ValidateRealTimeCall(call, visitedFunctions);
                break;
            case ListExpressionSyntax list:
                foreach (ExpressionSyntax element in list.Elements)
                {
                    ValidateRealTimeExpression(element, visitedFunctions);
                }
                Report("FLET5004", "List literals allocate and are not allowed in a real-time callback.", list.Span);
                break;
            case MapExpressionSyntax map:
                foreach (MapEntrySyntax entry in map.Entries)
                {
                    ValidateRealTimeExpression(entry.Key, visitedFunctions);
                    ValidateRealTimeExpression(entry.Value, visitedFunctions);
                }
                Report("FLET5004", "Map literals allocate and are not allowed in a real-time callback.", map.Span);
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
                if (classBuilder.Methods.TryGetValue(memberAccess.NameToken.Text, out MethodBuilder? method) &&
                    method.Implementation is not null)
                {
                    ValidateRealTimeFunction(method.Implementation, visitedFunctions);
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
            ValidateRealTimeFunction(fletFunction, visitedFunctions);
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

    private void ValidateRealTimeFunction(FunctionBuilder function, HashSet<int> visitedFunctions)
    {
        if (!visitedFunctions.Add(function.Id))
            return;

        ModuleState previousModule = _currentModule;
        FunctionBuilder? previousFunction = _currentValidationFunction;
        SetCurrentModule(function.Module);
        _currentValidationFunction = function;
        ValidateRealTimeStatement(function.Body, visitedFunctions);
        SetCurrentModule(previousModule);
        _currentValidationFunction = previousFunction;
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
        string runtimeReceiverType = FletTypeFacts.GetRuntimeTypeName(receiverType);
        return receiverType == FletTypeFacts.Any
            ? candidates
            : candidates.Where(member => member.TypeName == runtimeReceiverType).ToArray();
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
        if (type is null)
            return;

        if (type.BaseName.Length > 0 &&
            !_host.IsKnownType(type.BaseName) &&
            !_currentModule.Classes.ContainsKey(type.BaseName))
        {
            Report("FLET1214", $"Unknown type '{type.BaseName}'.", type.NameToken.Span);
        }

        foreach (TypeReferenceSyntax argument in type.TypeArguments)
            ValidateTypeReference(argument);

        if (type.LessToken is not null &&
            (type.BaseName != FletTypeFacts.List || type.TypeArguments.Count != 1))
        {
            Report(
                "FLET1225",
                $"Type '{type.BaseName}' does not accept {type.TypeArguments.Count} type argument(s).",
                type.Span);
        }
    }

    private bool IsTypeAssignableTo(string sourceTypeName, string targetTypeName)
    {
        if (FletTypeFacts.IsTypeAssignableTo(sourceTypeName, targetTypeName))
            return true;
        if (!_currentModule.Classes.TryGetValue(sourceTypeName, out ClassBuilder? sourceType) &&
            !_currentModule.Classes.TryGetValue(targetTypeName, out _))
        {
            return false;
        }
        if (!_currentModule.Classes.TryGetValue(sourceTypeName, out sourceType))
            return false;
        return string.Equals(sourceType.Name, targetTypeName, StringComparison.Ordinal) ||
            sourceType.ToClass().IsAssignableTo(targetTypeName);
    }

    private void ValidateExpressionType(
        ExpressionSyntax expression,
        TypeReferenceSyntax? targetType,
        string targetKind,
        string targetName)
    {
        if (targetType is null)
            return;

        if (expression is ListExpressionSyntax list &&
            FletTypeFacts.TryGetListElementType(targetType.Name, out string targetElementType))
        {
            foreach (ExpressionSyntax element in list.Elements)
            {
                if (!ValidateNumericLiteralRange(
                        element,
                        targetElementType,
                        "List element",
                        targetName))
                {
                    continue;
                }
                ValidateTypeCompatibility(
                    InferExpressionType(element),
                    targetElementType,
                    "List element",
                    targetName,
                    element.Span);
            }
            return;
        }

        if (!ValidateNumericLiteralRange(expression, targetType.Name, targetKind, targetName))
            return;

        ValidateTypeCompatibility(
            InferExpressionType(expression),
            targetType.Name,
            targetKind,
            targetName,
            expression.Span);
    }

    private bool ValidateNumericLiteralRange(
        ExpressionSyntax expression,
        string targetType,
        string targetKind,
        string targetName)
    {
        if (expression is not LiteralExpressionSyntax { Value: long or double } literal ||
            !FletTypeFacts.TryGetNumericType(targetType, out FletNumericType? numericType))
        {
            return true;
        }

        FletValue value = ToFletValue(literal.Value);
        if (FletTypeFacts.IsValueAssignableTo(value, targetType))
            return true;

        string range = numericType!.IsInteger
            ? $"{numericType.MinimumIntegerValue} to {numericType.MaximumIntegerValue}"
            : $"the finite {numericType.BitWidth}-bit floating-point range";
        Report(
            "FLET1234",
            $"Numeric literal '{value.ToDisplayString()}' is outside the range of {targetKind} " +
            $"'{targetName}' with type '{targetType}' ({range}).",
            expression.Span);
        return false;
    }

    private void ValidateTypeCompatibility(
        string sourceType,
        string? targetType,
        string targetKind,
        string targetName,
        TextSpan span)
    {
        if (targetType is null || IsTypeAssignableTo(sourceType, targetType))
            return;

        Report(
            "FLET1215",
            $"Cannot assign a value of type '{sourceType}' to {targetKind} '{targetName}' of type '{targetType}'.",
            span);
    }

    private static bool RequiresNumericRuntimeTypeCheck(string sourceType, string? targetType) =>
        targetType is not null &&
        sourceType != targetType &&
        FletTypeFacts.IsNumericType(sourceType) &&
        FletTypeFacts.IsNumericType(targetType);

    private void ValidateFunctionArguments(CallExpressionSyntax call, FunctionBuilder function) =>
        ValidateFunctionArguments(call, function.Parameters);

    private void ValidateFunctionArguments(CallExpressionSyntax call, IReadOnlyList<ParameterSyntax> parameters)
    {
        int count = Math.Min(call.Arguments.Count, parameters.Count);
        for (int index = 0; index < count; index++)
        {
            ParameterSyntax parameter = parameters[index];
            ExpressionSyntax argument = call.Arguments[index];
            ExpressionSyntax valueExpression = argument is ReferenceExpressionSyntax reference
                ? reference.Target
                : argument;
            if (parameter.Type is null)
                continue;

            string argumentType = InferExpressionType(valueExpression);
            bool isCompatible = parameter.IsReference
                ? argumentType == FletTypeFacts.Any ||
                  parameter.Type.Name == FletTypeFacts.Any ||
                  argumentType == parameter.Type.Name
                : IsTypeAssignableTo(argumentType, parameter.Type.Name);
            if (isCompatible)
                continue;

            Report(
                parameter.IsReference ? "FLET1230" : "FLET1216",
                parameter.IsReference
                    ? $"Ref parameter '{parameter.Identifier.Text}' expects exactly '{parameter.Type.Name}', " +
                      $"but received '{argumentType}'."
                    : $"Argument for parameter '{parameter.Identifier.Text}' expects '{parameter.Type.Name}', " +
                      $"but received '{argumentType}'.",
                argument.Span);
        }
    }

    private void CompileFunctionArguments(CallExpressionSyntax call, FunctionBuilder function) =>
        CompileFunctionArguments(call, function.Parameters);

    private void CompileFunctionArguments(CallExpressionSyntax call, IReadOnlyList<ParameterSyntax> parameters)
    {
        for (int index = 0; index < call.Arguments.Count; index++)
        {
            ExpressionSyntax argument = call.Arguments[index];
            bool expectsReference = index < parameters.Count && parameters[index].IsReference;
            if (expectsReference)
            {
                if (argument is ReferenceExpressionSyntax reference)
                {
                    CompileReferenceTarget(reference.Target);
                }
                else
                {
                    Report(
                        "FLET1233",
                        $"Parameter '{parameters[index].Identifier.Text}' requires a ref argument.",
                        argument.Span);
                    CompileExpression(argument);
                }
                continue;
            }

            CompileValueArgument(argument);
        }
    }

    private void CompileValueArgument(ExpressionSyntax argument)
    {
        if (argument is ReferenceExpressionSyntax reference)
        {
            Report(
                "FLET1233",
                "A ref argument can only be passed to a ref parameter.",
                reference.RefKeyword.Span);
            CompileExpression(reference.Target);
            return;
        }

        CompileExpression(argument);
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
            if (IsTypeAssignableTo(argumentType, parameter.TypeName))
                continue;

            Report(
                "FLET1216",
                $"Argument for native parameter '{parameter.Name}' expects '{parameter.TypeName}', " +
                $"but received '{argumentType}'.",
                call.Arguments[index].Span);
        }
    }

    private void ValidateNativeMemberArguments(
        CallExpressionSyntax call,
        IReadOnlyList<NativeMemberDescriptor> candidates)
    {
        NativeMemberDescriptor? member = candidates.FirstOrDefault(candidate =>
            call.Arguments.Count >= candidate.MinimumArguments &&
            call.Arguments.Count <= candidate.MaximumArguments &&
            candidate.Interface is not null);
        if (member?.Interface is not FletNativeMemberInterface memberInterface)
        {
            return;
        }

        for (int index = 0; index < call.Arguments.Count; index++)
        {
            int parameterIndex = memberInterface.IsVariadic
                ? Math.Min(index, memberInterface.Parameters.Count - 1)
                : index;
            if ((uint)parameterIndex >= (uint)memberInterface.Parameters.Count)
            {
                break;
            }

            FletNativeParameterInfo parameter = memberInterface.Parameters[parameterIndex];
            string argumentType = InferExpressionType(call.Arguments[index]);
            if (IsTypeAssignableTo(argumentType, parameter.TypeName))
            {
                continue;
            }

            Report(
                "FLET1216",
                $"Argument for member parameter '{parameter.Name}' expects '{parameter.TypeName}', " +
                $"but received '{argumentType}'.",
                call.Arguments[index].Span);
        }
    }

    private void ValidateTypedListMemberArguments(
        CallExpressionSyntax call,
        MemberAccessExpressionSyntax memberAccess)
    {
        if (memberAccess.NameToken.Text != "add" || call.Arguments.Count == 0)
            return;

        ValidateListElementAssignment(memberAccess.Receiver, call.Arguments[0]);
    }

    private void ValidateReturnType(string sourceType, TextSpan span)
    {
        string? returnType = _currentFunction?.ReturnType?.Name;
        if (returnType is null || IsTypeAssignableTo(sourceType, returnType))
            return;

        Report(
            "FLET1217",
            $"Function '{_currentFunction!.Name}' returns '{returnType}', but this expression is '{sourceType}'.",
            span);
    }

    private string InferExpressionType(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal => InferLiteralType(literal.Value),
        ReferenceExpressionSyntax reference => InferExpressionType(reference.Target),
        NameExpressionSyntax name when TryLookupVariable(name.IdentifierToken.Text, out VariableSymbol? symbol) =>
            symbol?.TypeName ?? symbol?.InferredTypeName ?? FletTypeFacts.Any,
        AssignmentExpressionSyntax assignment
            when TryLookupVariable(assignment.IdentifierToken.Text, out VariableSymbol? symbol) =>
            symbol?.TypeName ?? symbol?.InferredTypeName ?? InferExpressionType(assignment.Expression),
        MemberAssignmentExpressionSyntax assignment => InferExpressionType(assignment.Expression),
        IndexAssignmentExpressionSyntax assignment => InferExpressionType(assignment.Expression),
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
        IndexExpressionSyntax index => InferIndexExpressionType(index),
        SliceExpressionSyntax slice => InferSliceExpressionType(slice),
        ListExpressionSyntax list => InferListExpressionType(list),
        MapExpressionSyntax => FletTypeFacts.Map,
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
            if (!CanAccessField(field, classBuilder))
                return FletTypeFacts.Any;
            return field.StaticTypeName;
        }

        string receiverType = InferExpressionType(memberAccess.Receiver);
        string runtimeReceiverType = FletTypeFacts.GetRuntimeTypeName(receiverType);
        if (_host.TryResolveMember(
                runtimeReceiverType,
                memberAccess.NameToken.Text,
                out NativeMemberDescriptor? member) &&
            member?.Kind == NativeMemberKind.Property)
        {
            return member.ReturnTypeName ?? FletTypeFacts.Any;
        }

        return FletTypeFacts.Any;
    }

    private string InferMethodCallType(MemberAccessExpressionSyntax memberAccess)
    {
        if (memberAccess.Receiver is NameExpressionSyntax { IdentifierToken.Text: "super" } &&
            TryResolveSuperMethod(memberAccess.NameToken.Text, out _, out MethodBuilder? superMethod) &&
            superMethod is not null)
        {
            return superMethod.ReturnType?.Name ?? FletTypeFacts.Any;
        }

        if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) &&
            classBuilder is not null &&
            classBuilder.Methods.TryGetValue(memberAccess.NameToken.Text, out MethodBuilder? method))
        {
            return method.ReturnType?.Name ?? FletTypeFacts.Any;
        }

        string receiverType = InferExpressionType(memberAccess.Receiver);
        if (memberAccess.NameToken.Text == "removeAt" &&
            FletTypeFacts.TryGetListElementType(receiverType, out string listElementType))
        {
            return listElementType;
        }

        string runtimeReceiverType = FletTypeFacts.GetRuntimeTypeName(receiverType);
        if (_host.TryResolveMember(
                runtimeReceiverType,
                memberAccess.NameToken.Text,
                out NativeMemberDescriptor? member) &&
            member?.Kind == NativeMemberKind.Method)
        {
            return member.ReturnTypeName ?? FletTypeFacts.Any;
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
        if (FletTypeFacts.TryPromoteNumericTypes(left, right, out FletNumericType? promotedType))
            return FletTypeFacts.GetPromotedTypeName(left, right, promotedType!);
        if (FletTypeFacts.IsNumericType(left) && FletTypeFacts.IsNumericType(right))
            return FletTypeFacts.Number;

        return FletTypeFacts.Any;
    }

    private string InferListExpressionType(ListExpressionSyntax list)
    {
        if (list.Elements.Count == 0)
            return FletTypeFacts.MakeListType(FletTypeFacts.Any);

        string elementType = InferExpressionType(list.Elements[0]);
        for (int index = 1; index < list.Elements.Count; index++)
            elementType = FindCommonListElementType(elementType, InferExpressionType(list.Elements[index]));
        return FletTypeFacts.MakeListType(elementType);
    }

    private static string FindCommonListElementType(string left, string right)
    {
        if (left == right)
            return left;
        if (left == FletTypeFacts.Any || right == FletTypeFacts.Any)
            return FletTypeFacts.Any;
        if (FletTypeFacts.TryPromoteNumericTypes(left, right, out FletNumericType? promotedType))
            return FletTypeFacts.GetPromotedTypeName(left, right, promotedType!);
        if (FletTypeFacts.IsNumericType(left) && FletTypeFacts.IsNumericType(right))
            return FletTypeFacts.Number;
        return FletTypeFacts.Any;
    }

    private string InferIndexExpressionType(IndexExpressionSyntax index)
    {
        string receiverType = InferExpressionType(index.Receiver);
        return FletTypeFacts.TryGetListElementType(receiverType, out string elementType)
            ? elementType
            : FletTypeFacts.Any;
    }

    private string InferSliceExpressionType(SliceExpressionSyntax slice)
    {
        string receiverType = InferExpressionType(slice.Receiver);
        return FletTypeFacts.IsListType(receiverType) ? receiverType : FletTypeFacts.Any;
    }

    private void ValidateIndexType(ExpressionSyntax receiver, ExpressionSyntax index)
    {
        if (!FletTypeFacts.IsListType(InferExpressionType(receiver)))
            return;

        string indexType = InferExpressionType(index);
        if (indexType == FletTypeFacts.Any || FletTypeFacts.IsIntegerType(indexType))
            return;

        Report("FLET1227", $"List index expects 'Int', but received '{indexType}'.", index.Span);
    }

    private void ValidateListElementAssignment(ExpressionSyntax receiver, ExpressionSyntax value)
    {
        string receiverType = InferExpressionType(receiver);
        if (!FletTypeFacts.TryGetListElementType(receiverType, out string elementType) ||
            elementType == FletTypeFacts.Any)
        {
            return;
        }

        string valueType = InferExpressionType(value);
        if (IsTypeAssignableTo(valueType, elementType))
            return;

        Report(
            "FLET1226",
            $"List element expects '{elementType}', but received '{valueType}'.",
            value.Span);
    }

    private void ValidateSlicePart(ExpressionSyntax? expression)
    {
        if (expression is null)
            return;

        string type = InferExpressionType(expression);
        if (type == FletTypeFacts.Any || FletTypeFacts.IsIntegerType(type))
            return;

        Report("FLET1227", $"List slice bounds expect 'Int', but received '{type}'.", expression.Span);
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

    private LoopContext PushLoop(int? continueTarget = null)
    {
        LoopContext loopContext = new(continueTarget);
        _loopContexts.Add(loopContext);
        return loopContext;
    }

    private void PatchLoopContinues(LoopContext loopContext, int continueTarget)
    {
        loopContext.ContinueTarget = continueTarget;
        foreach (int patch in loopContext.ContinuePatches)
            PatchJump(patch, continueTarget);
        loopContext.ContinuePatches.Clear();
    }

    private void PopLoop(LoopContext loopContext, int breakTarget)
    {
        if (loopContext.ContinuePatches.Count > 0 && loopContext.ContinueTarget.HasValue)
            PatchLoopContinues(loopContext, loopContext.ContinueTarget.Value);

        foreach (int patch in loopContext.BreakPatches)
            PatchJump(patch, breakTarget);

        _loopContexts.RemoveAt(_loopContexts.Count - 1);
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

    private VariableSymbol AllocateTemporary(string purpose, string? inferredTypeName)
    {
        int id = _temporaryCounter++;
        if (_currentFunction is not null)
        {
            return new VariableSymbol(
                _currentFunction.NextLocalSlot++,
                false,
                VariableStorage.Local,
                null,
                inferredTypeName);
        }

        int slot = _globalNames.Count;
        _globalNames.Add($"$for:{id}:{purpose}");
        return new VariableSymbol(slot, false, VariableStorage.Global, null, inferredTypeName);
    }

    private void EmitLoad(VariableSymbol symbol, TextSpan span)
    {
        OpCode opCode = symbol.Storage == VariableStorage.Local ? OpCode.LoadLocal : OpCode.LoadGlobal;
        Emit(opCode, symbol.Slot, span);
    }

    private void EmitRawLoad(VariableSymbol symbol, TextSpan span)
    {
        OpCode opCode = symbol.Storage == VariableStorage.Local ? OpCode.LoadLocal : OpCode.LoadGlobal;
        Emit(opCode, symbol.Slot, span);
    }

    private void EmitStore(VariableSymbol symbol, TextSpan span)
    {
        OpCode opCode = symbol.Storage == VariableStorage.Local ? OpCode.StoreLocal : OpCode.StoreGlobal;
        Emit(opCode, symbol.Slot, span);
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

    private bool TryResolveSuperMethod(
        string methodName,
        out ClassBuilder? baseClass,
        out MethodBuilder? method)
    {
        ClassBuilder? declaringClass = _currentFunction?.DeclaringClass ?? _currentValidationFunction?.DeclaringClass;
        baseClass = declaringClass?.BaseClass;
        if (baseClass is null)
        {
            method = null;
            return false;
        }

        return baseClass.Methods.TryGetValue(methodName, out method);
    }

    private bool TryResolveNativeFunction(string name, out NativeFunctionDescriptor? function)
    {
        if (_currentModule.NativeFunctions.TryGetValue(name, out function))
            return true;

        if (!_host.TryResolveFunction(name, out function) || function is null)
            return false;

        if (_currentModule.Source.ExcludedAutoIncludes.Contains(function.ModuleName))
        {
            function = null;
            return false;
        }

        if (_sourceGraph.EnforceAutoIncludes)
        {
            function = null;
            return false;
        }

        return true;
    }

    private void SetCurrentModule(ModuleState module)
    {
        _currentModule = module;
    }

    private static StatementSyntax UnwrapExport(StatementSyntax statement) =>
        statement is ExportDeclarationSyntax export ? export.Declaration : statement;

    private FletExportedGlobal[] BuildExportedGlobals()
    {
        ModuleState entryModule = _modules[_sourceGraph.Entry];
        List<FletExportedGlobal> exports = [];
        foreach (ExportDeclarationSyntax export in
                 _sourceGraph.Entry.SyntaxTree.Root.Statements.OfType<ExportDeclarationSyntax>())
        {
            if (export.Declaration is not VariableDeclarationSyntax variable ||
                !entryModule.GlobalScope.TryGetValue(variable.Identifier.Text, out VariableSymbol? symbol))
            {
                continue;
            }

            exports.Add(new FletExportedGlobal(
                variable.Identifier.Text,
                symbol.Slot,
                symbol.TypeName ?? symbol.InferredTypeName));
        }

        return exports.ToArray();
    }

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
        string? InferredTypeName,
        bool IsReference = false);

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
        ClassBuilder? declaringClass = null,
        bool isConstructor = false)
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

        public bool IsConstructor { get; } = isConstructor;

        public int EntryPoint { get; set; }

        public int LocalCount { get; set; }

        public int NextLocalSlot { get; set; }

        public string InferredReturnTypeName { get; private set; } = FletTypeFacts.Void;

        public void ObserveReturnType(string typeName)
        {
            if (ReturnType is not null || typeName == FletTypeFacts.Null || typeName == FletTypeFacts.Void)
                return;
            if (InferredReturnTypeName == FletTypeFacts.Void)
            {
                InferredReturnTypeName = typeName;
                return;
            }
            if (InferredReturnTypeName == typeName)
                return;
            if (FletTypeFacts.TryPromoteNumericTypes(
                    InferredReturnTypeName,
                    typeName,
                    out FletNumericType? promotedType))
            {
                InferredReturnTypeName = FletTypeFacts.GetPromotedTypeName(
                    InferredReturnTypeName,
                    typeName,
                    promotedType!);
                return;
            }
            InferredReturnTypeName = FletTypeFacts.Any;
        }

        public FletFunction ToFunction()
        {
            IEnumerable<FletParameterInfo> parameters = Parameters.Select(parameter => new FletParameterInfo(
                parameter.Identifier.Text,
                parameter.Type?.Name,
                parameter.IsReference));
            if (DeclaringClass is not null)
                parameters = [new FletParameterInfo("this", DeclaringClass.Name), .. parameters];

            return new FletFunction(
                Name,
                EntryPoint,
                parameters.ToArray(),
                LocalCount,
                IsConstructor ? DeclaringClass!.Name : ReturnType?.Name ?? InferredReturnTypeName);
        }

        public FletEventHandler ToEventHandler() => new(
            EventName ?? throw new InvalidOperationException("The function is not an event handler."),
            Id,
            Parameters.Count,
            EventSpan,
            Module.Source.SourceIndex);
    }

    private sealed class ClassBuilder
    {
        public ClassBuilder(
            int id,
            string name,
            TextSpan nameSpan,
            ModuleState module,
            bool isExported,
            bool isInterface,
            bool isAbstract,
            TypeReferenceSyntax? baseType,
            IReadOnlyList<TypeReferenceSyntax> interfaceTypes)
        {
            Id = id;
            Name = name;
            NameSpan = nameSpan;
            Module = module;
            IsExported = isExported;
            IsInterface = isInterface;
            IsAbstract = isAbstract || isInterface;
            BaseType = baseType;
            InterfaceTypes = interfaceTypes;
        }

        public int Id { get; }

        public string Name { get; }

        public TextSpan NameSpan { get; }

        public ModuleState Module { get; }

        public bool IsExported { get; }

        public bool IsInterface { get; }

        public bool IsAbstract { get; set; }

        public TypeReferenceSyntax? BaseType { get; }

        public IReadOnlyList<TypeReferenceSyntax> InterfaceTypes { get; }

        public ClassBuilder? BaseClass { get; set; }

        public List<ClassBuilder> Interfaces { get; } = [];

        public Dictionary<string, FieldBuilder> DeclaredFields { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, FieldBuilder> Fields { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, MethodBuilder> DeclaredMethods { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, MethodBuilder> Methods { get; } = new(StringComparer.Ordinal);

        public FunctionBuilder? Constructor { get; set; }

        public bool HierarchyResolved { get; set; }

        public bool MembersDeclared { get; set; }

        public FletClass ToClass() => new(
            Id,
            Name,
            IsAbstract,
            IsInterface,
            BaseClass?.Id,
            Interfaces.Select(type => type.Name).ToArray(),
            GetCompatibleClassIds(),
            GetAssignableTypeNames(),
            Fields.Values
                .OrderBy(field => field.Slot)
                .Select(field => new FletField(
                    field.Name,
                    field.TypeName,
                    field.IsConst,
                    field.IsReadOnly,
                    field.IsPrivate,
                    field.DefaultValue))
                .ToArray(),
            Constructor is null
                ? null
                : new FletConstructor(
                    Constructor.Id,
                    Constructor.Parameters.Select(parameter => new FletParameterInfo(
                        parameter.Identifier.Text,
                        parameter.Type?.Name,
                        parameter.IsReference)).ToArray()),
            Methods.Values
                .Select(method => new FletMethod(
                    method.Name,
                    method.Implementation?.Id ?? -1,
                    method.Parameters.Count,
                    method.ReturnType?.Name,
                    method.IsAbstract))
                .ToArray(),
            IsExported);

        private int[] GetCompatibleClassIds()
        {
            List<int> result = [];
            ClassBuilder? current = BaseClass;
            while (current is not null)
            {
                if (!current.IsInterface)
                    result.Add(current.Id);
                current = current.BaseClass;
            }
            return result.ToArray();
        }

        private string[] GetAssignableTypeNames()
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            ClassBuilder? current = this;
            while (current is not null)
            {
                names.Add(current.Name);
                foreach (ClassBuilder interfaceType in current.Interfaces)
                    CollectInterfaceNames(interfaceType, names);
                current = current.BaseClass;
            }
            names.Remove(Name);
            return names.ToArray();
        }

        private static void CollectInterfaceNames(ClassBuilder interfaceType, HashSet<string> names)
        {
            if (!names.Add(interfaceType.Name))
                return;
            foreach (ClassBuilder nested in interfaceType.Interfaces)
                CollectInterfaceNames(nested, names);
        }
    }

    private sealed record MethodBuilder(
        string Name,
        IReadOnlyList<ParameterSyntax> Parameters,
        TypeReferenceSyntax? ReturnType,
        FunctionBuilder? Implementation,
        bool IsAbstract,
        bool IsOverride,
        TextSpan DeclarationSpan,
        ClassBuilder DeclaringType)
    {
        public bool HasImplementation => Implementation is not null;
    }

    private sealed record FieldBuilder(
        int Slot,
        string Name,
        string? TypeName,
        bool IsConst,
        bool IsReadOnly,
        bool IsPrivate,
        FletValue DefaultValue,
        ClassBuilder DeclaringType)
    {
        public string StaticTypeName => TypeName ?? InferLiteralType(DefaultValue);

        private static string InferLiteralType(FletValue value) => FletTypeFacts.GetTypeName(value);
    }

    private bool CanAccessField(FieldBuilder field, ClassBuilder classBuilder) =>
        !field.IsPrivate || ReferenceEquals(_currentFunction?.DeclaringClass, field.DeclaringType);

    private bool CanWriteField(FieldBuilder field, ClassBuilder classBuilder) =>
        !field.IsReadOnly || ReferenceEquals(_currentFunction?.DeclaringClass, field.DeclaringType);

    private sealed class LoopContext(int? continueTarget = null)
    {
        public int? ContinueTarget { get; set; } = continueTarget;

        public List<int> BreakPatches { get; } = [];

        public List<int> ContinuePatches { get; } = [];
    }
}
