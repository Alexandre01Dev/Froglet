using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Lexing;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private readonly SourceModuleGraph _sourceGraph;
    private readonly FletHost _host;
    private readonly DiagnosticBag _diagnostics = new();
    private readonly List<FletValue> _constants = [];
    private readonly List<Instruction> _instructions = [];
    private readonly List<string> _globalNames = [];
    private readonly List<Dictionary<string, VariableSymbol>> _scopes = [];
    private readonly List<List<ExpressionSyntax>> _deferredScopes = [];
    private bool _compilingImportedModuleVariables;
    private readonly Dictionary<SourceModule, ModuleState> _modules = [];
    private readonly List<FunctionBuilder> _functionBuilders = [];
    private readonly List<ClassBuilder> _classBuilders = [];
    private readonly List<EnumBuilder> _enumBuilders = [];
    private readonly List<RecordBuilder> _recordBuilders = [];
    private readonly Dictionary<string, RecordBuilder> _recordsBySignatureName = new(StringComparer.Ordinal);
    private readonly Dictionary<EventContractIdentity, List<FunctionBuilder>> _sourceEventHandlers = [];
    private readonly List<FunctionBuilder> _eventBuilders = [];
    private readonly List<LoopContext> _loopContexts = [];
    private readonly List<BlockStatementSyntax> _finallyScopes = [];
    private ModuleState _currentModule;
    private FunctionBuilder? _currentFunction;
    private FunctionBuilder? _currentValidationFunction;
    private int _catchDepth;
    private int _temporaryCounter;
    internal FletValidationPolicy ValidationPolicy { get; init; } = FletValidationPolicy.Empty;
    private FletValidationPolicy ActiveValidationPolicy =>
        _currentModule.Source.Package is null && _currentModule.Source.GeneratedName is null &&
        (_currentFunction is null || _currentFunction.Body.Span.Start < _currentModule.Source.ValidationSyntaxTree.Text.Length)
            ? ValidationPolicy : FletValidationPolicy.Empty;
    private readonly HashSet<(string File, string Code, TextSpan Span)> _validationFindings = [];

    private string CheckValidationType(ExpressionSyntax expression, string type)
    {
        if (ActiveValidationPolicy.Has("no-any") && expression.Span.End <= _currentModule.Source.ValidationSyntaxTree.Text.Length &&
            ContainsAny(type) &&
            _validationFindings.Add((_currentModule.Source.SyntaxTree.Text.FilePath, "FLINT1002", expression.Span)))
            Report("FLINT1002", $"Expression type '{type}' contains Any; this profile requires a statically known type.",
                expression.Span);
        return type;
    }

    private static bool ContainsAny(string type) =>
        type.Split(['<', '>', ',', '?', '(', ')', ' ', '-'], StringSplitOptions.RemoveEmptyEntries).Contains("Any");

    public BytecodeCompiler(SourceModuleGraph sourceGraph, FletHost host, FletEdition edition)
    {
        _sourceGraph = sourceGraph;
        _host = host;
        _edition = edition;
        foreach (SourceModule sourceModule in sourceGraph.Modules)
            _modules.Add(sourceModule, new ModuleState(sourceModule, _recordsBySignatureName));
        _currentModule = _modules[sourceGraph.Entry];
        _currentGlueStart = GlueStartOf(_currentModule);
    }

    public FletCompilationResult Compile()
    {
        foreach (SourceModule sourceModule in _sourceGraph.Modules)
        {
            if (sourceModule.Package is null && sourceModule.GeneratedName is null)
                _diagnostics.AddRange(ValidationPolicy.CheckSyntax(sourceModule.ValidationSyntaxTree));
        }
        foreach (SourceModule sourceModule in _sourceGraph.Modules)
        {
            SetCurrentModule(_modules[sourceModule]);
            foreach (StatementSyntax statement in sourceModule.SyntaxTree.Root.Statements)
            {
                switch (UnwrapExport(statement))
                {
                    case ClassDeclarationSyntax classDeclaration:
                        PredeclareClass(classDeclaration, statement is ExportDeclarationSyntax);
                        break;
                    case InterfaceDeclarationSyntax interfaceDeclaration:
                        PredeclareInterface(interfaceDeclaration, statement is ExportDeclarationSyntax);
                        break;
                    case EnumDeclarationSyntax enumDeclaration:
                        PredeclareEnum(enumDeclaration, statement is ExportDeclarationSyntax);
                        break;
                    case RecordDeclarationSyntax recordDeclaration:
                        PredeclareRecord(recordDeclaration, statement is ExportDeclarationSyntax);
                        break;
                    case NewtypeDeclarationSyntax newtypeDeclaration:
                        PredeclareNewtype(newtypeDeclaration, statement is ExportDeclarationSyntax);
                        break;
                }
            }
        }

        RegisterBuiltInResultEnum();
        LinkTypeImports();

        foreach (SourceModule sourceModule in _sourceGraph.Modules)
        {
            SetCurrentModule(_modules[sourceModule]);
            foreach (StatementSyntax statement in sourceModule.SyntaxTree.Root.Statements)
            {
                if (UnwrapExport(statement) is EventContractDeclarationSyntax eventContract)
                    DeclareEventContract(eventContract, statement is ExportDeclarationSyntax);
            }
        }

        foreach (SourceModule sourceModule in _sourceGraph.Modules)
        {
            SetCurrentModule(_modules[sourceModule]);
            RefuseGlueNames(sourceModule);
            foreach (StatementSyntax statement in sourceModule.SyntaxTree.Root.Statements)
            {
                StatementSyntax declaration = UnwrapExport(statement);
                switch (declaration)
                {
                    case FunctionDeclarationSyntax function:
                        DeclareFunction(function, statement is ExportDeclarationSyntax);
                        break;
                    case ClassDeclarationSyntax classDeclaration:
                        DeclareClassMembers(classDeclaration);
                        break;
                    case InterfaceDeclarationSyntax interfaceDeclaration:
                        DeclareInterfaceMembers(interfaceDeclaration);
                        break;
                    case EnumDeclarationSyntax enumDeclaration:
                        ValidateEnumDeclaration(enumDeclaration);
                        break;
                    case RecordDeclarationSyntax recordDeclaration:
                        ValidateRecordDeclaration(recordDeclaration);
                        break;
                    case NewtypeDeclarationSyntax newtypeDeclaration:
                        ValidateNewtypeDeclaration(newtypeDeclaration);
                        break;
                    case ExternHandleDeclarationSyntax handle:
                        ValidateExternHandle(handle);
                        break;
                    case ExternConstantDeclarationSyntax constant:
                        DeclareExternConstant(constant);
                        break;
                }
            }
        }

        LinkImports();

        ResolveTypeHierarchies();
        ValidateInheritedValueMethods();
        ValidateOverloadSets();

        SetCurrentModule(_modules[_sourceGraph.Entry]);
        foreach (StatementSyntax statement in _sourceGraph.Entry.SyntaxTree.Root.Statements)
        {
            if (UnwrapExport(statement) is EventDeclarationSyntax eventDeclaration)
                DeclareEvent(eventDeclaration);
        }

        // A module's own variables (never exported) are set before the entry runs, each module after those it
        // imports: their slots are hidden globals, as a block's are. Those whose value is a constant (0, "", [], {})
        // are set first, all modules' together, before any call: a backend keeps a global's declared type only when
        // it is stored before anything could read it (FletWebCompiler, FletCCompiler: GlobalTypesForFunctions).
        foreach (bool constants in new[] { true, false })
        {
            foreach (SourceModule sourceModule in _sourceGraph.Modules.Where(module => !module.IsEntry))
            {
                SetCurrentModule(_modules[sourceModule]);
                _scopes.Add(_currentModule.GlobalScope);
                _deferredScopes.Add([]);
                _compilingImportedModuleVariables = true;
                foreach (StatementSyntax statement in sourceModule.SyntaxTree.Root.Statements)
                {
                    if (UnwrapExport(statement) is ClassDeclarationSyntax classDeclaration)
                    {
                        if (!constants)
                            CompileClassDeclaration(classDeclaration);
                    }
                    else if (statement is VariableDeclarationSyntax moduleVariable &&
                             IsConstantInitializer(moduleVariable.Initializer) == constants)
                    {
                        CompileStatement(moduleVariable);
                    }
                }
                _compilingImportedModuleVariables = false;
                EmitDeferredScope(_deferredScopes[^1]);
                _deferredScopes.RemoveAt(_deferredScopes.Count - 1);
                PopScope();
            }
        }

        SetCurrentModule(_modules[_sourceGraph.Entry]);
        _scopes.Add(_currentModule.GlobalScope);
        _deferredScopes.Add([]);
        foreach (StatementSyntax statement in _sourceGraph.Entry.SyntaxTree.Root.Statements)
            CompileStatement(statement);

        ValidateRealTimeCallbacks();
        EmitDeferredScope(_deferredScopes[^1]);
        Emit(OpCode.Halt, _sourceGraph.Entry.SyntaxTree.Root.EndOfFileToken.Span);

        for (int functionIndex = 0; functionIndex < _functionBuilders.Count; functionIndex++)
            CompileFunction(_functionBuilders[functionIndex]);

        PatchCapturedLoopCells();
        ValidateRealTimeClosureBytecode();
        AnalyzeReferenceAliasLifetimes();
        ValidateWorkerTypePlacements();
        AnalyzeMoves();
        AnalyzeWorkerSpawnSites();

        if (_diagnostics.Count > 0)
            return new FletCompilationResult(null, [.. _diagnostics, .. _warnings], _sourceGraph.Features);

        FletFunction[] functions = _functionBuilders
            .Select(function => function.ToFunction(CreateErasingNormalizer(GetTypeParameterScope(function))))
            .ToArray();
        BytecodeModule module = new(
            _sourceGraph.Sources.ToArray(),
            _constants.ToArray(),
            _instructions.ToArray(),
            _globalNames.ToArray(),
            BuildExportedGlobals(),
            functions,
            _classBuilders.Select(classBuilder => classBuilder.ToClass(EncodeRuntimeTypeName)).ToArray(),
            _enumBuilders.Select(enumBuilder =>
                enumBuilder.ToDefinition(CreateErasingNormalizer(enumBuilder.TypeParameters))).ToArray(),
            _recordBuilders.Select(recordBuilder =>
                recordBuilder.ToDefinition(CreateErasingNormalizer(recordBuilder.TypeParameters))).ToArray(),
            _eventBuilders.Select(function => function.ToEventHandler()).ToArray(),
            _externs.ToArray(),
            BuildDebugInfo(functions))
        {
            NewtypeErasures = BuildNewtypeErasures()
        };
        AnalyzeWorkerStatics(module);
        if (_diagnostics.Count > 0)
            return new FletCompilationResult(null, [.. _diagnostics, .. _warnings], _sourceGraph.Features);
        return new FletCompilationResult(module, _warnings.ToArray(), _sourceGraph.Features);
    }

    private void LinkTypeImports()
    {
        foreach (SourceModule sourceModule in _sourceGraph.Modules)
        {
            ModuleState module = _modules[sourceModule];
            SetCurrentModule(module);
            foreach (ResolvedModuleImport import in sourceModule.Imports.Where(import => import.SourceModule is not null))
            {
                ModuleState target = _modules[import.SourceModule!];
                if (target.LocalNewtypes.TryGetValue(import.SourceSymbolName!, out NewtypeBuilder? importedNewtype))
                {
                    LinkNewtypeImport(module, import, importedNewtype);
                    continue;
                }
                if (target.LocalEnums.TryGetValue(import.SourceSymbolName!, out EnumBuilder? importedEnum))
                {
                    LinkEnumImport(module, import, importedEnum);
                    continue;
                }
                if (target.LocalRecords.TryGetValue(import.SourceSymbolName!, out RecordBuilder? importedRecord))
                {
                    if (module.Classes.ContainsKey(import.LocalName) || module.Enums.ContainsKey(import.LocalName))
                    {
                        Report("FLET1308", $"Import name '{import.LocalName}' conflicts with another symbol.",
                            import.Span);
                        continue;
                    }
                    if (module.Records.TryGetValue(import.LocalName, out RecordBuilder? existingRecord))
                    {
                        if (!ReferenceEquals(existingRecord, importedRecord))
                            Report("FLET1308", $"Import name '{import.LocalName}' conflicts with another symbol.",
                                import.Span);
                        continue;
                    }
                    module.Records.Add(import.LocalName, importedRecord);
                    continue;
                }
                if (!target.LocalClasses.TryGetValue(import.SourceSymbolName!, out ClassBuilder? importedClass))
                    continue;

                ClassBuilder? sameDeclaredName = module.Classes.Values.FirstOrDefault(candidate =>
                    !ReferenceEquals(candidate, importedClass) &&
                    string.Equals(candidate.Name, importedClass.Name, StringComparison.Ordinal));
                if (sameDeclaredName is not null)
                {
                    Report(
                        "FLET1310",
                        $"Type '{importedClass.Name}' conflicts with another imported type of the same name.",
                        import.Span);
                    continue;
                }
                if (module.Records.ContainsKey(import.LocalName))
                {
                    Report("FLET1308", $"Import name '{import.LocalName}' conflicts with another symbol.",
                        import.Span);
                    continue;
                }
                if (module.Classes.TryGetValue(import.LocalName, out ClassBuilder? existing))
                {
                    if (!ReferenceEquals(existing, importedClass))
                    {
                        Report(
                            "FLET1308",
                            $"Import name '{import.LocalName}' conflicts with another symbol.",
                            import.Span);
                    }
                    continue;
                }

                module.Classes.Add(import.LocalName, importedClass);
                importedClass.ImportedTypeNames.Add(import.LocalName);
            }
        }
    }

    private void LinkImports()
    {
        foreach (SourceModule sourceModule in _sourceGraph.Modules)
        {
            ModuleState module = _modules[sourceModule];
            SetCurrentModule(module);
            foreach (string alias in sourceModule.ModuleAliases)
            {
                if (module.Functions.ContainsKey(alias) ||
                    module.NativeFunctions.ContainsKey(alias) ||
                    module.EventContracts.ContainsKey(alias) ||
                    module.Classes.ContainsKey(alias) ||
                    module.Records.ContainsKey(alias))
                {
                    Report("FLET1308", $"Import name '{alias}' conflicts with another symbol.", new TextSpan(0, 0));
                }
            }

            foreach (ResolvedModuleImport import in sourceModule.Imports)
            {
                if (LinkExternConstantImport(module, import))
                    continue;
                if (import.SourceModule is not null)
                {
                    ModuleState sourceTarget = _modules[import.SourceModule];
                    if (sourceTarget.LocalNewtypes.ContainsKey(import.SourceSymbolName!) ||
                        sourceTarget.LocalEnums.ContainsKey(import.SourceSymbolName!))
                        continue;
                    if (sourceTarget.LocalRecords.TryGetValue(
                            import.SourceSymbolName!, out RecordBuilder? importedRecord))
                    {
                        if (module.Records.TryGetValue(import.LocalName, out RecordBuilder? linkedRecord) &&
                            ReferenceEquals(linkedRecord, importedRecord))
                        {
                            continue;
                        }
                        continue;
                    }
                    if (sourceTarget.LocalClasses.TryGetValue(
                            import.SourceSymbolName!,
                            out ClassBuilder? importedClass))
                    {
                        if (module.Classes.TryGetValue(import.LocalName, out ClassBuilder? linkedClass) &&
                            ReferenceEquals(linkedClass, importedClass))
                        {
                            continue;
                        }
                        continue;
                    }
                }

                if (module.Functions.ContainsKey(import.LocalName) ||
                    module.NativeFunctions.ContainsKey(import.LocalName) ||
                    module.EventContracts.ContainsKey(import.LocalName) ||
                    module.Classes.ContainsKey(import.LocalName) ||
                    module.Records.ContainsKey(import.LocalName))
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

                if (import.NativeEvent is not null)
                {
                    NativeEventDescriptor nativeEvent = import.NativeEvent;
                    module.EventContracts.Add(
                        import.LocalName,
                        new EventContractBuilder(
                            import.LocalName,
                            nativeEvent.Parameters.Select(parameter => parameter.TypeName).ToArray(),
                            nativeEvent.IsRealTime,
                            IsNative: true,
                            IsExported: true,
                            DeclaringModule: null,
                            import.Span,
                            new EventContractIdentity()));
                    continue;
                }

                ModuleState target = _modules[import.SourceModule!];
                if (target.LocalFunctions.TryGetValue(import.SourceSymbolName!, out FunctionBuilder? function))
                {
                    module.Functions.Add(import.LocalName, function);
                    continue;
                }

                EventContractBuilder eventContract = target.LocalEventContracts[import.SourceSymbolName!];
                module.EventContracts.Add(import.LocalName, eventContract with { Name = import.LocalName });
            }
        }
    }

    private void CompileStatement(StatementSyntax statement)
    {
        if (IsSequencePointStatement(statement))
            MarkSequencePoint(statement.Span);

        switch (statement)
        {
            case ExtensionDeclarationSyntax or AnnotationStatementSyntax:
                // The lowering boundary must eliminate every extension node; reaching one here is
                // an internal pipeline failure, never a user error.
                Report(
                    "FLET1717",
                    "Internal error: an extension syntax node survived the lowering boundary.",
                    statement.Span);
                break;
            case ImportDeclarationSyntax:
            case IncludeDeclarationSyntax:
            case UseDeclarationSyntax:
            case InteropDirectiveSyntax:
            case ForeignImportDeclarationSyntax:
                if (_currentFunction is not null || _scopes.Count != 1)
                {
                    Report(
                        "FLET1309",
                        "Imports, includes, and feature uses are only allowed at module scope.",
                        statement.Span);
                }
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
            case EnumDeclarationSyntax:
                break;
            case RecordDeclarationSyntax recordDeclaration:
                if (_currentFunction is not null || _scopes.Count != 1)
                    Report("FLET1270", "Record declarations are only allowed at module scope.", recordDeclaration.Span);
                break;
            case NewtypeDeclarationSyntax newtypeDeclaration:
                if (_currentFunction is not null || _scopes.Count != 1)
                    Report("FLET1288", "Newtype declarations are only allowed at module scope.", newtypeDeclaration.Span);
                break;
            case ExternHandleDeclarationSyntax:
            case ExternConstantDeclarationSyntax:
                // Declared with the module (BytecodeCompiler.ExternBlocks.cs); only a block at module scope has them.
                break;
            case ExternBlockSyntax block:
                Report("FLET1854",
                    $"An extern block (extern \"{block.LibraryName}\" {{ ... }}) must be declared at module scope, not " +
                    "inside a function or block.",
                    TextSpan.FromBounds(block.ExternKeyword.Span.Start, block.OpenBraceToken.Span.End));
                break;
            case EventContractDeclarationSyntax eventContract:
                CompileEventContractDeclaration(eventContract);
                break;
            case EmitStatementSyntax emitStatement:
                CompileEmitStatement(emitStatement);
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
            case MatchStatementSyntax match:
                CompileMatch(match.Subject, match.Arms, match.Span, valueRequired: false);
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
            case DeferStatementSyntax deferStatement:
                CompileDeferStatement(deferStatement);
                break;
            case UsingStatementSyntax usingStatement:
                CompileUsingStatement(usingStatement);
                break;
            case TryStatementSyntax tryStatement:
                CompileTryStatement(tryStatement);
                break;
            case ThrowStatementSyntax throwStatement:
                CompileThrowStatement(throwStatement);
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
                if (TryCompileLoweredAsyncStatement(statement))
                    break;
                Report("FLET9001", $"Unsupported statement node '{statement.Kind}'.", statement.Span);
                break;
        }
    }

    private void CompileExpressionStatement(ExpressionStatementSyntax statement)
    {
        if (ActiveValidationPolicy.Has("must-use-result") &&
            FletTypeFacts.TryGetResultTypes(InferExpressionType(statement.Expression), out _, out _))
            Report("FLINT1006", "A Result must be handled or propagated, not discarded.", statement.Expression.Span);
        if (_childAccumulator is not null)
        {
            CompileChildExpression(statement);
            return;
        }
        ValidateDiscardedPersistentUpdate(statement);
        ReportIgnoredFuture(statement.Expression);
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
        MarkExpressionValuePoints(statement);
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
        bool conflictsWithModuleAlias = _currentModule.Source.ModuleAliases.Contains(name);
        if (currentScope.ContainsKey(name) || conflictsWithModuleAlias)
        {
            if (conflictsWithModuleAlias)
                Report("FLET1308", $"Import name '{name}' conflicts with another symbol.", variable.Identifier.Span);
            else
                Report("FLET1201", $"Variable '{name}' is already declared.", variable.Identifier.Span);
            CompileVariableInitializer(variable);
            Emit(OpCode.Pop, variable.Span);
            return;
        }

        string inferredExpressionType = CompileVariableInitializer(variable);
        if (variable.Type is not null)
            EmitTypeCheck(variable.Type, variable.Identifier.Span);

        bool isReadOnly = variable.Keyword?.Kind == SyntaxKind.ConstKeyword;
        LengthUnit? knownLengthUnit = isReadOnly && variable.Initializer is not null &&
            TryGetKnownLengthUnit(variable.Initializer, out LengthUnit literalUnit)
                ? literalUnit
                : null;
        string? typeName = variable.Type?.Name;
        if (typeName == FletTypeFacts.List && FletTypeFacts.IsListType(inferredExpressionType))
            typeName = inferredExpressionType;
        bool isKnownReferenceType = _currentModule.Classes.ContainsKey(inferredExpressionType) ||
            TryResolveRecord(FletTypeFacts.GetNonNullableTypeName(inferredExpressionType), out _) ||
            TryResolveEnum(inferredExpressionType, out _) ||
            IsTypeParameterInScope(inferredExpressionType) ||
            TryResolveNewtype(inferredExpressionType, out _) ||
            _host.IsKnownType(inferredExpressionType) && !FletTypeFacts.IsBuiltIn(inferredExpressionType) ||
            // A native handle that may be absent (std.dom's Element?, from getElementById): kept, so that a variable
            // declared from it reaches its members.
            FletTypeFacts.IsNullableType(inferredExpressionType) &&
            _host.IsKnownType(FletTypeFacts.GetNonNullableTypeName(inferredExpressionType)) &&
            !FletTypeFacts.IsBuiltIn(FletTypeFacts.GetNonNullableTypeName(inferredExpressionType)) ||
            inferredExpressionType == FletTypeFacts.String ||
            FletTypeFacts.IsFunctionType(inferredExpressionType) ||
            FletTypeFacts.IsListType(inferredExpressionType) ||
            FletTypeFacts.IsMapType(inferredExpressionType) ||
            FletTypeFacts.IsElementCollectionType(inferredExpressionType) ||
            FletTypeFacts.TryGetKeyedCollectionType(inferredExpressionType, out _, out _, out _) ||
            FletTypeFacts.TryGetOptionalValueType(inferredExpressionType, out _) ||
            FletTypeFacts.IsFutureTypeName(inferredExpressionType) ||
            FletTypeFacts.IsSharedWorkerTypeName(inferredExpressionType) ||
            inferredExpressionType == FletTypeFacts.WorkerStep;
        // A .fletx state or derived value keeps the type of its first value, whatever it is: markup shows it by its
        // type ({count}), where an ordinary variable declared without a type keeps no Int, Float or Bool.
        bool isState = variable.Keyword?.Value is FletStateMarker.State or FletStateMarker.Derived &&
            inferredExpressionType != FletTypeFacts.Any;
        string? inferredTypeName = isKnownReferenceType || isState || IsDimensionalType(inferredExpressionType) ||
            inferredExpressionType == FletTypeFacts.LengthUnit
                ? inferredExpressionType
                : null;
        EmitCopyIfStruct(SelectCopyType(typeName ?? inferredTypeName, inferredExpressionType), variable.Span);
        if (_currentFunction is not null)
        {
            int localSlot = _currentFunction.NextLocalSlot++;
            // The type every store into the slot is checked against, which a closure's cell keeps (FLETC1511).
            if ((typeName ?? (isReadOnly ? inferredTypeName : null)) is { } declaredType)
                _currentFunction.DeclaredLocalTypes[localSlot] = declaredType;
            currentScope.Add(name, new VariableSymbol(
                localSlot,
                isReadOnly,
                VariableStorage.Local,
                typeName,
                inferredTypeName,
                KnownLengthUnit: knownLengthUnit,
                MarkupType: MarkupConstantTypeOf(isReadOnly, typeName ?? inferredTypeName, inferredExpressionType)));
            ReserveFreshLoopCell(currentScope[name], variable.Span);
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
            inferredTypeName,
            KnownLengthUnit: knownLengthUnit,
            MarkupType: MarkupConstantTypeOf(isReadOnly, typeName ?? inferredTypeName, inferredExpressionType));
        currentScope.Add(name, symbol);
        _globalNames.Add(isTopLevel && !_compilingImportedModuleVariables ? name : $"$local:{slot}:{name}");
        if (_loopContexts.Count > 0)
            ReserveFreshLoopCell(symbol, variable.Span, includeGlobal: true);
        Emit(OpCode.StoreGlobal, slot, variable.Span);
    }

    /// <summary>A value that reads nothing and calls nothing: a literal, its negation, a list or map of those.</summary>
    private static bool IsConstantInitializer(ExpressionSyntax? value) => value switch
    {
        LiteralExpressionSyntax => true,
        UnaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.MinusToken, Operand: LiteralExpressionSyntax } => true,
        ListExpressionSyntax list => list.Elements.All(IsConstantInitializer),
        MapExpressionSyntax map => map.Entries.All(entry => IsConstantInitializer(entry.Key) && IsConstantInitializer(entry.Value)),
        _ => false
    };

    private string CompileVariableInitializer(VariableDeclarationSyntax variable)
    {
        if (variable.Initializer is ExpressionSyntax initializer)
        {
            CompileExpression(initializer, variable.Type?.Name);
            ValidateExpressionType(initializer, variable.Type, "variable", variable.Identifier.Text);
            return InferExpressionType(initializer);
        }

        if (variable.IsReference)
        {
            Report("FLET1228", "A ref alias requires an initializer.", variable.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), variable.Span);
            return FletTypeFacts.Null;
        }
        if (variable.Keyword?.Kind == SyntaxKind.ConstKeyword)
        {
            Report("FLET1234", $"Constant '{variable.Identifier.Text}' requires an initializer.", variable.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), variable.Span);
            return FletTypeFacts.Null;
        }
        if (variable.Type is null)
        {
            Report(
                "FLET1234",
                $"Variable '{variable.Identifier.Text}' requires a type when it has no initializer.",
                variable.Identifier.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), variable.Span);
            return FletTypeFacts.Null;
        }

        return CompileDefaultValue(variable.Type, variable.Identifier.Span, "variable", variable.Identifier.Text);
    }

    private string CompileDefaultValue(
        TypeReferenceSyntax type,
        TextSpan span,
        string targetKind,
        string targetName)
    {
        string typeName = type.Name;
        if (FletTypeFacts.IsNullableType(typeName))
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
            return FletTypeFacts.Null;
        }

        string baseTypeName = FletTypeFacts.GetNonNullableTypeName(typeName);
        if (FletTypeFacts.TryGetNumericType(baseTypeName, out FletNumericType? numericType))
        {
            FletValue zero = numericType!.IsFloatingPoint
                ? FletValue.FromFloat(0)
                : FletValue.FromInteger(0);
            Emit(OpCode.LoadConstant, AddConstant(zero), span);
            return baseTypeName;
        }
        if (baseTypeName is FletTypeFacts.Duration or FletTypeFacts.Angle)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromFloat(0)), span);
            return baseTypeName;
        }
        if (baseTypeName == FletTypeFacts.Length)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromLength(default)), span);
            return baseTypeName;
        }
        if (baseTypeName == FletTypeFacts.Bool)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.False), span);
            return FletTypeFacts.Bool;
        }
        if (FletTypeFacts.IsListType(baseTypeName))
        {
            Emit(OpCode.CreateList, 0, span);
            TagCreatedListForm(EncodeRuntimeTypeName(_currentModule, baseTypeName));
            return baseTypeName;
        }
        if (FletTypeFacts.IsMapType(baseTypeName))
        {
            Emit(OpCode.CreateMap, 0, span);
            return baseTypeName;
        }
        if (TryEmitEmptyElementCollection(baseTypeName, span))
            return baseTypeName;
        if (TryResolveClass(baseTypeName, out ClassBuilder? classBuilder) && classBuilder is not null &&
            classBuilder.CanDefaultConstruct)
        {
            Emit(OpCode.CreateObject, classBuilder.Id, span);
            if (classBuilder.DefaultConstructor is { } defaultConstructor)
            {
                _instructions.Add(new Instruction(
                    OpCode.CallFlet,
                    defaultConstructor.Id,
                    1,
                    span,
                    _currentModule.Source.SourceIndex));
            }
            return classBuilder.Name;
        }

        Report(
            "FLET1234",
            $"{targetKind} '{targetName}' of type '{typeName}' requires an initializer or an optional type.",
            span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
        return FletTypeFacts.Null;
    }

    private void CompileReferenceVariableDeclaration(VariableDeclarationSyntax variable)
    {
        if (variable.Initializer is null)
        {
            CompileVariableInitializer(variable);
            Emit(OpCode.Pop, variable.Span);
            return;
        }

        string name = variable.Identifier.Text;
        Dictionary<string, VariableSymbol> currentScope = _scopes[^1];
        bool conflictsWithModuleAlias = _currentModule.Source.ModuleAliases.Contains(name);
        if (currentScope.ContainsKey(name) || conflictsWithModuleAlias)
        {
            if (conflictsWithModuleAlias)
                Report("FLET1308", $"Import name '{name}' conflicts with another symbol.", variable.Identifier.Span);
            else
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

        RefPath? aliasTarget = ResolveReferenceAliasTarget(variable.Initializer);
        CompileReferenceTarget(variable.Initializer);
        int localSlot = _currentFunction.NextLocalSlot++;
        string? typeName = declaredType ?? (targetType == FletTypeFacts.Any ? null : targetType);
        VariableSymbol alias = new(
            localSlot,
            false,
            VariableStorage.Local,
            typeName,
            typeName,
            true);
        currentScope.Add(name, alias);
        RegisterReferenceAlias(alias, aliasTarget);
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

            OpCode opCode = symbol.Storage switch
            {
                VariableStorage.Local => OpCode.CreateLocalReference,
                VariableStorage.Upvalue => OpCode.CreateUpvalueReference,
                _ => OpCode.CreateGlobalReference
            };
            Emit(opCode, symbol.Slot, name.Span);
            return;
        }

        if (target is MemberAccessExpressionSyntax memberAccess)
        {
            if (memberAccess.IsSafe)
            {
                Report("FLET1244", "A safe member access cannot be used as a ref target.", memberAccess.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                return;
            }
            ValidateNonNullableReceiver(memberAccess);
            if (TryRejectNewtypeMemberAssignment(memberAccess))
            {
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                return;
            }
            if (TryResolveReceiverRecord(memberAccess.Receiver, out RecordBuilder? recordBuilder) &&
                recordBuilder is not null)
            {
                Report("FLET1274", "Immutable record fields cannot be passed by ref.", memberAccess.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                return;
            }
            if (TryResolveTypeReceiver(memberAccess.Receiver, out ClassBuilder? staticType) && staticType is not null)
            {
                if (!staticType.StaticFields.TryGetValue(memberAccess.NameToken.Text, out FieldBuilder? staticField))
                {
                    Report("FLET1438", $"Type '{staticType.Name}' has no static field '{memberAccess.NameToken.Text}'.",
                        memberAccess.NameToken.Span);
                    Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                    return;
                }
                if (staticField.IsConst || staticField.IsReadOnly && !CanWriteField(staticField, staticType))
                {
                    Report("FLET1231", $"Cannot reference static field '{staticType.Name}.{staticField.Name}'.",
                        memberAccess.Span);
                    Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                    return;
                }
                Emit(OpCode.CreateGlobalReference, staticField.GlobalSlot, memberAccess.Span);
                return;
            }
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
                if (RejectWriteThroughView(memberAccess))
                {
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
            if (index.IsSafe)
            {
                Report("FLET1244", "A safe index access cannot be used as a ref target.", index.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), index.Span);
                return;
            }
            ValidateReadOnlyIndexWrite(index.Receiver, index.Span);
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

    private void DeclareFunction(FunctionDeclarationSyntax function, bool isExported = false)
    {
        string name = function.Identifier.Text;
        if (IsDeclaredUserTypeName(_currentModule, name))
        {
            Report("FLET1207", $"Function '{name}' conflicts with an existing function or type.",
                function.Identifier.Span);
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
        if (function.IsExtern)
        {
            if (!TryDeclareLoweredExtern(function, isExported))
                DeclareExternFunction(function, isExported);
            return;
        }
        if (!function.HasBody)
        {
            Report("FLET1417", $"Function '{name}' requires a body.", function.Span);
            return;
        }

        (TypeReferenceSyntax? effectiveReturnType, BlockStatementSyntax? effectiveBody) = PrepareFunctionSignature(
            function.IsAsync, function.ReturnType, function.Body, name, function.Span);
        FunctionBuilder builder = new(
            _functionBuilders.Count,
            function.Identifier.Text,
            function.Parameters,
            effectiveBody!,
            _currentModule,
            effectiveReturnType)
        {
            IsExported = isExported,
            DeclarationSpan = function.Identifier.Span
        };
        IReadOnlyList<string> typeParameters =
            ValidateTypeParameterList(function.TypeParameters, $"function '{name}'");
        if (typeParameters.Count > 0)
            _functionTypeParameters[builder] = typeParameters;
        EnterTypeParameterScope(typeParameters);
        ValidateParameters(function.Parameters);
        ValidateParameterDefaults(function.Parameters, allowDefaults: true);
        ValidateTypeReference(function.ReturnType);
        LeaveTypeParameterScope();
        if (!TryJoinFunctionOverloads(function, builder))
        {
            _functionTypeParameters.Remove(builder);
            return;
        }
        _functionBuilders.Add(builder);
    }

    private void PredeclareClass(ClassDeclarationSyntax declaration, bool isExported)
    {
        string name = declaration.Identifier.Text;
        if (name == FletTypeFacts.Result)
        {
            Report("FLET1257", "Result is a built-in type and cannot be declared by user code.",
                declaration.Identifier.Span);
            return;
        }
        if (IsDeclaredUserTypeName(_currentModule, name))
        {
            Report("FLET1402", $"Type '{name}' is already declared.", declaration.Identifier.Span);
            return;
        }

        ClassBuilder builder = new(
            _classBuilders.Count,
            name,
            declaration.Identifier.Span,
            _currentModule,
            isExported,
            isInterface: false,
            isStruct: declaration.IsStruct,
            declaration.IsAbstract,
            declaration.BaseType,
            declaration.InterfaceTypes);
        _currentModule.Classes.Add(name, builder);
        _currentModule.LocalClasses.Add(name, builder);
        _classBuilders.Add(builder);
    }

    private void PredeclareInterface(InterfaceDeclarationSyntax declaration, bool isExported)
    {
        string name = declaration.Identifier.Text;
        if (name == FletTypeFacts.Result)
        {
            Report("FLET1257", "Result is a built-in type and cannot be declared by user code.",
                declaration.Identifier.Span);
            return;
        }
        if (IsDeclaredUserTypeName(_currentModule, name))
        {
            Report("FLET1402", $"Type '{name}' is already declared.", declaration.Identifier.Span);
            return;
        }

        ClassBuilder builder = new(
            _classBuilders.Count,
            name,
            declaration.Identifier.Span,
            _currentModule,
            isExported,
            isInterface: true,
            isStruct: false,
            isAbstract: true,
            baseType: null,
            declaration.BaseInterfaces);
        _currentModule.Classes.Add(name, builder);
        _currentModule.LocalClasses.Add(name, builder);
        _classBuilders.Add(builder);
    }

    private void DeclareClassMembers(ClassDeclarationSyntax declaration)
    {
        if (!_currentModule.Classes.TryGetValue(declaration.Identifier.Text, out ClassBuilder? classBuilder))
            return;
        classBuilder.MembersDeclared = true;

        if (declaration.IsStruct && declaration.ExtendsKeyword is not null)
            Report("FLET1436", $"Struct '{classBuilder.Name}' cannot extend a class.", declaration.ExtendsKeyword.Span);
        if (declaration.IsStruct && declaration.IsAbstract)
            Report("FLET1436", $"Struct '{classBuilder.Name}' cannot be abstract.", declaration.Span);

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
        ValidateRequiredFieldInitialization(classBuilder);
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
                if (method.Identifier.Text is "equals" or "hashCode")
                {
                    Report(
                        "FLET1440",
                        $"Interface '{interfaceBuilder.Name}' cannot declare value method contract " +
                        $"'{method.Identifier.Text}'; equals and hashCode belong to concrete classes and structs.",
                        method.Identifier.Span);
                    continue;
                }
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
        foreach (FunctionDeclarationSyntax method in declaration.Members
                     .OfType<FunctionDeclarationSyntax>()
                     .Where(method => !method.IsStatic))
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

    /// <summary>
    /// Equality hooks are final across a hierarchy: once a base class declares equals/hashCode,
    /// derived classes cannot redeclare them, because a narrowed or replaced equality contract
    /// would make base-typed comparisons, List searches, and Map keys asymmetric. toString remains
    /// overridable with its exact signature.
    /// </summary>
    private void ValidateInheritedValueMethods()
    {
        foreach (ClassBuilder classBuilder in _classBuilders.Where(builder => !builder.IsInterface))
        {
            foreach (string hookName in EqualityHookNames)
            {
                if (!classBuilder.DeclaredMethods.TryGetValue(hookName, out MethodBuilder? declared))
                    continue;

                for (ClassBuilder? ancestor = classBuilder.BaseClass;
                     ancestor is not null;
                     ancestor = ancestor.BaseClass)
                {
                    if (!EqualityHookNames.Any(ancestor.DeclaredMethods.ContainsKey))
                        continue;

                    Report(
                        "FLET1439",
                        $"Class '{classBuilder.Name}' cannot redeclare value method '{hookName}'; equals and " +
                        $"hashCode are final once declared by base class '{ancestor.Name}'.",
                        declared.DeclarationSpan);
                    break;
                }
            }
        }
    }

    private static readonly string[] EqualityHookNames = ["equals", "hashCode"];

    private void ValidateRequiredFieldInitialization(ClassBuilder classBuilder)
    {
        HashSet<string> requiredFields = classBuilder.DeclaredFields.Values
            .Where(field => field.RequiresConstructorInitialization)
            .Select(field => field.Name)
            .ToHashSet(StringComparer.Ordinal);
        if (requiredFields.Count == 0)
            return;

        if (!classBuilder.AllConstructors.Any())
        {
            if (IsDeclaredErrorSubclass(classBuilder))
                return;
            foreach (FieldBuilder field in classBuilder.DeclaredFields.Values
                         .Where(field => field.RequiresConstructorInitialization))
            {
                Report(
                    "FLET1433",
                    $"Field '{classBuilder.Name}.{field.Name}' requires an initializer or an init() assignment.",
                    classBuilder.NameSpan);
            }
            return;
        }

        foreach (FunctionBuilder constructor in classBuilder.AllConstructors)
        {
            ConstructorFlow flow = ControlFlowAnalyzer.AnalyzeConstructorStatements(
                constructor.Body.Statements,
                [new HashSet<string>(StringComparer.Ordinal)],
                requiredFields);
            foreach (FieldBuilder field in classBuilder.DeclaredFields.Values
                         .Where(field => field.RequiresConstructorInitialization))
            {
                bool missingOnAnyExit = flow.Continuing.Any(state => !state.Contains(field.Name)) ||
                    flow.Returning.Any(state => !state.Contains(field.Name));
                if (!missingOnAnyExit)
                    continue;

                Report(
                    "FLET1433",
                    $"Constructor '{DescribeConstructor(constructor)}' must initialize field '{field.Name}' on " +
                    "every path.",
                    constructor.Body.Span);
            }
        }
    }

    /// <summary>How a constructor is named in messages: <c>Point.init</c> or <c>Point.polar</c>.</summary>
    private static string DescribeConstructor(FunctionBuilder constructor) =>
        $"{constructor.DeclaringClass!.Name}.{constructor.ConstructorName ?? "init"}";

    private static bool IsDeclaredErrorSubclass(ClassBuilder classBuilder)
    {
        HashSet<string> visited = new(StringComparer.Ordinal);
        ClassBuilder? current = classBuilder;
        while (current?.BaseType is not null && visited.Add(current.Name))
        {
            if (current.BaseType.Name == FletTypeFacts.Error)
                return true;
            current.Module.Classes.TryGetValue(current.BaseType.Name, out current);
        }
        return false;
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

        if (classBuilder.BaseType is not null && classBuilder.IsStruct)
        {
            // The declaration diagnostic is emitted while members are declared.
        }
        else if (classBuilder.BaseType is not null)
        {
            if (classBuilder.BaseType.Name == FletTypeFacts.Error)
            {
                classBuilder.ExtendsBuiltInError = true;
            }
            else if (!classBuilder.Module.Classes.TryGetValue(classBuilder.BaseType.Name, out ClassBuilder? baseClass))
            {
                Report("FLET1421", $"Unknown base class '{classBuilder.BaseType.Name}'.", classBuilder.BaseType.Span);
            }
            else if (baseClass!.IsInterface)
            {
                Report(
                    "FLET1422",
                    $"Type '{classBuilder.BaseType.Name}' is an interface and cannot be extended as a class.",
                    classBuilder.BaseType.Span);
            }
            else
            {
                ResolveTypeHierarchy(baseClass, visiting);
                classBuilder.BaseClass = baseClass;
                classBuilder.ExtendsBuiltInError = baseClass.ExtendsBuiltInError;
            }
        }

        classBuilder.Interfaces.Clear();
        foreach (TypeReferenceSyntax interfaceType in classBuilder.InterfaceTypes)
        {
            if (interfaceType.Name == FletTypeFacts.Disposable)
            {
                classBuilder.ImplementsBuiltInDisposable = true;
                continue;
            }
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
        if (classBuilder.BaseClass?.ImplementsBuiltInDisposable == true)
            classBuilder.ImplementsBuiltInDisposable = true;

        classBuilder.Fields.Clear();
        classBuilder.Methods.Clear();
        classBuilder.StaticFields.Clear();
        classBuilder.StaticMethods.Clear();

        if (classBuilder.ExtendsBuiltInError && classBuilder.BaseClass is null)
            AddBuiltInErrorFields(classBuilder);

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

        foreach ((string name, FieldBuilder field) in classBuilder.DeclaredStaticFields)
        {
            if (classBuilder.StaticFields.ContainsKey(name) || classBuilder.StaticMethods.ContainsKey(name))
            {
                Report("FLET1402", $"Static member '{name}' is already declared.", classBuilder.NameSpan);
                continue;
            }
            classBuilder.StaticFields.Add(name, field);
        }

        foreach ((string name, List<MethodBuilder> group) in classBuilder.DeclaredMethodGroups)
        {
            if (classBuilder.Fields.ContainsKey(name))
            {
                Report("FLET1402", $"Class member '{name}' is already declared.", group[0].DeclarationSpan);
                continue;
            }

            List<MethodBuilder> inherited = FindMethods(classBuilder.Methods, name);
            foreach (MethodBuilder method in group)
                DeclareMethodInTable(classBuilder, name, group, inherited, method);
        }

        foreach ((string name, List<MethodBuilder> group) in classBuilder.DeclaredStaticMethodGroups)
        {
            if (classBuilder.StaticFields.ContainsKey(name))
            {
                Report("FLET1402", $"Static member '{name}' is already declared.", group[0].DeclarationSpan);
                continue;
            }
            foreach (MethodBuilder method in group)
            {
                method.RuntimeName = group.Count == 1 ? name : OverloadName(name, method.Parameters);
                if (method.Implementation is not null)
                    method.Implementation.Name = $"{classBuilder.Name}.{method.RuntimeName}";
                classBuilder.StaticMethods[method.RuntimeName] = method;
            }
        }

        if (!classBuilder.IsInterface && !classBuilder.IsAbstract)
        {
            foreach (MethodBuilder method in classBuilder.Methods.Values)
            {
                if (!method.IsAbstract)
                    continue;
                // A same-named method with other parameters is an overload, not the implementation: say so.
                List<MethodBuilder> lookalikes = classBuilder.DeclaredMethodGroups.GetValueOrDefault(method.Name) ?? [];
                Report(
                    "FLET1426",
                    $"Class '{classBuilder.Name}' must implement abstract method '{method.Name}'." +
                    (lookalikes.Count == 0
                        ? string.Empty
                        : $" '{classBuilder.Name}." +
                          $"{DescribeOverload(method.Name, lookalikes[0].Parameters, classBuilder.Module)}' is a new " +
                          "overload, not an implementation, because its parameters differ from " +
                          $"'{DescribeOverload(method.Name, method.Parameters, method.DeclaringType.Module)}'."),
                    classBuilder.NameSpan);
            }

            if (classBuilder.ImplementsBuiltInDisposable &&
                (!classBuilder.Methods.TryGetValue("dispose", out MethodBuilder? disposeMethod) ||
                 disposeMethod.Parameters.Count != 0 || disposeMethod.IsAbstract))
            {
                Report(
                    "FLET1435",
                    $"Class '{classBuilder.Name}' implements Disposable and must define dispose() with no parameters.",
                    classBuilder.NameSpan);
            }
        }

        classBuilder.HierarchyResolved = true;
        visiting.Remove(classBuilder.Id);
    }

    /// <summary>
    /// Puts one declared method in its class's method table. An inherited method with exactly its parameter types is
    /// overridden and lends its dispatch name; otherwise the method is a new overload, plain-named only when no other
    /// method of that name is visible in the class. Whether it overlaps an inherited one is checked once every
    /// hierarchy is known (<see cref="ValidateOverloadSets"/>).
    /// </summary>
    private void DeclareMethodInTable(
        ClassBuilder classBuilder, string name, List<MethodBuilder> group, List<MethodBuilder> inherited,
        MethodBuilder method)
    {
        MethodBuilder? overridden = inherited.FirstOrDefault(candidate => HaveSameParameterTypes(
            candidate.Parameters, candidate.DeclaringType.Module, method.Parameters, method.DeclaringType.Module));
        if (overridden is not null)
        {
            if (!HaveMatchingSignatures(overridden, method))
            {
                Report(
                    "FLET1425",
                    $"Method '{classBuilder.Name}.{name}' must match the inherited signature.",
                    method.DeclarationSpan);
            }
            method.Overridden = overridden;
            method.RuntimeName = overridden.RuntimeName;
        }
        else
        {
            if (method.IsOverride && inherited.Count == 0)
            {
                Report(
                    "FLET1430",
                    $"Method '{classBuilder.Name}.{name}' is marked override but no inherited method was found.",
                    method.DeclarationSpan);
            }
            else if (method.IsOverride)
            {
                Report(
                    "FLET1425",
                    $"Method '{classBuilder.Name}.{name}' must match the inherited signature: it is marked override, " +
                    "but no inherited overload has its parameter types (" +
                    string.Join("; ", inherited.Select(candidate =>
                        $"{candidate.DeclaringType.Name}.{DescribeOverload(name, candidate.Parameters, candidate.DeclaringType.Module)}")) +
                    ").",
                    method.DeclarationSpan);
            }
            method.RuntimeName = group.Count == 1 && inherited.Count == 0
                ? name
                : OverloadName(name, method.Parameters);
            if (classBuilder.Methods.TryGetValue(method.RuntimeName, out MethodBuilder? taken) &&
                !ReferenceEquals(taken, method))
            {
                Report(
                    "FLET1425",
                    $"Method '{classBuilder.Name}.{name}' must match the inherited signature.",
                    method.DeclarationSpan);
            }
        }

        if (method.Implementation is not null)
            method.Implementation.Name = $"{classBuilder.Name}.{method.RuntimeName}";
        classBuilder.Methods[method.RuntimeName] = method;
    }

    private static void AddBuiltInErrorFields(ClassBuilder classBuilder)
    {
        Add("code", FletValue.FromString(classBuilder.Name));
        Add("message", FletValue.FromString(classBuilder.Name));
        Add("filePath", FletValue.FromString(string.Empty));
        return;

        void Add(string name, FletValue defaultValue)
        {
            classBuilder.Fields.Add(name, new FieldBuilder(
                classBuilder.Fields.Count,
                name,
                FletTypeFacts.String,
                false,
                true,
                false,
                defaultValue,
                FletFieldDefaultKind.Value,
                false,
                classBuilder,
                false,
                -1));
        }
    }

    private void MergeInterfaceMethods(ClassBuilder classBuilder, ClassBuilder interfaceType)
    {
        foreach (MethodBuilder method in interfaceType.Methods.Values)
        {
            if (classBuilder.Methods.TryGetValue(method.RuntimeName, out MethodBuilder? existing))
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

            classBuilder.Methods.Add(method.RuntimeName, method);
        }
    }

    private static bool HaveMatchingSignatures(MethodBuilder left, MethodBuilder right)
    {
        if (left.Parameters.Count != right.Parameters.Count ||
            !HaveMatchingTypeNames(left.DeclaringType.Module, left.ReturnType?.Name ?? FletTypeFacts.Any,
                right.DeclaringType.Module, right.ReturnType?.Name ?? FletTypeFacts.Any))
        {
            return false;
        }

        for (int index = 0; index < left.Parameters.Count; index++)
        {
            ParameterSyntax leftParameter = left.Parameters[index];
            ParameterSyntax rightParameter = right.Parameters[index];
            if (leftParameter.IsReference != rightParameter.IsReference ||
                !HaveMatchingTypeNames(left.DeclaringType.Module,
                    leftParameter.Type?.Name ?? FletTypeFacts.Any,
                    right.DeclaringType.Module,
                    rightParameter.Type?.Name ?? FletTypeFacts.Any))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HaveMatchingTypeNames(
        ModuleState leftModule, string leftTypeName, ModuleState rightModule, string rightTypeName)
    {
        bool leftNullable = FletTypeFacts.IsNullableType(leftTypeName);
        bool rightNullable = FletTypeFacts.IsNullableType(rightTypeName);
        if (leftNullable != rightNullable)
            return false;
        string leftType = FletTypeFacts.GetNonNullableTypeName(leftTypeName);
        string rightType = FletTypeFacts.GetNonNullableTypeName(rightTypeName);

        bool leftIsRecord = leftModule.Records.TryGetValue(leftType, out RecordBuilder? leftRecord);
        bool rightIsRecord = rightModule.Records.TryGetValue(rightType, out RecordBuilder? rightRecord);
        if (leftIsRecord || rightIsRecord)
            return leftIsRecord && rightIsRecord && ReferenceEquals(leftRecord, rightRecord);

        if (FletTypeFacts.TryGetFunctionType(leftType, out string[] leftParameters, out string leftReturn) &&
            FletTypeFacts.TryGetFunctionType(rightType, out string[] rightParameters, out string rightReturn))
        {
            return leftParameters.Length == rightParameters.Length &&
                leftParameters.Select((parameter, index) => HaveMatchingTypeNames(
                    leftModule, parameter, rightModule, rightParameters[index])).All(matches => matches) &&
                HaveMatchingTypeNames(leftModule, leftReturn, rightModule, rightReturn);
        }

        int leftGenericStart = leftType.IndexOf('<');
        int rightGenericStart = rightType.IndexOf('<');
        if (leftGenericStart > 0 || rightGenericStart > 0)
        {
            if (leftGenericStart <= 0 || rightGenericStart <= 0 ||
                !string.Equals(leftType[..leftGenericStart], rightType[..rightGenericStart], StringComparison.Ordinal))
            {
                return false;
            }
            string[] leftArguments = TypeAnalysisFacts.SplitTypeArguments(leftType[(leftGenericStart + 1)..^1]);
            string[] rightArguments = TypeAnalysisFacts.SplitTypeArguments(rightType[(rightGenericStart + 1)..^1]);
            return leftArguments.Length == rightArguments.Length &&
                leftArguments.Select((argument, index) => HaveMatchingTypeNames(
                    leftModule, argument, rightModule, rightArguments[index])).All(matches => matches);
        }

        return string.Equals(leftType, rightType, StringComparison.Ordinal);
    }

    private void DeclareField(ClassBuilder classBuilder, VariableDeclarationSyntax field)
    {
        if (classBuilder.IsInterface)
        {
            Report("FLET1414", $"Interface '{classBuilder.Name}' cannot declare fields.", field.Span);
            return;
        }

        string name = field.Identifier.Text;
        if (classBuilder.DeclaredFields.ContainsKey(name) || classBuilder.DeclaredMethods.ContainsKey(name) ||
            classBuilder.DeclaredStaticFields.ContainsKey(name) || classBuilder.DeclaredStaticMethods.ContainsKey(name) ||
            classBuilder.NamedConstructors.ContainsKey(name))
        {
            Report("FLET1402", $"Class member '{name}' is already declared.", field.Identifier.Span);
            return;
        }

        ValidateTypeReference(field.Type);
        bool hasDefaultValue = TryGetFieldDefault(
            field.Initializer,
            field.Type,
            out FletValue defaultValue,
            out FletFieldDefaultKind defaultKind);
        if (field.Initializer is not null && !hasDefaultValue)
        {
            Report(
                "FLET1405",
                "Class field defaults must be literals or empty collection expressions.",
                field.Initializer.Span);
        }
        if (field.Initializer is ExpressionSyntax initializer)
            ValidateExpressionType(initializer, field.Type, "field", name);
        if (field.Keyword?.Kind == SyntaxKind.ConstKeyword && field.IsReadonly)
        {
            Report(
                "FLET1413",
                $"Field '{name}' cannot be both const and readonly.",
                field.Span);
        }

        string? typeName = field.Type?.Name;
        if (typeName is null)
        {
            typeName = defaultKind switch
            {
                FletFieldDefaultKind.EmptyList => FletTypeFacts.List,
                FletFieldDefaultKind.EmptyMap => FletTypeFacts.Map,
                _ => null
            };
        }

        FieldBuilder builder = new(
            field.IsStatic ? -1 : classBuilder.Fields.Count,
            name,
            typeName,
            field.Keyword?.Kind == SyntaxKind.ConstKeyword,
            field.IsReadonly,
            field.IsPrivate,
            defaultValue,
            defaultKind,
            !hasDefaultValue,
            classBuilder,
            field.IsStatic,
            field.IsStatic ? AllocateStaticFieldSlot(classBuilder, name) : -1);
        (field.IsStatic ? classBuilder.DeclaredStaticFields : classBuilder.DeclaredFields).Add(name, builder);
    }

    private void DeclareMethod(ClassBuilder classBuilder, FunctionDeclarationSyntax method)
    {
        string name = method.Identifier.Text;
        Dictionary<string, List<MethodBuilder>> groups = method.IsStatic
            ? classBuilder.DeclaredStaticMethodGroups
            : classBuilder.DeclaredMethodGroups;
        Dictionary<string, List<MethodBuilder>> otherGroups = method.IsStatic
            ? classBuilder.DeclaredMethodGroups
            : classBuilder.DeclaredStaticMethodGroups;
        if (classBuilder.DeclaredFields.ContainsKey(name) || otherGroups.ContainsKey(name) ||
            classBuilder.DeclaredStaticFields.ContainsKey(name) || classBuilder.NamedConstructors.ContainsKey(name))
        {
            Report("FLET1402", $"Class member '{name}' is already declared.", method.Identifier.Span);
            return;
        }
        if (groups.TryGetValue(name, out List<MethodBuilder>? existingGroup))
        {
            if (NonOverloadableMethods.Contains(name))
            {
                Report("FLET1444",
                    $"Method '{classBuilder.Name}.{name}' is a value hook the runtime finds by name, so it cannot " +
                    "be overloaded.",
                    method.Identifier.Span);
                return;
            }
            MethodBuilder? same = existingGroup.FirstOrDefault(candidate => HaveSameParameterTypes(
                candidate.Parameters, classBuilder.Module, method.Parameters, classBuilder.Module));
            if (same is not null)
            {
                Report("FLET1402",
                    $"Class member '{classBuilder.Name}.{DescribeOverload(name, method.Parameters, classBuilder.Module)}' " +
                    $"is already declared with these parameter types (line {LineOf(classBuilder.Module, same.DeclarationSpan)}).",
                    method.Identifier.Span);
                return;
            }
        }
        RejectTypeParameterList(method.TypeParameters, $"Method '{classBuilder.Name}.{name}'");
        ValidateParameters(method.Parameters);
        ValidateParameterDefaults(method.Parameters, allowDefaults: true);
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
        if (method.IsStatic && (method.IsAbstract || method.IsOverride || classBuilder.IsInterface))
            Report("FLET1437", $"Static method '{classBuilder.Name}.{name}' cannot be abstract or override.", method.Span);

        (TypeReferenceSyntax? methodReturnType, BlockStatementSyntax? methodBody) = PrepareFunctionSignature(
            method.IsAsync, method.ReturnType, method.Body, $"{classBuilder.Name}.{name}", method.Span);
        FunctionBuilder? implementation = null;
        if (method.HasBody)
        {
            implementation = new FunctionBuilder(
                _functionBuilders.Count,
                $"{classBuilder.Name}.{name}",
                method.Parameters,
                methodBody!,
                classBuilder.Module,
                methodReturnType,
                declaringClass: classBuilder,
                isStatic: method.IsStatic);
            _functionBuilders.Add(implementation);
        }

        MethodBuilder declared = new(
            name,
            method.Parameters,
            methodReturnType,
            implementation,
            classBuilder.IsInterface || method.IsAbstract,
            method.IsOverride,
            method.IsStatic,
            method.Span,
            classBuilder);
        if (!groups.TryGetValue(name, out List<MethodBuilder>? group))
        {
            group = [];
            groups.Add(name, group);
            (method.IsStatic ? classBuilder.DeclaredStaticMethods : classBuilder.DeclaredMethods).Add(name, declared);
        }
        group.Add(declared);
    }

    private void DeclareConstructor(ClassBuilder classBuilder, ConstructorDeclarationSyntax constructor)
    {
        if (classBuilder.IsInterface)
        {
            Report("FLET1419", $"Interface '{classBuilder.Name}' cannot declare a constructor.", constructor.Span);
            return;
        }
        string? constructorName = constructor.NameToken?.Text;
        List<FunctionBuilder>? existing = constructorName is null
            ? classBuilder.UnnamedConstructors
            : classBuilder.NamedConstructors.GetValueOrDefault(constructorName);
        if (existing?.FirstOrDefault(candidate => HaveSameParameterTypes(
                candidate.Parameters, classBuilder.Module, constructor.Parameters, classBuilder.Module)) is { } same)
        {
            string shown = $"{classBuilder.Name}.{constructorName ?? "init"}";
            Report("FLET1402",
                $"Constructor '{DescribeOverload(shown, constructor.Parameters, classBuilder.Module)}' is already " +
                $"declared with these parameter types (line {LineOf(classBuilder.Module, same.DeclarationSpan)}).",
                constructor.NameToken?.Span ?? constructor.InitKeyword.Span);
            return;
        }
        if (constructorName is not null && existing is null)
        {
            if (classBuilder.DeclaredFields.ContainsKey(constructorName) ||
                classBuilder.DeclaredMethods.ContainsKey(constructorName) ||
                classBuilder.DeclaredStaticFields.ContainsKey(constructorName) ||
                classBuilder.DeclaredStaticMethods.ContainsKey(constructorName))
            {
                Report("FLET1402",
                    $"Named constructor '{classBuilder.Name}.{constructorName}' conflicts with a member of the " +
                    "same name; named constructors share the class's static namespace.",
                    constructor.NameToken!.Span);
                return;
            }
        }

        FunctionBuilder builder = new(
            _functionBuilders.Count,
            $"{classBuilder.Name}.{constructorName ?? "init"}",
            constructor.Parameters,
            constructor.Body,
            classBuilder.Module,
            declaringClass: classBuilder,
            isConstructor: true)
        {
            ConstructorName = constructorName,
            DeclarationSpan = constructor.NameToken?.Span ?? constructor.InitKeyword.Span
        };
        ValidateParameters(constructor.Parameters);
        ValidateParameterDefaults(constructor.Parameters, allowDefaults: true);
        if (existing is null)
        {
            existing = [];
            classBuilder.NamedConstructors.Add(constructorName!, existing);
        }
        existing.Add(builder);
        RenameOverloadedFunctions(existing, $"{classBuilder.Name}.", constructorName ?? "init");
        _functionBuilders.Add(builder);
    }

    private int AllocateStaticFieldSlot(ClassBuilder classBuilder, string fieldName)
    {
        int slot = _globalNames.Count;
        _globalNames.Add($"{classBuilder.Name}.{fieldName}");
        return slot;
    }

    private void CompileClassDeclaration(ClassDeclarationSyntax declaration)
    {
        if (_currentFunction is null && _scopes.Count == 1)
        {
            if (!TryResolveClass(declaration.Identifier.Text, out ClassBuilder? classBuilder) || classBuilder is null)
                return;
            foreach (VariableDeclarationSyntax field in declaration.Members
                         .OfType<VariableDeclarationSyntax>()
                         .Where(field => field.IsStatic))
            {
                if (!classBuilder.StaticFields.TryGetValue(field.Identifier.Text, out FieldBuilder? fieldBuilder))
                    continue;
                string sourceType = CompileVariableInitializer(field);
                if (field.Type is not null)
                    EmitTypeCheck(field.Type, field.Identifier.Span);
                EmitCopyIfStruct(SelectCopyType(field.Type?.Name, sourceType), field.Span);
                Emit(OpCode.StoreGlobal, fieldBuilder.GlobalSlot, field.Span);
            }
            return;
        }

        Report("FLET1401", "Classes are only allowed at module scope.", declaration.Span);
    }

    private void CompileInterfaceDeclaration(InterfaceDeclarationSyntax declaration)
    {
        if (_currentFunction is null && _scopes.Count == 1)
            return;

        Report("FLET1401", "Interfaces are only allowed at module scope.", declaration.Span);
    }

    private void DeclareEventContract(EventContractDeclarationSyntax declaration, bool isExported)
    {
        string name = declaration.Identifier.Text;
        if (_currentModule.LocalEventContracts.ContainsKey(name) || _host.TryResolveEvent(name, out _))
        {
            Report("FLET1260", $"Event contract '{name}' is already declared.", declaration.Span);
            return;
        }

        HashSet<string> parameterNames = new(StringComparer.Ordinal);
        List<string> parameterTypes = [];
        foreach (ParameterSyntax parameter in declaration.Parameters)
        {
            if (!parameterNames.Add(parameter.Identifier.Text))
            {
                Report(
                    "FLET1209",
                    $"Parameter '{parameter.Identifier.Text}' is already declared.",
                    parameter.Identifier.Span);
            }
            if (parameter.IsReference)
            {
                Report("FLET1229", "Event parameters cannot use ref.", parameter.Span);
            }
            if (parameter.Type is null)
            {
                Report(
                    "FLET1261",
                    $"Event parameter '{parameter.Identifier.Text}' requires a type.",
                    parameter.Span);
                parameterTypes.Add(FletTypeFacts.Any);
                continue;
            }

            ValidateTypeReference(parameter.Type);
            parameterTypes.Add(parameter.Type.Name);
        }

        EventContractBuilder contract = new(
            name,
            parameterTypes,
            IsRealTime: false,
            IsNative: false,
            isExported,
            _currentModule,
            declaration.Span,
            new EventContractIdentity());
        _currentModule.LocalEventContracts.Add(name, contract);
        _currentModule.EventContracts.Add(name, contract);
    }

    private void DeclareEvent(EventDeclarationSyntax eventDeclaration)
    {
        string eventName = eventDeclaration.EventName;
        EventContractBuilder? contract = ResolveEventContract(eventName);
        if (contract is null)
        {
            Report(
                "FLET1262",
                $"Event '{eventName}' is not declared by Froglet source or an enabled native module.",
                eventDeclaration.Span);
        }

        IReadOnlyList<string> parameterTypes = ResolveEventHandlerParameterTypes(eventDeclaration, contract);
        if (eventDeclaration.IsAsync && contract?.IsRealTime == true)
        {
            Report("FLET1967",
                $"Event '{eventName}' runs in real time, so its handler cannot be async: a real-time handler " +
                "finishes within its frame.", eventDeclaration.AsyncKeyword!.Span);
        }
        (TypeReferenceSyntax? handlerReturnType, BlockStatementSyntax? handlerBody) = PrepareFunctionSignature(
            eventDeclaration.IsAsync, null, eventDeclaration.Body, $"<event {eventName}>", eventDeclaration.Span,
            isEventHandler: true);
        FunctionBuilder builder = new(
            _functionBuilders.Count,
            $"<event {eventName}>",
            eventDeclaration.Parameters,
            handlerBody!,
            _currentModule,
            handlerReturnType,
            eventName: eventName,
            eventSpan: eventDeclaration.Span,
            isRealTime: contract?.IsRealTime ?? false,
            parameterTypeNames: parameterTypes.Select(typeName => (string?)typeName).ToArray());
        ValidateParameters(eventDeclaration.Parameters);
        ValidateParameterDefaults(eventDeclaration.Parameters, allowDefaults: false);
        foreach (ParameterSyntax parameter in eventDeclaration.Parameters.Where(parameter => parameter.IsReference))
        {
            Report(
                "FLET1229",
                "Event parameters cannot use ref because the host supplies event values.",
                parameter.Span);
        }
        if (contract is not null && !contract.IsNative)
        {
            if (!_sourceEventHandlers.TryGetValue(
                    contract.Identity,
                    out List<FunctionBuilder>? handlers))
            {
                handlers = [];
                _sourceEventHandlers.Add(contract.Identity, handlers);
            }
            handlers.Add(builder);
        }
        _eventBuilders.Add(builder);
        _functionBuilders.Add(builder);
    }

    private List<string> ResolveEventHandlerParameterTypes(
        EventDeclarationSyntax declaration,
        EventContractBuilder? contract)
    {
        if (contract is not null && declaration.Parameters.Count != contract.ParameterTypes.Count)
        {
            Report(
                "FLET1263",
                $"Event '{contract.Name}' expects {contract.ParameterTypes.Count} parameter(s), " +
                $"but the handler declares {declaration.Parameters.Count}.",
                declaration.Span);
        }

        List<string> parameterTypes = [];
        for (int index = 0; index < declaration.Parameters.Count; index++)
        {
            ParameterSyntax parameter = declaration.Parameters[index];
            string? contractType = contract is not null && index < contract.ParameterTypes.Count
                ? contract.ParameterTypes[index]
                : null;
            // The contract names its types as its declaring module does; the handler sees them as this module does.
            if (contractType is not null && contract!.DeclaringModule is { } declaringModule)
                contractType = ResolveVisibleTypeName(declaringModule, contractType);
            if (parameter.Type is not null && contractType is not null &&
                ResolveVisibleTypeName(_currentModule, parameter.Type.Name) != contractType)
            {
                Report(
                    "FLET1264",
                    $"Event parameter '{parameter.Identifier.Text}' expects '{contractType}', " +
                    $"but the handler declares '{parameter.Type.Name}'.",
                    parameter.Type.Span);
            }
            parameterTypes.Add(parameter.Type?.Name ?? contractType ?? FletTypeFacts.Any);
        }
        return parameterTypes;
    }

    private EventContractBuilder? ResolveEventContract(string name)
    {
        if (_currentModule.EventContracts.TryGetValue(name, out EventContractBuilder? sourceContract))
            return sourceContract;
        if (_host.TryResolveEvent(name, out NativeEventDescriptor? nativeEvent) && nativeEvent is not null)
        {
            return new EventContractBuilder(
                nativeEvent.Name,
                nativeEvent.Parameters.Select(parameter => parameter.TypeName).ToArray(),
                nativeEvent.IsRealTime,
                IsNative: true,
                IsExported: true,
                DeclaringModule: null,
                default,
                new EventContractIdentity());
        }
        if (string.Equals(name, "runtime.error", StringComparison.Ordinal))
        {
            return new EventContractBuilder(
                name,
                [FletTypeFacts.Error],
                IsRealTime: false,
                IsNative: true,
                IsExported: true,
                DeclaringModule: null,
                default,
                new EventContractIdentity());
        }
        return null;
    }

    private void CompileEventContractDeclaration(EventContractDeclarationSyntax declaration)
    {
        if (_currentFunction is null && _scopes.Count == 1)
            return;

        Report("FLET1212", "Event contracts are only allowed at module scope.", declaration.Span);
    }

    private void CompileEmitStatement(EmitStatementSyntax statement)
    {
        EventContractBuilder? contract = ResolveEventContract(statement.EventName);
        if (contract is null)
        {
            Report("FLET1262", $"Event '{statement.EventName}' is not declared.", statement.Span);
            CompileAndDiscardEventArguments(statement.Arguments);
            return;
        }
        if (contract.IsNative)
        {
            Report(
                "FLET1265",
                $"Native event '{statement.EventName}' can only be emitted by its host module.",
                statement.Span);
            CompileAndDiscardEventArguments(statement.Arguments);
            return;
        }
        if (!ReferenceEquals(contract.DeclaringModule, _currentModule))
        {
            Report(
                "FLET1267",
                $"Event '{statement.EventName}' can only be emitted by its declaring module.",
                statement.Span);
            CompileAndDiscardEventArguments(statement.Arguments);
            return;
        }
        if (statement.Arguments.Count != contract.ParameterTypes.Count)
        {
            Report(
                "FLET1263",
                $"Event '{statement.EventName}' expects {contract.ParameterTypes.Count} argument(s), " +
                $"but received {statement.Arguments.Count}.",
                statement.Span);
        }

        int count = Math.Min(statement.Arguments.Count, contract.ParameterTypes.Count);
        List<VariableSymbol> argumentTemporaries = [];
        for (int index = 0; index < statement.Arguments.Count; index++)
        {
            ExpressionSyntax argument = statement.Arguments[index];
            string argumentType = InferExpressionType(argument);
            CompileValueArgument(argument);
            string temporaryType = argumentType;
            if (index < count)
            {
                string targetType = contract.ParameterTypes[index];
                ValidateTypeCompatibility(
                    argumentType,
                    targetType,
                    "event parameter",
                    $"argument {index + 1}",
                    argument.Span);
                EmitTypeCheck(targetType, argument.Span);
                temporaryType = targetType;
            }

            VariableSymbol temporary = AllocateTemporary("event-argument", temporaryType);
            EmitStore(temporary, argument.Span);
            argumentTemporaries.Add(temporary);
        }

        if (_sourceEventHandlers.TryGetValue(contract.Identity, out List<FunctionBuilder>? handlers))
        {
            foreach (FunctionBuilder handler in handlers)
            {
                foreach (VariableSymbol temporary in argumentTemporaries)
                    EmitLoad(temporary, statement.Span);

                _instructions.Add(new Instruction(
                    OpCode.CallFlet,
                    handler.Id,
                    statement.Arguments.Count,
                    statement.Span,
                    _currentModule.Source.SourceIndex));
                Emit(OpCode.Pop, statement.Span);
            }
            return;
        }
    }

    private void CompileAndDiscardEventArguments(IReadOnlyList<ExpressionSyntax> arguments)
    {
        foreach (ExpressionSyntax argument in arguments)
        {
            CompileValueArgument(argument);
            Emit(OpCode.Pop, argument.Span);
        }
    }

    private void CompileFunctionDeclaration(FunctionDeclarationSyntax function)
    {
        if (_currentFunction is null && _scopes.Count == 1)
            return;

        CompileLocalFunction(function);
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
        _deferredScopes.Clear();
        _finallyScopes.Clear();
        _scopes.Add(_currentModule.GlobalScope);
        if (function.EnclosingScopes is not null)
            _scopes.AddRange(function.EnclosingScopes);
        _deferredScopes.Add([]);
        function.EntryPoint = _instructions.Count;
        _syntheticSpan = function.SyntheticSpan;
        int parameterOffset = function.DeclaringClass is null || function.IsStatic ? 0 : 1;
        function.NextLocalSlot = function.Parameters.Count + parameterOffset;
        _currentFunction = function;
        _leadingSuperConstructorCall = null;
        EnterTypeParameterScope(GetTypeParameterScope(function));
        Dictionary<string, VariableSymbol> functionScope = new(StringComparer.Ordinal);
        _scopes.Add(functionScope);
        _deferredScopes.Add([]);

        if (function.DeclaringClass is not null && !function.IsStatic)
        {
            functionScope.Add("this", new VariableSymbol(
                0,
                true,
                VariableStorage.Local,
                function.DeclaringClass.Name,
                function.DeclaringClass.Name));
            // `this` captured by a closure is read from its cell as the class, as any typed parameter is
            // (CellTypeNames): an instance of the class or a subclass, never anything else. A struct's `this`
            // is its receiver's storage, which a cell does not alias, so it keeps no type.
            if (!function.DeclaringClass.IsStruct)
                function.DeclaredLocalTypes[0] = function.DeclaringClass.Name;
        }

        for (int index = 0; index < function.Parameters.Count; index++)
        {
            ParameterSyntax parameter = function.Parameters[index];
            string? parameterTypeName = function.ParameterTypeNames[index];
            if (parameterTypeName is not null && !parameter.IsReference)
                function.DeclaredLocalTypes[index + parameterOffset] = parameterTypeName;
            // A worker parameter holds what its caller was checked to give: it is not assigned another function.
            WorkerFunctionShape worker = GetWorkerShape(parameter);
            VariableSymbol symbol = new(
                index + parameterOffset,
                worker != WorkerFunctionShape.None,
                VariableStorage.Local,
                parameterTypeName,
                parameterTypeName,
                parameter.IsReference,
                Worker: worker);
            if (!functionScope.TryAdd(parameter.Identifier.Text, symbol))
            {
                Report("FLET1209",
                    $"Parameter '{parameter.Identifier.Text}' is already declared.",
                    parameter.Identifier.Span);
            }
        }

        if (function.IsExtern)
        {
            CompileExternBody(function);
        }
        else if (function.ThunkConstructor is { } thunkTarget)
        {
            CompileConstructorThunkBody(function, thunkTarget);
        }
        else if (function.CopyBody is { } copyBody)
        {
            copyBody();
            StampSyntheticSpans(function.EntryPoint, function.SyntheticSpan!.Value);
        }
        else
        {
            EmitCloneParameterCopies(function, parameterOffset);
            _leadingSuperConstructorCall = function.IsConstructor ? FindLeadingSuperConstructorCall(function) : null;
            CompileBlockStatement(function.Body);
            SuggestReadonlyParameters(function);
            MarkSequencePoint(function.Body.CloseBraceToken.Span);
            if (function.IsConstructor)
            {
                Emit(OpCode.LoadLocal, 0, function.Body.CloseBraceToken.Span);
            }
            else
            {
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), function.Body.CloseBraceToken.Span);
            }
            Emit(OpCode.Return, function.Body.CloseBraceToken.Span);
        }

        function.LocalCount = function.NextLocalSlot;
        PopScope();
        _deferredScopes.RemoveAt(_deferredScopes.Count - 1);
        _currentFunction = null;
        _syntheticSpan = null;
        LeaveTypeParameterScope();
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
            EmitDeferredScopes(0);
            EmitFinallyScopes(0);
            Emit(OpCode.Return, returnStatement.Span);
            return;
        }

        if (_currentFunction.EventName is not null && returnStatement.Expression is not null)
        {
            Report("FLET1266", "An event handler cannot return a value.", returnStatement.Expression.Span);
            CompileExpression(returnStatement.Expression);
            Emit(OpCode.Pop, returnStatement.Expression.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), returnStatement.Span);
            EmitDeferredScopes(0);
            EmitFinallyScopes(0);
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
            NoteExpectedType(returnStatement.Expression, _currentFunction.ReturnType?.Name);
            string expressionType = InferExpressionType(returnStatement.Expression);
            ValidateReturnType(expressionType, returnStatement.Expression.Span);
            _currentFunction.ObserveReturnType(expressionType);
            CompileExpression(returnStatement.Expression, _currentFunction.ReturnType?.Name);
            EmitCopyIfStruct(
                SelectCopyType(_currentFunction.ReturnType?.Name, expressionType),
                returnStatement.Expression.Span);
        }

        EmitDeferredScopes(0);
        EmitFinallyScopes(0);
        Emit(OpCode.Return, returnStatement.Span);
    }

    private void CompileBlockStatement(BlockStatementSyntax block)
    {
        _scopes.Add(new Dictionary<string, VariableSymbol>(StringComparer.Ordinal));
        _deferredScopes.Add([]);
        bool requiresExceptionCleanup = block.Statements.Any(statement => statement is DeferStatementSyntax);
        VariableSymbol? pendingError = requiresExceptionCleanup
            ? AllocateTemporary("defer-error", FletTypeFacts.Error)
            : null;
        int enterTry = requiresExceptionCleanup
            ? EmitEnterTry(FletTypeFacts.Error, block.OpenBraceToken.Span)
            : -1;
        foreach (StatementSyntax statement in block.Statements)
            CompileStatement(statement);
        EmitDeferredScope(_deferredScopes[^1]);
        if (requiresExceptionCleanup)
        {
            Emit(OpCode.LeaveTry, block.CloseBraceToken.Span);
            int jumpToEnd = EmitJump(OpCode.Jump, block.Span);
            PatchEnterTry(enterTry, _instructions.Count);
            EmitStore(pendingError!, block.CloseBraceToken.Span);
            EmitDeferredScope(_deferredScopes[^1]);
            Emit(OpCode.Throw, 1, block.CloseBraceToken.Span);
            PatchJump(jumpToEnd, _instructions.Count);
        }
        PopScope();
        _deferredScopes.RemoveAt(_deferredScopes.Count - 1);
    }

    private void CompileDeferStatement(DeferStatementSyntax deferStatement)
    {
        ReportIgnoredFuture(deferStatement.Expression);
        _deferredScopes[^1].Add(deferStatement.Expression);
    }

    private void CompileUsingStatement(UsingStatementSyntax usingStatement)
    {
        _scopes.Add(new Dictionary<string, VariableSymbol>(StringComparer.Ordinal));
        _deferredScopes.Add([]);
        CompileVariableDeclaration(usingStatement.Declaration);

        if (usingStatement.Declaration.HasInitializer &&
            TryLookupVariable(usingStatement.Declaration.Identifier.Text, out VariableSymbol? resource))
        {
            string resourceType = resource!.TypeName ?? resource.InferredTypeName ?? FletTypeFacts.Any;
            if (!IsDisposableType(resourceType))
            {
                Report(
                    "FLET1243",
                    $"A using resource must implement Disposable; '{resourceType}' does not.",
                    usingStatement.Declaration.Span);
            }
            _deferredScopes[^1].Add(CreateDisposeCall(usingStatement.Declaration.Identifier));
        }

        VariableSymbol pendingError = AllocateTemporary("using-error", FletTypeFacts.Error);
        int enterTry = EmitEnterTry(FletTypeFacts.Error, usingStatement.UsingKeyword.Span);
        CompileBlockStatement(usingStatement.Body);
        EmitDeferredScope(_deferredScopes[^1]);
        Emit(OpCode.LeaveTry, usingStatement.Body.CloseBraceToken.Span);
        int jumpToEnd = EmitJump(OpCode.Jump, usingStatement.Span);
        PatchEnterTry(enterTry, _instructions.Count);
        EmitStore(pendingError, usingStatement.Body.CloseBraceToken.Span);
        EmitDeferredScope(_deferredScopes[^1]);
        Emit(OpCode.Throw, 1, usingStatement.Body.CloseBraceToken.Span);
        PatchJump(jumpToEnd, _instructions.Count);
        PopScope();
        _deferredScopes.RemoveAt(_deferredScopes.Count - 1);
    }

    private void CompileTryStatement(TryStatementSyntax tryStatement)
    {
        foreach (CatchClauseSyntax catchClause in tryStatement.CatchClauses)
        {
            ValidateCatchClause(catchClause);
        }

        if (tryStatement.FinallyClause is null)
        {
            CompileTryCatchCore(tryStatement);
            return;
        }

        BlockStatementSyntax finallyBody = tryStatement.FinallyClause.Body;
        VariableSymbol pendingError = AllocateTemporary("finally-error", FletTypeFacts.Error);
        int enterTry = EmitEnterTry(FletTypeFacts.Error, tryStatement.TryKeyword.Span);

        _finallyScopes.Add(finallyBody);
        CompileTryCatchCore(tryStatement);
        _finallyScopes.RemoveAt(_finallyScopes.Count - 1);
        Emit(OpCode.LeaveTry, tryStatement.TryBody.CloseBraceToken.Span);
        int jumpToNormalFinally = EmitJump(OpCode.Jump, finallyBody.Span);

        int catchEntry = _instructions.Count;
        PatchEnterTry(enterTry, catchEntry);
        EmitStore(pendingError, tryStatement.FinallyClause.FinallyKeyword.Span);
        _catchDepth++;
        CompileBlockStatement(finallyBody);
        _catchDepth--;
        Emit(OpCode.Throw, 1, finallyBody.CloseBraceToken.Span);

        int normalFinally = _instructions.Count;
        PatchJump(jumpToNormalFinally, normalFinally);
        CompileBlockStatement(finallyBody);
    }

    private void ValidateCatchClause(CatchClauseSyntax catchClause)
    {
        ParameterSyntax parameter = catchClause.ErrorParameter;
        if (parameter.IsReference)
        {
            Report("FLET1237", "A catch parameter cannot use ref.", parameter.Span);
        }
        string catchType = parameter.Type?.Name ?? FletTypeFacts.Error;
        if (!IsErrorType(catchType))
        {
            Report("FLET1238", "A catch parameter must have type Error or an Error subclass.",
                parameter.Type?.Span ?? parameter.Span);
        }
    }

    private void CompileTryCatchCore(TryStatementSyntax tryStatement)
    {
        if (tryStatement.CatchClauses.Count == 0)
        {
            if (!tryStatement.TryBody.Statements.Any(statement => statement is DeferStatementSyntax))
            {
                CompileTryBody(tryStatement);
                return;
            }

            VariableSymbol pendingError = AllocateTemporary("try-defer-error", FletTypeFacts.Error);
            int cleanupTry = EmitEnterTry(FletTypeFacts.Error, tryStatement.TryKeyword.Span);
            IReadOnlyList<ExpressionSyntax> deferred = CompileTryBody(tryStatement);
            Emit(OpCode.LeaveTry, tryStatement.TryBody.CloseBraceToken.Span);
            int cleanupJumpToEnd = EmitJump(OpCode.Jump, tryStatement.Span);
            PatchEnterTry(cleanupTry, _instructions.Count);
            EmitStore(pendingError, tryStatement.TryBody.CloseBraceToken.Span);
            EmitDeferredScope(deferred);
            Emit(OpCode.Throw, 1, tryStatement.TryBody.CloseBraceToken.Span);
            PatchJump(cleanupJumpToEnd, _instructions.Count);
            return;
        }

        VariableSymbol errorSymbol = AllocateTemporary("caught-error", FletTypeFacts.Error);
        int enterTry = EmitEnterTry(FletTypeFacts.Error, tryStatement.TryKeyword.Span);

        IReadOnlyList<ExpressionSyntax> tryDeferred = CompileTryBody(tryStatement);
        Emit(OpCode.LeaveTry, tryStatement.TryBody.CloseBraceToken.Span);
        int jumpToEnd = EmitJump(OpCode.Jump, tryStatement.Span);

        int catchEntry = _instructions.Count;
        PatchEnterTry(enterTry, catchEntry);
        ReserveFreshLoopCell(errorSymbol, tryStatement.CatchClauses[0].ErrorParameter.Span, includeGlobal: true);
        EmitStore(errorSymbol, tryStatement.CatchClauses[0].ErrorParameter.Span);
        EmitDeferredScope(tryDeferred);

        List<int> successfulCatchJumps = [];
        _catchDepth++;
        foreach (CatchClauseSyntax catchClause in tryStatement.CatchClauses)
        {
            ParameterSyntax parameter = catchClause.ErrorParameter;
            string catchType = parameter.Type?.Name ?? FletTypeFacts.Error;
            if (!IsErrorType(catchType))
                catchType = FletTypeFacts.Error;

            EmitLoad(errorSymbol, parameter.Span);
            Emit(OpCode.TypeIs,
                AddConstant(FletValue.FromString(EncodeRuntimeTypeName(_currentModule, catchType))), parameter.Span);
            int jumpToNextCatch = EmitJump(OpCode.JumpIfFalse, catchClause.Span);

            VariableSymbol typedError = errorSymbol with
            {
                TypeName = catchType,
                InferredTypeName = catchType
            };
            Dictionary<string, VariableSymbol> catchScope = new(StringComparer.Ordinal)
            {
                [parameter.Identifier.Text] = typedError
            };
            _scopes.Add(catchScope);
            _deferredScopes.Add([]);
            CompileBlockStatement(catchClause.Body);
            EmitDeferredScope(_deferredScopes[^1]);
            Emit(OpCode.LeaveCatch, catchClause.Body.CloseBraceToken.Span);
            successfulCatchJumps.Add(EmitJump(OpCode.Jump, catchClause.Span));
            PopScope();
            _deferredScopes.RemoveAt(_deferredScopes.Count - 1);
            PatchJump(jumpToNextCatch, _instructions.Count);
        }
        _catchDepth--;

        // The VM has already selected the generic Error handler. If no source
        // clause matches, preserve the exact error value and continue unwinding.
        Emit(OpCode.Throw, 1, tryStatement.Span);

        int end = _instructions.Count;
        PatchJump(jumpToEnd, end);
        foreach (int catchJump in successfulCatchJumps)
            PatchJump(catchJump, end);
    }

    private ExpressionSyntax[] CompilePromotedTryBody(BlockStatementSyntax tryBody)
    {
        // Direct declarations are intentionally promoted after a terminating catch.
        // Nested blocks still retain their ordinary lexical scope.
        _deferredScopes.Add([]);
        foreach (StatementSyntax statement in tryBody.Statements)
            CompileStatement(statement);
        ExpressionSyntax[] deferred = _deferredScopes[^1].ToArray();
        EmitDeferredScope(_deferredScopes[^1]);
        _deferredScopes.RemoveAt(_deferredScopes.Count - 1);
        return deferred;
    }

    private IReadOnlyList<ExpressionSyntax> CompileTryBody(TryStatementSyntax tryStatement)
    {
        if (tryStatement.CatchClauses.All(catchClause => ControlFlowAnalyzer.DefinitelyTerminates(catchClause.Body)))
            return CompilePromotedTryBody(tryStatement.TryBody);

        CompileBlockStatement(tryStatement.TryBody);
        return [];
    }

    private int EmitEnterTry(string catchType, TextSpan span)
    {
        int instructionIndex = _instructions.Count;
        _instructions.Add(new Instruction(
            OpCode.EnterTry,
            -1,
            AddConstant(FletValue.FromString(catchType)),
            span,
            _currentModule.Source.SourceIndex));
        return instructionIndex;
    }

    private void PatchEnterTry(int instructionIndex, int catchEntry)
    {
        Instruction instruction = _instructions[instructionIndex];
        _instructions[instructionIndex] = instruction with { Operand = catchEntry };
    }

    private void CompileThrowStatement(ThrowStatementSyntax throwStatement)
    {
        if (throwStatement.Expression is null)
        {
            if (_catchDepth == 0)
                Report("FLET1240", "A bare throw can only be used inside a catch block.", throwStatement.Span);
            Emit(OpCode.Throw, 1, throwStatement.Span);
            return;
        }

        CompileExpression(throwStatement.Expression);
        Emit(OpCode.Throw, throwStatement.Span);
    }

    private bool IsErrorType(string typeName)
    {
        if (typeName == FletTypeFacts.Error)
            return true;
        return TryResolveClass(typeName, out ClassBuilder? classBuilder) &&
            classBuilder is not null && classBuilder.ExtendsBuiltInError;
    }

    private bool IsDisposableType(string typeName)
    {
        if (TryResolveClass(typeName, out ClassBuilder? classBuilder) && classBuilder is not null)
            return classBuilder.ImplementsBuiltInDisposable;

        return _host.TryResolveMember(typeName, "dispose", out NativeMemberDescriptor? member) &&
            member?.Kind == NativeMemberKind.Method && member.MinimumArguments == 0;
    }

    private static bool ContainsDefer(StatementSyntax statement) => statement switch
    {
        DeferStatementSyntax => true,
        BlockStatementSyntax block => block.Statements.Any(ContainsDefer),
        IfStatementSyntax conditional => ContainsDefer(conditional.ThenStatement) ||
            conditional.ElseStatement is not null && ContainsDefer(conditional.ElseStatement),
        WhileStatementSyntax loop => ContainsDefer(loop.Body),
        ForStatementSyntax loop => ContainsDefer(loop.Body),
        UsingStatementSyntax usingStatement => ContainsDefer(usingStatement.Body),
        TryStatementSyntax nestedTry => ContainsDefer(nestedTry.TryBody) ||
            nestedTry.CatchClauses.Any(clause => ContainsDefer(clause.Body)) ||
            nestedTry.FinallyClause is not null && ContainsDefer(nestedTry.FinallyClause.Body),
        _ => false
    };

    private static CallExpressionSyntax CreateDisposeCall(SyntaxToken resourceIdentifier)
    {
        int position = resourceIdentifier.Span.End;
        SyntaxToken dotToken = new(SyntaxKind.DotToken, position, ".");
        SyntaxToken disposeToken = new(SyntaxKind.IdentifierToken, position + 1, "dispose");
        SyntaxToken openParenthesis = new(SyntaxKind.OpenParenthesisToken, position + 8, "(");
        SyntaxToken closeParenthesis = new(SyntaxKind.CloseParenthesisToken, position + 9, ")");
        MemberAccessExpressionSyntax member = new(
            new NameExpressionSyntax(resourceIdentifier),
            dotToken,
            disposeToken);
        return new CallExpressionSyntax(member, openParenthesis, [], closeParenthesis);
    }

    private void EmitDeferredScopes(int firstScopeIndex)
    {
        for (int index = _deferredScopes.Count - 1; index >= firstScopeIndex; index--)
            EmitDeferredScope(_deferredScopes[index]);
    }

    private void EmitFinallyScopes(int firstScopeIndex)
    {
        for (int index = _finallyScopes.Count - 1; index >= firstScopeIndex; index--)
        {
            BlockStatementSyntax body = _finallyScopes[index];
            _finallyScopes.RemoveAt(index);
            CompileBlockStatement(body);
            _finallyScopes.Insert(index, body);
        }
    }

    private void EmitDeferredScope(IReadOnlyList<ExpressionSyntax> deferredExpressions)
    {
        for (int index = deferredExpressions.Count - 1; index >= 0; index--)
        {
            ExpressionSyntax expression = deferredExpressions[index];
            CompileExpression(expression);
            Emit(OpCode.Pop, expression.Span);
        }
    }

    private void CompileIfStatement(IfStatementSyntax ifStatement)
    {
        ConditionBinding? conditionBinding = CompileCondition(ifStatement.Condition);
        int jumpToElse = EmitJump(OpCode.JumpIfFalse, ifStatement.Condition.Span);
        if (conditionBinding is not null)
        {
            _scopes.Add(new Dictionary<string, VariableSymbol>(StringComparer.Ordinal)
            {
                [conditionBinding.Name] = conditionBinding.Symbol
            });
        }
        CompileBlockStatement(ifStatement.ThenStatement);
        if (conditionBinding is not null)
            PopScope();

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
        ConditionBinding? conditionBinding = CompileCondition(whileStatement.Condition);
        int jumpToEnd = EmitJump(OpCode.JumpIfFalse, whileStatement.Condition.Span);
        LoopContext loopContext = PushLoop(loopStart);
        if (conditionBinding is not null)
        {
            _scopes.Add(new Dictionary<string, VariableSymbol>(StringComparer.Ordinal)
            {
                [conditionBinding.Name] = conditionBinding.Symbol
            });
        }
        CompileBlockStatement(whileStatement.Body);
        if (conditionBinding is not null)
            PopScope();
        Emit(OpCode.Jump, loopStart, whileStatement.Span);
        PopLoop(loopContext, _instructions.Count);
        PatchJump(jumpToEnd, _instructions.Count);
    }

    private ConditionBinding? CompileCondition(ExpressionSyntax condition)
    {
        if (condition is IsExpressionSyntax { BindingIdentifier: not null } typeTest)
        {
            ValidateTypeReference(typeTest.Type);
            ValidateRuntimeTypeTest(typeTest.Type);
            VariableSymbol binding = AllocateTemporary("type-binding", typeTest.Type.Name);
            CompileExpression(typeTest.Expression);
            ReserveFreshLoopCell(binding, typeTest.BindingIdentifier.Span, includeGlobal: true);
            EmitStore(binding, typeTest.BindingIdentifier.Span);
            EmitLoad(binding, typeTest.BindingIdentifier.Span);
            Emit(OpCode.TypeIs,
                AddConstant(FletValue.FromString(EncodeRuntimeTypeName(_currentModule, typeTest.Type.Name))),
                typeTest.Span);
            return new ConditionBinding(typeTest.BindingIdentifier.Text, binding);
        }

        CompileExpression(condition);
        return GetNonNullConditionBinding(condition);
    }

    private ConditionBinding? GetNonNullConditionBinding(ExpressionSyntax condition)
    {
        if (!TryGetNonNullRefinement(condition, out string? name, out VariableSymbol? symbol))
            return null;
        string staticType = symbol!.TypeName ?? symbol.InferredTypeName ?? FletTypeFacts.Any;
        string refinedType = FletTypeFacts.GetNonNullableTypeName(staticType);
        return new ConditionBinding(name!, symbol with
        {
            TypeName = refinedType,
            InferredTypeName = refinedType
        });
    }

    private bool TryGetNonNullRefinement(
        ExpressionSyntax condition,
        out string? name,
        out VariableSymbol? symbol)
    {
        name = null;
        symbol = null;
        if (condition is not BinaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.BangEqualsToken } binary)
            return false;

        NameExpressionSyntax? candidate = binary.Left is NameExpressionSyntax leftName && IsNull(binary.Right)
            ? leftName
            : binary.Right is NameExpressionSyntax rightName && IsNull(binary.Left)
                ? rightName
                : null;
        if (candidate is null || !TryLookupVariable(candidate.IdentifierToken.Text, out symbol) || symbol is null)
            return false;

        string staticType = symbol.TypeName ?? symbol.InferredTypeName ?? FletTypeFacts.Any;
        if (!FletTypeFacts.IsNullableType(staticType))
            return false;
        name = candidate.IdentifierToken.Text;
        return true;
    }

    private static bool IsNull(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax { Value: null };

    private void CompileForStatement(ForStatementSyntax forStatement)
    {
        if (forStatement.AwaitKeyword is not null)
        {
            ReportMisplacedAwait(forStatement.AwaitKeyword);
            return;
        }
        if (forStatement.Collection is RangeExpressionSyntax range)
        {
            CompileRangeForStatement(forStatement, range);
            return;
        }

        // for (item in x?) reads the `?` by the type of x: a nullable x is an optional source (the loop is skipped when
        // it is null); a Result or a dynamic x propagates as ever; one that is never null is FLET1474.
        ExpressionSyntax source = forStatement.Collection;
        string? optionalType = null;
        bool neverIterated = false;
        if (GetOptionalSourceOperand(source) is { } operand)
        {
            switch (ReadOptionalSource(operand, out string operandType))
            {
                case OptionalSourceReading.Optional:
                    optionalType = operandType;
                    source = operand;
                    break;
                case OptionalSourceReading.NeverNull:
                    ReportNeverNullSource(operand, operandType);
                    source = operand;
                    neverIterated = operandType == FletTypeFacts.Null;
                    break;
            }
        }

        string collectionType = optionalType is not null
            ? FletTypeFacts.GetNonNullableTypeName(optionalType)
            : neverIterated ? FletTypeFacts.Any : InferExpressionType(source);
        if (optionalType is not null && ActiveValidationPolicy.Forbids("nullable-loop"))
            Report("FLINT1005", "Syntax 'nullable-loop' is forbidden by this profile.", forStatement.Collection.Span);
        // The collection's name, refined to its non-null type inside the loop: `for (x in xs ?? throw ...)`.
        ExpressionSyntax refinementExpression = source;
        while (refinementExpression is ParenthesizedExpressionSyntax parenthesized)
            refinementExpression = parenthesized.Expression;
        NameExpressionSyntax? refinedCollectionName = refinementExpression is BinaryExpressionSyntax
            {
                OperatorToken.Kind: SyntaxKind.QuestionQuestionToken,
                Left: NameExpressionSyntax coalescedName,
                Right: ThrowExpressionSyntax,
            } ? coalescedName : null;
        string runtimeCollectionType = FletTypeFacts.GetRuntimeTypeName(collectionType);
        bool isIterableElementCollection = IsIterableElementCollection(collectionType, out string collectionItemType);
        if (FletTypeFacts.IsNullableType(collectionType) ||
            (runtimeCollectionType is not FletTypeFacts.Any and not FletTypeFacts.List and not FletTypeFacts.Map &&
             !isIterableElementCollection))
        {
            Report(
                "FLET1219",
                $"Cannot iterate over '{collectionType}'. A for-in collection must be a non-null List, Map, Set or Deque.",
                forStatement.Collection.Span);
        }
        else if (forStatement.GetValueIdentifier() is not null &&
                 !TryGetIterationValueType(collectionType, out _))
        {
            ReportTwoNamesOverItems(collectionType, forStatement.Collection.Span);
        }

        VariableSymbol collection = AllocateTemporary("collection", collectionType);
        VariableSymbol version = AllocateTemporary("version", FletTypeFacts.Int);
        VariableSymbol index = AllocateTemporary("index", FletTypeFacts.Int);

        int skipLoop = -1;
        if (optionalType is not null)
        {
            // Evaluated once: a null source skips the loop, anything else is iterated as the plain for-in does.
            VariableSymbol optional = AllocateTemporary("optional", optionalType);
            CompileExpression(source);
            EmitStore(optional, source.Span);
            EmitLoad(optional, source.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), source.Span);
            Emit(OpCode.NotEqual, source.Span);
            skipLoop = EmitJump(OpCode.JumpIfFalse, forStatement.Collection.Span);
            EmitLoad(optional, source.Span);
            // Not null here, and said so in the code: the typed tiers hold the collection as a T, not a T?.
            EmitTypeCheck(collectionType, source.Span);
        }
        else
        {
            CompileExpression(source);
        }
        EmitStore(collection, forStatement.Collection.Span);
        EmitLoad(collection, forStatement.Collection.Span);
        Emit(OpCode.GetIterationVersion, forStatement.Collection.Span);
        EmitStore(version, forStatement.Collection.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(0)), forStatement.ForKeyword.Span);
        EmitStore(index, forStatement.ForKeyword.Span);

        int loopStart = _instructions.Count;
        MarkSequencePoint(forStatement.Span);
        EmitLoad(index, forStatement.Identifier.Span);
        EmitLoad(collection, forStatement.Collection.Span);
        EmitLoad(version, forStatement.Collection.Span);
        Emit(OpCode.GetIterationCount, forStatement.Collection.Span);
        Emit(OpCode.Less, forStatement.Span);
        int jumpToEnd = EmitJump(OpCode.JumpIfFalse, forStatement.Span);
        LoopContext loopContext = PushLoop();

        Dictionary<string, VariableSymbol> loopScope = new(StringComparer.Ordinal);
        _scopes.Add(loopScope);
        _deferredScopes.Add([]);
        if (refinedCollectionName is { } collectionName &&
            collectionName.IdentifierToken.Text != forStatement.Identifier.Text &&
            !forStatement.AdditionalIdentifiers.Any(identifier => identifier.Text == collectionName.IdentifierToken.Text) &&
            TryLookupVariable(collectionName.IdentifierToken.Text, out VariableSymbol? collectionSymbol) &&
            collectionSymbol is not null)
        {
            loopScope[collectionName.IdentifierToken.Text] = collectionSymbol with
            {
                TypeName = collectionType,
                InferredTypeName = collectionType,
            };
        }
        string itemType = FletTypeFacts.TryGetListElementType(collectionType, out string listElementType)
            ? listElementType
            : FletTypeFacts.TryGetMapTypes(collectionType, out string mapKeyType, out _)
                ? mapKeyType
                : isIterableElementCollection ? collectionItemType : FletTypeFacts.Any;
        VariableSymbol item = AllocateTemporary("item", itemType);
        loopScope.Add(forStatement.Identifier.Text, item);
        if (optionalType is not null)
            BindOptionalSourceInBody(forStatement, source, collection, loopScope);

        EmitLoad(collection, forStatement.Collection.Span);
        EmitLoad(index, forStatement.Identifier.Span);
        EmitLoad(version, forStatement.Collection.Span);
        Emit(OpCode.GetIterationItem, forStatement.Identifier.Span);
        EmitCopyIfStruct(itemType, forStatement.Identifier.Span);
        ReserveFreshLoopCell(item, forStatement.Identifier.Span, includeGlobal: true);
        EmitStore(item, forStatement.Identifier.Span);
        if (forStatement.GetValueIdentifier() is { } valueIdentifier)
        {
            // for (key, value in map): the entry's value is read at the same position, against the same version,
            // without looking the key up again.
            TryGetIterationValueType(collectionType, out string valueType);
            VariableSymbol value = AllocateTemporary("value", valueType);
            loopScope[valueIdentifier.Text] = value;
            EmitLoad(collection, forStatement.Collection.Span);
            EmitLoad(index, valueIdentifier.Span);
            EmitLoad(version, forStatement.Collection.Span);
            Emit(OpCode.GetIterationValue, valueIdentifier.Span);
            EmitCopyIfStruct(valueType, valueIdentifier.Span);
            ReserveFreshLoopCell(value, valueIdentifier.Span, includeGlobal: true);
            EmitStore(value, valueIdentifier.Span);
        }
        CompileBlockStatement(forStatement.Body);
        PopScope();
        _deferredScopes.RemoveAt(_deferredScopes.Count - 1);

        PatchLoopContinues(loopContext, _instructions.Count);
        EmitLoad(index, forStatement.Identifier.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(1)), forStatement.Identifier.Span);
        Emit(OpCode.Add, forStatement.Identifier.Span);
        EmitStore(index, forStatement.Identifier.Span);
        Emit(OpCode.Jump, loopStart, forStatement.Span);
        PopLoop(loopContext, _instructions.Count);
        PatchJump(jumpToEnd, _instructions.Count);
        if (skipLoop >= 0)
            PatchJump(skipLoop, _instructions.Count);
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
        MarkSequencePoint(forStatement.Span);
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
        _deferredScopes.Add([]);
        VariableSymbol item = AllocateTemporary("range-item", FletTypeFacts.Int);
        loopScope.Add(forStatement.Identifier.Text, item);
        EmitLoad(index, forStatement.Identifier.Span);
        ReserveFreshLoopCell(item, forStatement.Identifier.Span, includeGlobal: true);
        EmitStore(item, forStatement.Identifier.Span);
        CompileBlockStatement(forStatement.Body);
        PopScope();
        _deferredScopes.RemoveAt(_deferredScopes.Count - 1);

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

        EmitDeferredScopes(_loopContexts[^1].DeferredScopeCount);
        EmitFinallyScopes(_loopContexts[^1].FinallyScopeCount);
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
        EmitDeferredScopes(loopContext.DeferredScopeCount);
        EmitFinallyScopes(loopContext.FinallyScopeCount);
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

    /// <summary>
    /// Expressions whose type the caller wants to know, by file and start: the arms of a <c>when platform</c> value,
    /// which each platform's program holds one of and which must share one type (FROGLET_SPEC.md §15.4.6).
    /// </summary>
    internal IReadOnlySet<(string File, int Start)>? TypeProbes { get; init; }

    /// <summary>Whether to report hints (FLET1626 and the like): <c>frog check</c> asks for them, a build does not.</summary>
    internal bool ReportHints { get; init; }

    /// <summary>
    /// The platform whose program this compilation checks (FROGLET_SPEC.md §15.4.3): a Kotlin extern belongs to the
    /// android program, a Swift one to the apple programs (FLET1859). Null outside a platform pass.
    /// </summary>
    internal string? SelectedPlatform { get; init; }

    /// <summary>The type inferred for each expression of <see cref="TypeProbes"/> this compilation met.</summary>
    internal Dictionary<(string File, int Start), string> ProbedTypes { get; } = [];

    private void ProbeType(ExpressionSyntax expression)
    {
        (string, int) key = (_currentModule.Source.SyntaxTree.Text.FilePath, expression.Span.Start);
        if (TypeProbes!.Contains(key) && !ProbedTypes.ContainsKey(key))
            ProbedTypes[key] = InferExpressionType(expression);
    }

    private void CompileExpression(ExpressionSyntax expression, string? expectedType = null)
    {
        if (TypeProbes is not null)
            ProbeType(expression);
        NoteExpectedType(expression, expectedType);
        if (ActiveValidationPolicy.Has("no-any"))
            CheckValidationType(expression, InferExpressionType(expression));
        switch (expression)
        {
            case LiteralExpressionSyntax literal:
                Emit(OpCode.LoadConstant, AddConstant(ToFletValue(literal.Value)), literal.Span);
                break;
            case InterpolatedStringExpressionSyntax interpolatedString:
                CompileInterpolatedStringExpression(interpolatedString);
                break;
            case NameExpressionSyntax name:
                CompileNameExpression(name);
                break;
            case AnonymousFunctionExpressionSyntax anonymous:
                CompileAnonymousFunction(anonymous);
                break;
            case NamedArgumentSyntax named:
                CompileStrayNamedArgument(named);
                break;
            case ChildBlockSyntax childBlock:
                CompileChildBlock(childBlock);
                break;
            case ReferenceExpressionSyntax reference:
                ReportMisplacedReference(reference);
                CompileExpression(reference.Target);
                break;
            case MoveExpressionSyntax move:
                CompileStrayMove(move);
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
                CompileExpression(parenthesized.Expression, expectedType);
                break;
            case IfExpressionSyntax conditional:
                CompileIfExpression(conditional);
                break;
            case MatchExpressionSyntax match:
                CompileMatch(match.Subject, match.Arms, match.Span, valueRequired: true, expectedType: expectedType);
                break;
            case RecordWithExpressionSyntax withExpression:
                CompileRecordWith(withExpression);
                break;
            case ResultPropagationExpressionSyntax propagation:
                CompileResultPropagation(propagation);
                break;
            case ContextualMemberAccessExpressionSyntax contextualMember:
                CompileContextualEnumMember(contextualMember, expectedType);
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
            case ThrowExpressionSyntax throwExpression:
                CompileExpression(throwExpression.Expression);
                Emit(OpCode.Throw, throwExpression.Span);
                break;
            case CastExpressionSyntax cast:
                CompileCastExpression(cast);
                break;
            case IsExpressionSyntax isExpression:
                ValidateTypeReference(isExpression.Type);
                ValidateRuntimeTypeTest(isExpression.Type);
                if (isExpression.BindingIdentifier is not null)
                {
                    Report(
                        "FLET1242",
                        "An 'is' binding is only available as a direct if or while condition.",
                        isExpression.BindingIdentifier.Span);
                }
                CompileExpression(isExpression.Expression);
                Emit(OpCode.TypeIs,
                    AddConstant(FletValue.FromString(EncodeRuntimeTypeName(_currentModule, isExpression.Type.Name))),
                    isExpression.Span);
                break;
            case CallExpressionSyntax call:
                CompileCallExpression(call, expectedType);
                break;
            case GenericConstructionExpressionSyntax construction:
                CompileGenericConstructionExpression(construction);
                break;
            case ListExpressionSyntax list:
                CompileListExpression(list);
                break;
            case MapExpressionSyntax map:
                CompileMapExpression(map);
                break;
            default:
                if (TryCompileLoweredAsyncExpression(expression))
                    break;
                Report("FLET9002", $"Unsupported expression node '{expression.Kind}'.", expression.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), expression.Span);
                break;
        }
    }

    private void CompileNameExpression(NameExpressionSyntax name)
    {
        if (TryLookupVariable(name.IdentifierToken.Text, out VariableSymbol? symbol) && symbol is not null)
        {
            EmitLoad(symbol, name.Span);
            if (symbol.IsReference)
                Emit(OpCode.LoadReference, name.Span);
            return;
        }

        if (TryCompileExternConstant(name))
            return;

        if (TryCompileConstantName(name))
            return;

        if (TryResolveFunction(name.IdentifierToken.Text, out FunctionBuilder? function) && function is not null)
        {
            if (!TrySelectFunctionValue(name, name.IdentifierToken.Text, function, out FunctionBuilder? chosen))
                return;
            RejectGenericFunctionValue(chosen!, name.Span);
            Emit(OpCode.MakeClosure, chosen!.Id, name.Span);
            return;
        }

        // A native global (document, window): read by calling its getter where the name is read.
        if (TryResolveNativeGlobal(name.IdentifierToken.Text, out NativeFunctionDescriptor? global))
        {
            _instructions.Add(new Instruction(OpCode.CallNative, global!.Id, 0, name.Span, _currentModule.Source.SourceIndex));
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
            Report(IsExternConstantName(name) ? "FLET1206" : "FLET1202",
                IsExternConstantName(name) ? $"Cannot assign to constant '{name}'." : $"Undefined name '{name}'.",
                assignment.IdentifierToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }

        if (symbol.IsReadOnly)
            Report("FLET1206", $"Cannot assign to constant '{name}'.", assignment.IdentifierToken.Span);

        if (assignment.OperatorToken.Kind == SyntaxKind.QuestionQuestionEqualsToken)
        {
            CompileNullCoalescingAssignment(assignment, symbol, valueRequired);
            return;
        }

        if (symbol.IsReference)
            EmitRawLoad(symbol, assignment.Span);

        string assignedType;
        if (assignment.OperatorToken.Kind == SyntaxKind.EqualsToken)
        {
            CompileExpression(assignment.Expression, symbol.TypeName);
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
            (assignedType == FletTypeFacts.Any ||
             TypeAnalysisFacts.RequiresNumericRuntimeTypeCheck(assignedType, symbol.TypeName)))
        {
            EmitTypeCheck(symbol.TypeName!, assignment.IdentifierToken.Span);
        }
        EmitCopyIfStruct(SelectCopyType(symbol.TypeName, assignedType), assignment.Span);

        if (symbol.IsReference)
        {
            Emit(valueRequired ? OpCode.StoreReference : OpCode.StoreReferenceDiscard, assignment.Span);
        }
        else
        {
            if (valueRequired)
                Emit(OpCode.Duplicate, assignment.Span);
            EmitStore(symbol, assignment.Span);
        }
    }

    private void CompileNullCoalescingAssignment(
        AssignmentExpressionSyntax assignment,
        VariableSymbol symbol,
        bool valueRequired)
    {
        if (symbol.IsReference)
        {
            Report("FLET1236", "The '??=' operator does not support ref aliases.", assignment.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }

        string? targetType = symbol.TypeName;
        if (targetType is not null && !FletTypeFacts.IsNullableType(targetType))
        {
            Report(
                "FLET1236",
                $"The '??=' operator requires an optional variable, but '{assignment.IdentifierToken.Text}' is '{targetType}'.",
                assignment.IdentifierToken.Span);
        }

        EmitLoad(symbol, assignment.IdentifierToken.Span);
        Emit(OpCode.Duplicate, assignment.IdentifierToken.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), assignment.IdentifierToken.Span);
        Emit(OpCode.Equal, assignment.IdentifierToken.Span);
        int keepExistingValue = EmitJump(OpCode.JumpIfFalse, assignment.Span);

        Emit(OpCode.Pop, assignment.Span);
        CompileExpression(assignment.Expression, targetType);
        string assignedType = InferExpressionType(assignment.Expression);
        ValidateTypeCompatibility(
            assignedType,
            targetType,
            "variable",
            assignment.IdentifierToken.Text,
            assignment.Expression.Span);
        if (targetType is not null &&
            (assignedType == FletTypeFacts.Any ||
             TypeAnalysisFacts.RequiresNumericRuntimeTypeCheck(assignedType, targetType)))
        {
            EmitTypeCheck(targetType, assignment.IdentifierToken.Span);
        }
        EmitCopyIfStruct(SelectCopyType(targetType, assignedType), assignment.Span);
        if (valueRequired)
            Emit(OpCode.Duplicate, assignment.Span);
        EmitStore(symbol, assignment.Span);
        int end = EmitJump(OpCode.Jump, assignment.Span);

        PatchJump(keepExistingValue, _instructions.Count);
        if (!valueRequired)
            Emit(OpCode.Pop, assignment.Span);
        PatchJump(end, _instructions.Count);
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
        if (assignment.OperatorToken.Kind == SyntaxKind.QuestionQuestionEqualsToken)
        {
            CompileMemberCoalescingAssignment(assignment, valueRequired);
            return;
        }
        MemberAccessExpressionSyntax target = assignment.Target;
        if (RejectUnsupportedCoalescingAssignment(target, assignment.OperatorToken, assignment.Expression, valueRequired))
            return;
        if (ReportConstantMemberMisuse(target, "assigned"))
        {
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (target.IsSafe)
        {
            Report("FLET1244", "A safe member access cannot be assigned.", target.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        ValidateNonNullableReceiver(target);
        if (RejectWriteThroughView(target))
        {
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (TryRejectNewtypeMemberAssignment(target))
        {
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (TryResolveReceiverRecord(target.Receiver, out RecordBuilder? recordBuilder) && recordBuilder is not null)
        {
            if (!TryGetRecordField(recordBuilder, target.NameToken.Text, out _))
                Report("FLET1271", $"Record '{recordBuilder.Name}' has no field '{target.NameToken.Text}'.",
                    target.NameToken.Span);
            else
                Report("FLET1274", $"Record field '{target.NameToken.Text}' is immutable; " +
                    "use 'with' to copy-update it.", target.NameToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (TryResolveTypeReceiver(target.Receiver, out ClassBuilder? staticType) && staticType is not null)
        {
            if (!staticType.StaticFields.TryGetValue(target.NameToken.Text, out FieldBuilder? staticField))
            {
                Report("FLET1438", $"Type '{staticType.Name}' has no static field '{target.NameToken.Text}'.",
                    target.NameToken.Span);
                CompileExpression(assignment.Expression);
                if (!valueRequired)
                    Emit(OpCode.Pop, assignment.Span);
                return;
            }
            if (staticField.IsConst || staticField.IsReadOnly && !CanWriteField(staticField, staticType))
                Report("FLET1404", $"Cannot assign to static field '{staticType.Name}.{staticField.Name}'.",
                    target.NameToken.Span);
            CompileReferenceAssignment(
                target,
                assignment.OperatorToken,
                assignment.Expression,
                staticField.TypeName,
                "static field",
                staticField.Name,
                valueRequired);
            return;
        }
        if (!TryResolveReceiverClass(target.Receiver, out ClassBuilder? classBuilder) || classBuilder is null)
        {
            if (TryGetFlatNative(target.Receiver, target.NameToken.Text, "=", 2, out NativeFunctionDescriptor? setter))
            {
                CompileFlatPropertyAssignment(assignment, setter!, valueRequired);
                return;
            }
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

    /// <summary>
    /// <c>receiver.name = value</c> (or <c>op=</c>) on a property whose module gives a flat setter: the receiver, the
    /// value, and a call to <c>$Type.name=</c>, which answers the value it set, as an assignment expression does.
    /// </summary>
    private void CompileFlatPropertyAssignment(MemberAssignmentExpressionSyntax assignment,
        NativeFunctionDescriptor setter, bool valueRequired)
    {
        MemberAccessExpressionSyntax target = assignment.Target;
        string targetType = InferExpressionType(target);
        CompileExpression(target.Receiver);
        string assignedType;
        if (assignment.OperatorToken.Kind == SyntaxKind.EqualsToken)
        {
            CompileExpression(assignment.Expression, targetType);
            assignedType = InferExpressionType(assignment.Expression);
        }
        else
        {
            if (!TryGetFlatNative(target.Receiver, target.NameToken.Text, "", 1, out NativeFunctionDescriptor? getter))
            {
                Report("FLET1231", $"Property '{target.NameToken.Text}' cannot be read, so it cannot be updated.",
                    target.Span);
                CompileExpression(assignment.Expression);
                assignedType = InferExpressionType(assignment.Expression);
            }
            else
            {
                Emit(OpCode.Duplicate, target.Span);
                _instructions.Add(new Instruction(OpCode.CallNative, getter!.Id, 1, target.Span,
                    _currentModule.Source.SourceIndex));
                CompileExpression(assignment.Expression);
                BinaryExpressionSyntax binary = CreateCompoundAssignmentExpression(target, assignment.OperatorToken,
                    assignment.Expression);
                ValidateBinaryOperator(binary);
                EmitBinaryOperator(binary);
                assignedType = InferBinaryType(binary);
            }
        }
        ValidateTypeCompatibility(assignedType, targetType, "property", target.NameToken.Text, assignment.Expression.Span);
        if (assignedType == FletTypeFacts.Any)
            EmitTypeCheck(targetType, assignment.Expression.Span);
        _instructions.Add(new Instruction(OpCode.CallNative, setter.Id, 2, assignment.Span,
            _currentModule.Source.SourceIndex));
        if (!valueRequired)
            Emit(OpCode.Pop, assignment.Span);
    }

    private void CompileIndexAssignmentExpression(
        IndexAssignmentExpressionSyntax assignment,
        bool valueRequired = true)
    {
        if (assignment.OperatorToken.Kind == SyntaxKind.QuestionQuestionEqualsToken)
        {
            CompileIndexCoalescingAssignment(assignment, valueRequired);
            return;
        }
        if (assignment.Target.IsSafe)
        {
            Report("FLET1244", "A safe index access cannot be assigned.", assignment.Target.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        ValidatePersistentIndexAssignment(assignment);
        ValidateReadOnlyIndexWrite(assignment.Target.Receiver, assignment.Target.Span);
        if (assignment.OperatorToken.Kind == SyntaxKind.EqualsToken)
        {
            ValidateListElementAssignment(assignment.Target.Receiver, assignment.Expression);
        }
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
        if (RejectUnsupportedCoalescingAssignment(target, operatorToken, expression, valueRequired))
            return;
        CompileReferenceTarget(target);
        string assignedType;
        if (operatorToken.Kind == SyntaxKind.EqualsToken)
        {
            CompileExpression(expression, targetType);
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
        if (TypeAnalysisFacts.RequiresNumericRuntimeTypeCheck(assignedType, targetType))
            EmitTypeCheck(targetType!, expression.Span);
        EmitCopyIfStruct(SelectCopyType(targetType, assignedType), expression.Span);
        Emit(
            valueRequired ? OpCode.StoreReference : OpCode.StoreReferenceDiscard,
            TextSpan.FromBounds(target.Span.Start, expression.Span.End));
    }

    private void CompileIndexExpression(IndexExpressionSyntax index)
    {
        if (index.IsSafe)
        {
            CompileSafeIndexExpression(index);
            return;
        }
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

    private void CompileInterpolatedStringExpression(InterpolatedStringExpressionSyntax interpolatedString)
    {
        bool hasValue = false;
        bool reportedMissingStringConversion = false;
        bool hasStringConversion = TryResolveNativeFunction("str", out NativeFunctionDescriptor? stringConversion) &&
            stringConversion is not null;

        foreach (InterpolatedStringPartSyntax part in interpolatedString.Parts)
        {
            if (part is InterpolatedStringTextPartSyntax text)
            {
                if (text.Value.Length == 0)
                    continue;

                Emit(OpCode.LoadConstant, AddConstant(FletValue.FromString(text.Value)), text.Span);
            }
            else if (part is InterpolatedStringExpressionPartSyntax expressionPart)
            {
                CompileExpression(expressionPart.Expression);
                if (hasStringConversion)
                {
                    _instructions.Add(new Instruction(
                        OpCode.CallNative,
                        stringConversion!.Id,
                        1,
                        expressionPart.Expression.Span,
                        _currentModule.Source.SourceIndex));
                }
                else
                {
                    if (!reportedMissingStringConversion)
                    {
                        Report(
                            "FLET1204",
                            "String interpolation requires the standard 'str' conversion function.",
                            expressionPart.Span);
                        reportedMissingStringConversion = true;
                    }
                    Emit(OpCode.Pop, expressionPart.Expression.Span);
                    Emit(OpCode.LoadConstant, AddConstant(FletValue.FromString(string.Empty)), expressionPart.Span);
                }
            }
            else
            {
                continue;
            }

            if (hasValue)
                Emit(OpCode.Add, part.Span);
            hasValue = true;
        }

        if (!hasValue)
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromString(string.Empty)), interpolatedString.Span);
    }

    private void CompileListExpression(ListExpressionSyntax list)
    {
        foreach (ExpressionSyntax element in list.Elements)
        {
            CompileExpression(element);
            EmitCopyIfStruct(InferExpressionType(element), element.Span);
        }
        Emit(OpCode.CreateList, list.Elements.Count, list.Span);
    }

    private void CompileGenericConstructionExpression(GenericConstructionExpressionSyntax construction)
    {
        if (TryCompileExplicitGenericConstruction(construction))
            return;
        ValidateTypeReference(construction.Type);
        if (TryCompileWorkerChannelConstruction(construction))
            return;
        if (TryCompileElementCollectionConstruction(construction))
            return;
        bool isSupportedList = construction.Type.BaseName == FletTypeFacts.List &&
            construction.Type.TypeArguments.Count == 1 &&
            !construction.Type.IsNullable;
        bool isSupportedMap = construction.Type.BaseName == FletTypeFacts.Map &&
            construction.Type.TypeArguments.Count == 2 &&
            !construction.Type.IsNullable;
        bool isSupportedOptional = construction.Type.BaseName == FletTypeFacts.Optional &&
            construction.Type.TypeArguments.Count == 1 &&
            !construction.Type.IsNullable;
        if (!isSupportedList && !isSupportedMap && !isSupportedOptional)
        {
            Report(
                "FLET1225",
                $"Generic construction is supported for List<T>, Map<K, V>, Optional<T>, Set<T>, Deque<T>, " +
                $"and PriorityQueue<T>, not '{construction.Type.Name}'.",
                construction.Type.Span);
        }

        int maximumArguments = isSupportedOptional ? 1 : 0;
        if (construction.Arguments.Count > maximumArguments)
        {
            Report(
                "FLET1205",
                $"{construction.Type.BaseName} expects at most {maximumArguments} argument(s), " +
                $"but received {construction.Arguments.Count}.",
                construction.Span);
        }

        if (isSupportedOptional)
        {
            if (construction.Arguments.Count == 0)
            {
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), construction.Span);
                return;
            }

            ExpressionSyntax value = construction.Arguments[0];
            string valueType = construction.Type.TypeArguments[0].Name;
            CompileExpression(value);
            ValidateTypeCompatibility(InferExpressionType(value), valueType, "Optional value", "value", value.Span);
            EmitTypeCheck(valueType, value.Span);
            for (int index = 1; index < construction.Arguments.Count; index++)
            {
                CompileValueArgument(construction.Arguments[index]);
                Emit(OpCode.Pop, construction.Arguments[index].Span);
            }
            return;
        }

        foreach (ExpressionSyntax argument in construction.Arguments)
        {
            CompileValueArgument(argument);
            Emit(OpCode.Pop, argument.Span);
        }

        if (isSupportedMap)
            Emit(OpCode.CreateMap, 0, construction.Span);
        else if (isSupportedList)
        {
            Emit(OpCode.CreateList, 0, construction.Span);
            TagCreatedListForm(EncodeRuntimeTypeName(_currentModule, construction.Type.Name));
        }
        else
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), construction.Span);
    }

    private void CompileMapExpression(MapExpressionSyntax map)
    {
        foreach (MapEntrySyntax entry in map.Entries)
        {
            CompileExpression(entry.Key);
            EmitCopyIfStruct(InferExpressionType(entry.Key), entry.Key.Span);
            CompileExpression(entry.Value);
            EmitCopyIfStruct(InferExpressionType(entry.Value), entry.Value.Span);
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
        if (binary.OperatorToken.Kind == SyntaxKind.QuestionQuestionToken)
        {
            CompileNullCoalescingExpression(binary);
            return;
        }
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

    private void CompileNullCoalescingExpression(BinaryExpressionSyntax binary)
    {
        ValidateBinaryOperator(binary);
        CompileExpression(binary.Left);
        Emit(OpCode.Duplicate, binary.Left.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), binary.Left.Span);
        Emit(OpCode.Equal, binary.Left.Span);
        int keepLeft = EmitJump(OpCode.JumpIfFalse, binary.Span);
        Emit(OpCode.Pop, binary.Span);
        CompileExpression(binary.Right);
        string leftType = InferCoalescingLeftType(binary.Left);
        // `T? ?? T` is a T: the type checker says so (InferCoalescingType), and the code says it too, so the
        // typed tiers see a T where the two paths meet. The fallback is checked against T, and the left value,
        // which the test above proved is not null, meets the same check — one that cannot fail. A fallback
        // that may be null (or a dynamic one) keeps the result optional, checked against T? as before.
        string? coalesced = FletTypeFacts.IsNullableType(leftType)
            ? CoalescedValueType(leftType, InferCoalescingType(binary))
            : null;
        if (FletTypeFacts.IsNullableType(leftType))
            EmitTypeCheck(coalesced ?? leftType, binary.Right.Span);
        int end = EmitJump(OpCode.Jump, binary.Span);
        PatchJump(keepLeft, _instructions.Count);
        if (coalesced is not null)
            EmitTypeCheck(coalesced, binary.Left.Span);
        PatchJump(end, _instructions.Count);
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
        if (operandType == FletTypeFacts.Any || operandType == FletTypeFacts.Number ||
            IsDimensionalType(operandType))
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
        string leftType = InferExpressionType(binary.Left);
        string rightType = InferExpressionType(binary.Right);
        if (ValidateUnitBinaryOperator(binary, leftType, rightType))
            return;
        if (operatorKind is SyntaxKind.EqualsEqualsToken or SyntaxKind.BangEqualsToken)
        {
            return;
        }

        if (operatorKind == SyntaxKind.QuestionQuestionToken)
        {
            ValidateCoalescingOperands(binary, InferCoalescingLeftType(binary.Left), rightType);
            return;
        }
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

    private void CompileCallExpression(CallExpressionSyntax call, string? expectedType = null)
    {
        if (call.Target is MemberAccessExpressionSyntax callee && _calledMembers.Add(callee))
        {
            try
            {
                CompileCallExpressionCore(call, expectedType);
            }
            finally
            {
                _calledMembers.Remove(callee);
            }
            return;
        }
        CompileCallExpressionCore(call, expectedType);
    }

    private void CompileCallExpressionCore(CallExpressionSyntax call, string? expectedType)
    {
        if (TryCompileCopyIntrinsic(call) || TryCompileCopyCall(call))
            return;
        if (TryCompileIteratorChain(call))
            return;
        if (TryCompileUiCall(call, expectedType))
            return;
        if (TryCompileInferredCollectionConstruction(call))
            return;
        if (TryCompileFutureCall(call, expectedType))
            return;
        if (TryCompileWorkerCall(call))
            return;
        if (call.Target is MemberAccessExpressionSyntax memberAccess)
        {
            if (CompileEnumConstructor(call, memberAccess, expectedType))
                return;
            if (ReportConstantMemberMisuse(memberAccess, "called"))
            {
                foreach (ExpressionSyntax argument in call.Arguments)
                {
                    CompileExpression(argument);
                    Emit(OpCode.Pop, argument.Span);
                }
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
                return;
            }
            if (TryGetQualifiedModuleMemberName(memberAccess, out string? qualifiedName))
            {
                CompileQualifiedModuleCall(call, qualifiedName, memberAccess.Span, expectedType);
                return;
            }
            if (!IsNamedConstructorReference(memberAccess) &&
                FletTypeFacts.IsFunctionType(InferMemberAccessType(memberAccess)))
                CompileCallValue(call);
            else
                CompileMemberMethodCall(call, memberAccess);
            return;
        }

        if (call.Target is not NameExpressionSyntax name)
        {
            string targetType = InferExpressionType(call.Target);
            if (targetType != FletTypeFacts.Any && !FletTypeFacts.IsFunctionType(targetType))
            {
                Report("FLET1203", "The called expression is not a function value.", call.Target.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
                return;
            }
            CompileCallValue(call);
            return;
        }

        if (name.IdentifierToken.Kind == SyntaxKind.SuperKeyword)
        {
            CompileSuperConstructorCall(call, null);
            return;
        }

        if (TryLookupVariable(name.IdentifierToken.Text, out _))
        {
            CompileCallValue(call);
            return;
        }

        string functionName = name.IdentifierToken.Text;
        if (functionName == FletTypeFacts.Error)
        {
            call = RejectNamedArguments(call, "'Error' takes positional arguments only.");
            if (call.Arguments.Count is < 1 or > 2)
            {
                Report("FLET1205", "Error expects a message or code and message.", call.Span);
            }
            foreach (ExpressionSyntax argument in call.Arguments)
            {
                CompileExpression(argument);
                EmitTypeCheck(FletTypeFacts.String, argument.Span);
            }
            Emit(OpCode.CreateError, call.Arguments.Count, call.Span);
            return;
        }

        if (TryResolveNewtype(functionName, out NewtypeBuilder? newtypeBuilder) && newtypeBuilder is not null)
        {
            CompileNewtypeConstruction(call, newtypeBuilder);
            return;
        }
        if (TryGetResultConstructorVariant(call, out int resultVariantIndex))
        {
            CompileResultConstructor(call, resultVariantIndex, expectedType);
            return;
        }

        CompileResolvedCall(call, functionName, name.Span, expectedType);
    }

    private void CompileQualifiedModuleCall(CallExpressionSyntax call, string functionName, TextSpan nameSpan,
        string? expectedType = null)
    {
        if (TryResolveNewtype(functionName, out NewtypeBuilder? newtypeBuilder) && newtypeBuilder is not null)
        {
            CompileNewtypeConstruction(call, newtypeBuilder);
            return;
        }
        CompileResolvedCall(call, functionName, nameSpan, expectedType);
    }

    /// <summary>
    /// A call by name once newtypes (and, unqualified, Result's constructors) are ruled out: a record or a class
    /// constructed, a Froglet function, else a native function — FLET1204 when there is none.
    /// </summary>
    private void CompileResolvedCall(CallExpressionSyntax call, string functionName, TextSpan nameSpan,
        string? expectedType)
    {
        if (TryResolveRecord(functionName, out RecordBuilder? recordBuilder) && recordBuilder is not null)
        {
            CompileRecordConstruction(call, recordBuilder, expectedType);
            return;
        }
        if (TryResolveClass(functionName, out ClassBuilder? classBuilder) && classBuilder is not null)
        {
            CompileClassConstruction(call, functionName, classBuilder);
            return;
        }

        if (TryResolveFunction(functionName, out FunctionBuilder? fletFunction) && fletFunction is not null)
        {
            CompileFunctionCallSite(call, fletFunction, functionName, expectedType);
            return;
        }

        if (!TryResolveNativeFunction(functionName, out NativeFunctionDescriptor? function) || function is null)
        {
            Report("FLET1204", $"Undefined function '{functionName}'.", nameSpan);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }
        if (TryCompileDomHelperCall(call, function, expectedType))
            return;
        if (TryCompileUntypedJsonEncode(call, function, expectedType))
            return;
        if (HasReifiedTypeParameters(function))
        {
            if (function.QualifiedName == JsonDecodeName)
                ReportUntypedJsonDecode(call.Span);
            CompileReifiedNativeCall(call, functionName, function, GetNativeTypeArguments(call, function, expectedType));
            return;
        }

        call = RejectNamedArguments(call, "native functions take positional arguments only.");
        int nativeArgumentCount = call.Arguments.Count;
        if (nativeArgumentCount < function.MinimumArguments || nativeArgumentCount > function.MaximumArguments)
        {
            string expected = function.MinimumArguments == function.MaximumArguments
                ? function.MinimumArguments.ToString()
                : $"between {function.MinimumArguments} and {function.MaximumArguments}";
            Report(
                "FLET1205",
                $"Function '{functionName}' expects {expected} argument(s), but received {nativeArgumentCount}.",
                call.Span);
        }

        if (TryCompileStandardFunctionCall(call, function))
            return;

        CompileNativeArguments(call, function.Interface);
        ValidateNativeFunctionArguments(call, function);
        _instructions.Add(new Instruction(
            OpCode.CallNative,
            function.Id,
            nativeArgumentCount,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    private void CompileClassConstruction(
        CallExpressionSyntax call,
        string visibleTypeName,
        ClassBuilder classBuilder,
        string? constructorName = null)
    {
        if (classBuilder.IsInterface)
        {
            Report("FLET1427", $"Interface '{visibleTypeName}' cannot be instantiated.", call.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }
        if (classBuilder.IsAbstract)
        {
            Report("FLET1428", $"Abstract class '{visibleTypeName}' cannot be instantiated.", call.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        List<FunctionBuilder> constructors = constructorName is null
            ? classBuilder.UnnamedConstructors
            : classBuilder.NamedConstructors[constructorName];
        if (constructors.Count > 1)
        {
            CompileOverloadedCall(call,
                constructorName is null ? visibleTypeName : $"{visibleTypeName}.{constructorName}",
                constructors.Select(ConstructorCandidate).ToList(), null,
                (boundCall, _, candidate) => CompileConstructorCall(boundCall, visibleTypeName, classBuilder,
                    constructorName, (FunctionBuilder)candidate.Callee));
            return;
        }
        FunctionBuilder? constructor = constructors.FirstOrDefault();
        if (classBuilder.ExtendsBuiltInError && constructor is null)
        {
            CompileImplicitErrorConstructor(call, classBuilder);
            return;
        }
        CompileConstructorCall(call, visibleTypeName, classBuilder, constructorName, constructor);
    }

    /// <summary>Allocates an instance and runs <paramref name="constructor"/> (none: the fields' defaults only).</summary>
    private void CompileConstructorCall(
        CallExpressionSyntax call,
        string visibleTypeName,
        ClassBuilder classBuilder,
        string? constructorName,
        FunctionBuilder? constructor)
    {
        string description = constructorName is null
            ? $"Constructor '{visibleTypeName}'"
            : $"Constructor '{visibleTypeName}.{constructorName}'";
        IReadOnlyList<ParameterSyntax> constructorParameters = constructor?.Parameters ?? [];
        call = BindCallArguments(call, constructorParameters, description, out bool missing);
        if (!missing && !IsArityValid(call, constructorParameters))
        {
            Report(
                "FLET1205",
                $"{description} expects {DescribeExpectedArguments(constructorParameters)} " +
                $"argument(s), but received {call.Arguments.Count}.",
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
    }

    private void CompileImplicitErrorConstructor(CallExpressionSyntax call, ClassBuilder classBuilder)
    {
        call = RejectNamedArguments(call, "implicit Error constructors take positional arguments only.");
        FieldBuilder[] fields = classBuilder.DeclaredFields.Values.ToArray();
        if (call.Arguments.Count != fields.Length)
        {
            Report(
                "FLET1205",
                $"Error constructor '{classBuilder.Name}' expects {fields.Length} argument(s), " +
                $"but received {call.Arguments.Count}.",
                call.Span);
        }

        Emit(OpCode.CreateObject, classBuilder.Id, call.Span);
        int count = Math.Min(call.Arguments.Count, fields.Length);
        for (int index = 0; index < count; index++)
        {
            ExpressionSyntax argument = call.Arguments[index];
            FieldBuilder field = classBuilder.Fields[fields[index].Name];
            Emit(OpCode.Duplicate, argument.Span);
            CompileValueArgument(argument);
            ValidateTypeCompatibility(
                InferExpressionType(argument),
                field.TypeName,
                "field",
                field.Name,
                argument.Span);
            Emit(OpCode.InitializeObjectField, field.Slot, argument.Span);
            Emit(OpCode.Pop, argument.Span);
        }
        for (int index = count; index < call.Arguments.Count; index++)
        {
            CompileValueArgument(call.Arguments[index]);
            Emit(OpCode.Pop, call.Arguments[index].Span);
        }

        FieldBuilder? messageSource = fields.FirstOrDefault(field => field.TypeName == FletTypeFacts.String);
        if (messageSource is null)
            return;

        FieldBuilder messageField = classBuilder.Fields["message"];
        FieldBuilder resolvedSource = classBuilder.Fields[messageSource.Name];
        Emit(OpCode.Duplicate, call.Span);
        Emit(OpCode.Duplicate, call.Span);
        Emit(OpCode.GetObjectField, resolvedSource.Slot, call.Span);
        Emit(OpCode.InitializeObjectField, messageField.Slot, call.Span);
        Emit(OpCode.Pop, call.Span);
    }

    private void CompileMemberAccessExpression(MemberAccessExpressionSyntax memberAccess)
    {
        if (TryGetEnumVariant(memberAccess, out EnumBuilder? enumBuilder, out int enumVariantIndex) &&
            enumBuilder is not null)
        {
            CompileEnumMember(memberAccess, enumBuilder, enumVariantIndex);
            return;
        }
        if (TryGetQualifiedModuleMemberName(memberAccess, out string? qualifiedName) &&
            TryResolveFunction(qualifiedName, out FunctionBuilder? function) && function is not null)
        {
            if (IsStyleRead(memberAccess, function))
            {
                CompileCallExpression(StyleReadCall(memberAccess));
                return;
            }
            if (!TrySelectFunctionValue(memberAccess, qualifiedName, function, out FunctionBuilder? chosen))
                return;
            RejectGenericFunctionValue(chosen!, memberAccess.Span);
            Emit(OpCode.MakeClosure, chosen!.Id, memberAccess.Span);
            return;
        }
        if (TryCompileConstantMemberAccess(memberAccess))
            return;
        if (memberAccess.IsSafe)
        {
            CompileSafeMemberAccess(memberAccess);
            return;
        }
        if (CompileOptionalMemberAccess(memberAccess))
            return;
        ValidateNonNullableReceiver(memberAccess);
        if (TryCompileNewtypeMember(memberAccess))
            return;

        if (InferExpressionType(memberAccess.Receiver) == FletTypeFacts.Length)
        {
            string lengthMember = memberAccess.NameToken.Text;
            if (lengthMember is "value" or "unit")
            {
                CompileExpression(memberAccess.Receiver);
                Emit(OpCode.GetNativeProperty, AddConstant(FletValue.FromString(lengthMember)), memberAccess.Span);
                return;
            }

            Report("FLET1218", $"Type 'Length' has no property '{lengthMember}'.", memberAccess.NameToken.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
            return;
        }

        if (TryResolveTypeReceiver(memberAccess.Receiver, out ClassBuilder? staticType) && staticType is not null)
        {
            if (staticType.NamedConstructors.TryGetValue(memberAccess.NameToken.Text,
                    out List<FunctionBuilder>? namedConstructors))
            {
                FunctionBuilder? chosenConstructor = namedConstructors.Count == 1
                    ? namedConstructors[0]
                    : SelectOverloadForValue(namedConstructors, GetExpectedTypeHint(memberAccess),
                        constructor => (constructor.Parameters, constructor.Module));
                if (chosenConstructor is null)
                {
                    ReportOverloadedValue($"{staticType.Name}.{memberAccess.NameToken.Text}",
                        namedConstructors.Select(ConstructorCandidate).ToList(), memberAccess.Span);
                    return;
                }
                CompileConstructorValue(staticType, chosenConstructor, memberAccess.Span);
                return;
            }
            if (!staticType.StaticFields.TryGetValue(memberAccess.NameToken.Text, out FieldBuilder? staticField))
            {
                Report("FLET1438", $"Type '{staticType.Name}' has no static field '{memberAccess.NameToken.Text}'.",
                    memberAccess.NameToken.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                return;
            }
            if (!CanAccessField(staticField, staticType))
            {
                Report("FLET1411", $"Static field '{staticField.Name}' is private to type '{staticType.Name}'.",
                    memberAccess.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                return;
            }
            Emit(OpCode.LoadGlobal, staticField.GlobalSlot, memberAccess.Span);
            return;
        }

        if (TryResolveReceiverRecord(memberAccess.Receiver, out RecordBuilder? recordBuilder) &&
            recordBuilder is not null)
        {
            if (!TryGetRecordField(recordBuilder, memberAccess.NameToken.Text, out int fieldIndex))
            {
                Report("FLET1271", $"Record '{recordBuilder.Name}' has no field '{memberAccess.NameToken.Text}'.",
                    memberAccess.NameToken.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                return;
            }
            CompileExpression(memberAccess.Receiver);
            EmitRecordInstruction(OpCode.GetRecordField, fieldIndex, recordBuilder.Id, memberAccess.Span);
            return;
        }

        if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) && classBuilder is not null)
        {
            if (!classBuilder.Fields.TryGetValue(memberAccess.NameToken.Text, out FieldBuilder? field))
            {
                Report(
                    "FLET1403",
                    $"Class '{classBuilder.Name}' has no field '{memberAccess.NameToken.Text}'" +
                    NarrowingNote(memberAccess.Receiver) + ".",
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
        if (IsWorkerStepMember(memberAccess))
        {
            Emit(OpCode.GetNativeProperty, AddConstant(FletValue.FromString(memberName)), memberAccess.Span);
            return;
        }
        IReadOnlyList<NativeMemberDescriptor> candidates = GetMemberCandidatesForReceiver(
            memberName,
            NativeMemberKind.Property,
            memberAccess.Receiver);
        if (candidates.Count == 0)
        {
            ReportMissingMember(memberName, NativeMemberKind.Property, memberAccess);
            return;
        }

        if (TryGetFlatNative(memberAccess.Receiver, memberName, "", 1, out NativeFunctionDescriptor? flatGetter))
        {
            _instructions.Add(new Instruction(OpCode.CallNative, flatGetter!.Id, 1, memberAccess.Span,
                _currentModule.Source.SourceIndex));
            return;
        }

        Emit(OpCode.GetNativeProperty, AddConstant(FletValue.FromString(memberName)), memberAccess.Span);
    }

    private void CompileMemberMethodCall(CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess)
    {
        ValidateReadOnlyMethodCall(memberAccess);
        if (memberAccess.IsSafe)
        {
            CompileSafeMemberMethodCall(call, memberAccess);
            return;
        }
        if (CompileOptionalMethodCall(call, memberAccess))
            return;
        ValidateNonNullableReceiver(memberAccess);

        if (TryResolveTypeReceiver(memberAccess.Receiver, out ClassBuilder? staticType) && staticType is not null)
        {
            if (staticType.NamedConstructors.ContainsKey(memberAccess.NameToken.Text))
            {
                CompileClassConstruction(call, staticType.Name, staticType, memberAccess.NameToken.Text);
                return;
            }
            CompileStaticMethodCall(call, memberAccess, staticType);
            return;
        }

        if (memberAccess.Receiver is NameExpressionSyntax { IdentifierToken.Text: "super" })
        {
            if (TryResolveSuperConstructor(memberAccess.NameToken.Text, out _))
            {
                CompileSuperConstructorCall(call, memberAccess.NameToken.Text);
                return;
            }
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

    private bool CompileOptionalMemberAccess(MemberAccessExpressionSyntax memberAccess)
    {
        string receiverType = InferExpressionType(memberAccess.Receiver);
        if (!FletTypeFacts.TryGetOptionalValueType(receiverType, out string valueType))
            return false;

        switch (memberAccess.NameToken.Text)
        {
            case "hasValue":
                CompileExpression(memberAccess.Receiver);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                Emit(OpCode.NotEqual, memberAccess.Span);
                return true;
            case "value":
                CompileExpression(memberAccess.Receiver);
                EmitTypeCheck(valueType, memberAccess.Span);
                return true;
            default:
                return false;
        }
    }

    private bool CompileOptionalMethodCall(CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess)
    {
        string receiverType = InferExpressionType(memberAccess.Receiver);
        if (!FletTypeFacts.TryGetOptionalValueType(receiverType, out string valueType) ||
            memberAccess.NameToken.Text != "orElse")
        {
            return false;
        }

        if (call.Arguments.Count != 1)
        {
            Report(
                "FLET1205",
                $"Method 'orElse' expects 1 argument(s), but received {call.Arguments.Count}.",
                call.Span);
        }

        CompileExpression(memberAccess.Receiver);
        Emit(OpCode.Duplicate, memberAccess.Receiver.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Receiver.Span);
        Emit(OpCode.Equal, memberAccess.Receiver.Span);
        int usePresentValue = EmitJump(OpCode.JumpIfFalse, call.Span);
        Emit(OpCode.Pop, call.Span);
        if (call.Arguments.Count > 0)
        {
            ExpressionSyntax fallback = call.Arguments[0];
            CompileExpression(fallback);
            ValidateTypeCompatibility(
                InferExpressionType(fallback),
                valueType,
                "Optional fallback",
                "fallback",
                fallback.Span);
            EmitTypeCheck(valueType, fallback.Span);
        }
        else
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
        }
        for (int index = 1; index < call.Arguments.Count; index++)
        {
            CompileValueArgument(call.Arguments[index]);
            Emit(OpCode.Pop, call.Arguments[index].Span);
        }
        int end = EmitJump(OpCode.Jump, call.Span);
        PatchJump(usePresentValue, _instructions.Count);
        EmitTypeCheck(valueType, memberAccess.Receiver.Span);
        PatchJump(end, _instructions.Count);
        return true;
    }

    private void CompileSafeMemberAccess(MemberAccessExpressionSyntax memberAccess)
    {
        string resultType = InferMemberAccessType(memberAccess);
        CompileSafeReceiver(memberAccess, resultType, safeMember => CompileMemberAccessExpression(safeMember));
    }

    private void CompileSafeMemberMethodCall(CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess)
    {
        string resultType = InferMethodCallType(call, memberAccess);
        CompileSafeReceiver(memberAccess, resultType, safeMember =>
        {
            CallExpressionSyntax safeCall = new(
                safeMember,
                call.OpenParenthesisToken,
                call.Arguments,
                call.CloseParenthesisToken);
            CompileMemberMethodCall(safeCall, safeMember);
        });
    }

    private void CompileSafeReceiver(
        MemberAccessExpressionSyntax memberAccess,
        string resultType,
        Action<MemberAccessExpressionSyntax> compileAccess)
    {
        string receiverType = FletTypeFacts.GetNonNullableTypeName(InferExpressionType(memberAccess.Receiver));
        VariableSymbol receiver = AllocateTemporary("safe-receiver", receiverType) with
        {
            TypeName = receiverType,
            InferredTypeName = receiverType
        };
        string temporaryName = $"$safe_receiver_{_temporaryCounter}";
        SyntaxToken identifier = new(SyntaxKind.IdentifierToken, memberAccess.Receiver.Span.Start, temporaryName);
        Dictionary<string, VariableSymbol> safeScope = new(StringComparer.Ordinal)
        {
            [temporaryName] = receiver
        };

        CompileExpression(memberAccess.Receiver);
        EmitStore(receiver, memberAccess.Receiver.Span);
        EmitLoad(receiver, memberAccess.Receiver.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Receiver.Span);
        Emit(OpCode.Equal, memberAccess.Receiver.Span);
        int jumpToAccess = EmitJump(OpCode.JumpIfFalse, memberAccess.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
        EmitTypeCheck(resultType, memberAccess.Span);
        int jumpToEnd = EmitJump(OpCode.Jump, memberAccess.Span);

        PatchJump(jumpToAccess, _instructions.Count);
        _scopes.Add(safeScope);
        SyntaxToken dotToken = new(SyntaxKind.DotToken, memberAccess.DotToken.Position, ".");
        compileAccess(new MemberAccessExpressionSyntax(
            new NameExpressionSyntax(identifier),
            dotToken,
            memberAccess.NameToken));
        EmitTypeCheck(resultType, memberAccess.Span);
        PopScope();
        PatchJump(jumpToEnd, _instructions.Count);
    }

    private void CompileObjectMethodCall(
        CallExpressionSyntax call,
        MemberAccessExpressionSyntax memberAccess,
        ClassBuilder classBuilder)
    {
        List<MethodBuilder> methods = FindMethods(classBuilder.Methods, memberAccess.NameToken.Text);
        if (methods.Count == 0)
        {
            Report(
                "FLET1403",
                $"Class '{classBuilder.Name}' has no method '{memberAccess.NameToken.Text}'" +
                NarrowingNote(memberAccess.Receiver) + ".",
                memberAccess.NameToken.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }
        if (methods.Count == 1)
        {
            CompileObjectMethodCallTo(call, memberAccess.Receiver, classBuilder, methods[0], memberAccess.NameToken.Text);
            return;
        }
        CompileOverloadedCall(call, $"{classBuilder.Name}.{memberAccess.NameToken.Text}",
            methods.Select(MethodCandidate).ToList(), memberAccess.Receiver,
            (boundCall, receiver, candidate) => CompileObjectMethodCallTo(
                boundCall, receiver!, classBuilder, (MethodBuilder)candidate.Callee, memberAccess.NameToken.Text));
    }

    private void CompileObjectMethodCallTo(
        CallExpressionSyntax call,
        ExpressionSyntax receiver,
        ClassBuilder classBuilder,
        MethodBuilder method,
        string methodName)
    {
        call = BindCallArguments(
            call,
            method.Parameters,
            $"Method '{classBuilder.Name}.{methodName}'",
            out bool missing);
        if (!missing && !IsArityValid(call, method.Parameters))
        {
            Report(
                "FLET1205",
                $"Method '{methodName}' expects {DescribeExpectedArguments(method.Parameters)} " +
                $"argument(s), but received {call.Arguments.Count}.",
                call.Span);
        }

        ValidateMethodCallThroughView(receiver, method, methodName, call.Span);
        CompileExpression(receiver);
        CompileFunctionArguments(call, method.Parameters, method.DeclaringType.Module);
        ValidateFunctionArguments(call, method.Parameters, method.DeclaringType.Module);
        _instructions.Add(new Instruction(
            OpCode.CallObjectMethod,
            AddConstant(FletValue.FromString(method.RuntimeName)),
            call.Arguments.Count,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    private void CompileStaticMethodCall(
        CallExpressionSyntax call,
        MemberAccessExpressionSyntax memberAccess,
        ClassBuilder classBuilder)
    {
        List<MethodBuilder> staticMethods = FindMethods(classBuilder.StaticMethods, memberAccess.NameToken.Text);
        if (staticMethods.Count > 1)
        {
            CompileOverloadedCall(call, $"{classBuilder.Name}.{memberAccess.NameToken.Text}",
                staticMethods.Select(MethodCandidate).ToList(), null,
                (boundCall, _, candidate) => CompileStaticMethodCallTo(boundCall, classBuilder,
                    (MethodBuilder)candidate.Callee));
            return;
        }
        MethodBuilder? method = staticMethods.FirstOrDefault();
        if (method?.Implementation is null)
        {
            Report("FLET1438",
                $"Type '{classBuilder.Name}' has no static method or named constructor " +
                $"'{memberAccess.NameToken.Text}'.",
                memberAccess.NameToken.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }
        CompileStaticMethodCallTo(call, classBuilder, method);
    }

    private void CompileStaticMethodCallTo(CallExpressionSyntax call, ClassBuilder classBuilder, MethodBuilder method)
    {
        if (method.Implementation is null)
        {
            CompileDiscardedArguments(call);
            return;
        }
        call = BindCallArguments(
            call,
            method.Parameters,
            $"Static method '{classBuilder.Name}.{method.Name}'",
            out bool missingStatic);
        if (!missingStatic && !IsArityValid(call, method.Parameters))
        {
            Report("FLET1205", $"Static method '{classBuilder.Name}.{method.Name}' expects " +
                $"{DescribeExpectedArguments(method.Parameters)} argument(s), but received {call.Arguments.Count}.",
                call.Span);
        }
        CompileFunctionArguments(call, method.Parameters, method.DeclaringType.Module);
        ValidateFunctionArguments(call, method.Parameters, method.DeclaringType.Module);
        _instructions.Add(new Instruction(
            OpCode.CallFlet,
            method.Implementation.Id,
            call.Arguments.Count,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    private void CompileSuperMethodCall(CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess)
    {
        if (TryResolveSuperMethods(memberAccess.NameToken.Text, out List<MethodBuilder> overloads) &&
            overloads.Count > 1)
        {
            CompileOverloadedCall(call, $"super.{memberAccess.NameToken.Text}",
                overloads.Select(MethodCandidate).ToList(), null,
                (boundCall, _, candidate) => CompileSuperMethodCallTo(boundCall, memberAccess,
                    (MethodBuilder)candidate.Callee));
            return;
        }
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

        CompileSuperMethodCallTo(call, memberAccess, method);
    }

    private void CompileSuperMethodCallTo(
        CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess, MethodBuilder method)
    {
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

        call = BindCallArguments(
            call,
            method.Implementation.Parameters,
            $"Method 'super.{memberAccess.NameToken.Text}'",
            out _);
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
        string memberName = memberAccess.NameToken.Text;
        IReadOnlyList<NativeMemberDescriptor> candidates = GetMemberCandidatesForReceiver(
            memberName,
            NativeMemberKind.Method,
            memberAccess.Receiver);
        NativeMemberDescriptor? callable = candidates.FirstOrDefault(candidate =>
            call.Arguments.Count >= candidate.MinimumArguments &&
            call.Arguments.Count <= candidate.MaximumArguments &&
            candidate.Interface is not null);

        CompileExpression(memberAccess.Receiver);
        CompileNativeArguments(call, callable?.Interface);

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

        // A typed list's add takes what its element type takes, optional elements included: the native's 'value: Any'
        // would refuse an Int? for a List<Int?>, so ValidateTypedListMemberArguments checks that argument alone.
        bool typedListAdd = memberName == "add" &&
            FletTypeFacts.TryGetListElementType(InferExpressionType(memberAccess.Receiver), out string addElement) &&
            addElement != FletTypeFacts.Any;
        ValidateNativeMemberArguments(call, candidates, skipFirst: typedListAdd);
        ValidateTypedListMemberArguments(call, memberAccess);
        ValidateTypedMapMemberArguments(call, memberAccess);
        ValidateTypedElementCollectionMemberArguments(call, memberAccess);

        if (TryGetFlatNative(memberAccess.Receiver, memberName, "", argumentCount + 1,
                out NativeFunctionDescriptor? flatMethod))
        {
            _instructions.Add(new Instruction(OpCode.CallNative, flatMethod!.Id, argumentCount + 1, call.Span,
                _currentModule.Source.SourceIndex));
            return;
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
                if (variable.Initializer is not null)
                    ValidateRealTimeExpression(variable.Initializer, visitedFunctions);
                else
                    ValidateRealTimeDefaultCollection(variable);
                break;
            case ExpressionStatementSyntax expressionStatement:
                ValidateRealTimeExpression(expressionStatement.Expression, visitedFunctions);
                break;
            case MatchStatementSyntax match:
                ValidateRealTimeMatch(match.Subject, match.Arms, visitedFunctions);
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
            case DeferStatementSyntax deferStatement:
                ValidateRealTimeExpression(deferStatement.Expression, visitedFunctions);
                break;
            case UsingStatementSyntax usingStatement:
                if (usingStatement.Declaration.Initializer is not null)
                    ValidateRealTimeExpression(usingStatement.Declaration.Initializer, visitedFunctions);
                ValidateRealTimeStatement(usingStatement.Body, visitedFunctions);
                break;
            case TryStatementSyntax tryStatement:
                ValidateRealTimeStatement(tryStatement.TryBody, visitedFunctions);
                foreach (CatchClauseSyntax catchClause in tryStatement.CatchClauses)
                    ValidateRealTimeStatement(catchClause.Body, visitedFunctions);
                if (tryStatement.FinallyClause is not null)
                    ValidateRealTimeStatement(tryStatement.FinallyClause.Body, visitedFunctions);
                break;
            case ThrowStatementSyntax throwStatement:
                if (throwStatement.Expression is not null)
                    ValidateRealTimeExpression(throwStatement.Expression, visitedFunctions);
                break;
            case EmitStatementSyntax emitStatement:
                foreach (ExpressionSyntax argument in emitStatement.Arguments)
                    ValidateRealTimeExpression(argument, visitedFunctions);
                // Synchronous emission runs every handler inside the real-time callback, so the
                // complete transitive handler path shares the caller's real-time constraints.
                if (ResolveEventContract(emitStatement.EventName) is { IsNative: false } emittedContract &&
                    _sourceEventHandlers.TryGetValue(
                        emittedContract.Identity,
                        out List<FunctionBuilder>? emittedHandlers))
                {
                    foreach (FunctionBuilder emittedHandler in emittedHandlers)
                        ValidateRealTimeFunction(emittedHandler, visitedFunctions);
                }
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
                if (FletTypeFacts.IsMapType(InferExpressionType(assignment.Target.Receiver)) ||
                    FletTypeFacts.TryGetCollectionEntryTypes(InferExpressionType(assignment.Target.Receiver),
                        FletTypeFacts.SortedMap, out _, out _))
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
            case CastExpressionSyntax cast:
                // A cast tests and never allocates.
                ValidateRealTimeExpression(cast.Expression, visitedFunctions);
                break;
            case MatchExpressionSyntax match:
                ValidateRealTimeMatch(match.Subject, match.Arms, visitedFunctions);
                break;
            case ResultPropagationExpressionSyntax propagation:
                ValidateRealTimeExpression(propagation.Expression, visitedFunctions);
                break;
            case IfExpressionSyntax conditional:
                ValidateRealTimeExpression(conditional.Condition, visitedFunctions);
                ValidateRealTimeExpression(conditional.ThenExpression, visitedFunctions);
                ValidateRealTimeExpression(conditional.ElseExpression, visitedFunctions);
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
            case GenericConstructionExpressionSyntax construction:
                foreach (ExpressionSyntax argument in construction.Arguments)
                    ValidateRealTimeExpression(argument, visitedFunctions);
                Report(
                    "FLET5004",
                    $"{construction.Type.BaseName} construction allocates and is not allowed in a real-time callback.",
                    construction.Span);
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
        if (TryValidateRealTimeChain(call, visitedFunctions))
            return;
        if (call.Target is NameExpressionSyntax collectionName && TryGetInferredCollectionConstruction(call, out _))
        {
            foreach (ExpressionSyntax argument in call.Arguments)
                ValidateRealTimeExpression(argument, visitedFunctions);
            Report(
                "FLET5004",
                $"{collectionName.IdentifierToken.Text} construction allocates and is not allowed in a real-time callback.",
                call.Span);
            return;
        }
        if (call.Target is MemberAccessExpressionSyntax memberAccess)
        {
            if (TryGetQualifiedModuleMemberName(memberAccess, out string? qualifiedName))
            {
                foreach (ExpressionSyntax argument in call.Arguments)
                    ValidateRealTimeExpression(argument, visitedFunctions);
                if (TryResolveFunction(qualifiedName, out FunctionBuilder? aliasedFunction) &&
                    aliasedFunction is not null)
                {
                    foreach (FunctionBuilder overload in VisibleOverloads(aliasedFunction))
                        ValidateRealTimeFunction(overload, visitedFunctions);
                    return;
                }
                if (TryResolveNativeFunction(qualifiedName, out NativeFunctionDescriptor? aliasedNative) &&
                    aliasedNative is not null &&
                    !aliasedNative.RealTimeSafe)
                {
                    Report(
                        "FLET5004",
                        $"Native function '{aliasedNative.QualifiedName}' is not allowed in a real-time callback.",
                        call.Span);
                }
                return;
            }
            if (memberAccess.Receiver is NameExpressionSyntax { IdentifierToken.Text: "super" })
            {
                foreach (ExpressionSyntax argument in call.Arguments)
                    ValidateRealTimeExpression(argument, visitedFunctions);
                if (TryResolveSuperMethods(memberAccess.NameToken.Text, out List<MethodBuilder> superMethods))
                {
                    foreach (MethodBuilder superMethod in superMethods)
                    {
                        if (superMethod.Implementation is not null)
                            ValidateRealTimeFunction(superMethod.Implementation, visitedFunctions);
                    }
                }
                return;
            }
            if (TryResolveTypeReceiver(memberAccess.Receiver, out ClassBuilder? constructedClass) &&
                constructedClass is not null &&
                constructedClass.NamedConstructors.ContainsKey(memberAccess.NameToken.Text))
            {
                foreach (ExpressionSyntax argument in call.Arguments)
                    ValidateRealTimeExpression(argument, visitedFunctions);
                Report(
                    "FLET5004",
                    $"Creating '{constructedClass.Name}' allocates and is not allowed in a real-time callback.",
                    call.Span);
                return;
            }
            if (TryResolveTypeReceiver(memberAccess.Receiver, out ClassBuilder? staticReceiver) &&
                staticReceiver is not null &&
                FindMethods(staticReceiver.StaticMethods, memberAccess.NameToken.Text) is { Count: > 0 } staticMethods)
            {
                foreach (ExpressionSyntax argument in call.Arguments)
                    ValidateRealTimeExpression(argument, visitedFunctions);
                foreach (MethodBuilder staticMethod in staticMethods)
                {
                    if (staticMethod.Implementation is not null)
                        ValidateRealTimeFunction(staticMethod.Implementation, visitedFunctions);
                }
                return;
            }
            ValidateRealTimeExpression(memberAccess.Receiver, visitedFunctions);
            foreach (ExpressionSyntax argument in call.Arguments)
                ValidateRealTimeExpression(argument, visitedFunctions);
            if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) &&
                classBuilder is not null)
            {
                foreach (MethodBuilder method in FindMethods(classBuilder.Methods, memberAccess.NameToken.Text))
                {
                    if (method.Implementation is not null)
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
            foreach (FunctionBuilder overload in VisibleOverloads(fletFunction))
                ValidateRealTimeFunction(overload, visitedFunctions);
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

    private NativeMemberDescriptor[] GetMemberCandidates(string name, NativeMemberKind kind) =>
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
        bool memberExists = GetMemberCandidates(memberName, kind).Length > 0;
        if (receiverType != FletTypeFacts.Any && memberExists)
        {
            Report(
                "FLET1218",
                $"Type '{receiverType}' has no {displayKind} '{memberName}'" + NarrowingNote(memberAccess.Receiver) + ".",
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
        {
            ValidateCopyModifiers(parameter);
            ValidateTypeReference(parameter.Type);
        }
    }

    private void ValidateTypeReference(TypeReferenceSyntax? type)
    {
        if (type is null)
            return;
        if (type.IsFunction)
        {
            foreach (TypeReferenceSyntax parameterType in type.TypeArguments)
                ValidateTypeReference(parameterType);
            ValidateTypeReference(type.FunctionReturnType);
            return;
        }
        ValidateSortedKeyType(type);
        if (TryValidateGenericTypeReference(type))
            return;

        if (type.BaseName.Length > 0 &&
            !_host.IsKnownType(type.BaseName) &&
            !_currentModule.Classes.ContainsKey(type.BaseName) &&
            !_currentModule.Records.ContainsKey(type.BaseName) &&
            !_currentModule.Newtypes.ContainsKey(type.BaseName) &&
            !TryResolveEnum(type.BaseName, out _))
        {
            Report("FLET1214", $"Unknown type '{type.BaseName}'.", type.NameToken.Span);
        }

        foreach (TypeReferenceSyntax argument in type.TypeArguments)
            ValidateTypeReference(argument);

        if (type.IsNullable && !FletTypeFacts.AcceptsNullableSuffix(type.BaseName))
        {
            Report(
                "FLET1235",
                $"Type '{type.Name}' has an invalid or redundant optional form.",
                type.Span);
        }

        int expectedTypeArguments = FletTypeFacts.GetTypeArgumentCount(type.BaseName);
        bool hasValidGenericArity = expectedTypeArguments > 0 && type.TypeArguments.Count == expectedTypeArguments;
        if (type.LessToken is null && type.BaseName is FletTypeFacts.ReadList or FletTypeFacts.ReadMap)
        {
            Report("FLET1225",
                $"The read-only view '{type.BaseName}' needs its type arguments: " +
                (type.BaseName == FletTypeFacts.ReadList ? "ReadList<T>." : "ReadMap<K, V>."),
                type.Span);
        }
        if (type.BaseName == FletTypeFacts.Result &&
            (type.LessToken is null || !hasValidGenericArity))
        {
            Report("FLET1258", "Result requires exactly two type arguments: Result<T, E>.", type.Span);
        }
        else if (type.LessToken is not null && !hasValidGenericArity)
        {
            Report(
                "FLET1225",
                $"Type '{type.BaseName}' does not accept {type.TypeArguments.Count} type argument(s).",
                type.Span);
        }

        if (type.BaseName == FletTypeFacts.Optional && type.TypeArguments.Count == 1)
        {
            TypeReferenceSyntax valueType = type.TypeArguments[0];
            if (FletTypeFacts.IsNullableType(valueType.Name) ||
                valueType.BaseName is FletTypeFacts.Null or FletTypeFacts.Void or FletTypeFacts.Never)
            {
                Report(
                    "FLET1235",
                    $"Optional value type '{valueType.Name}' is already optional or cannot contain a value.",
                    valueType.Span);
            }
        }
    }

    private bool IsTypeAssignableTo(string sourceTypeName, string targetTypeName)
    {
        if (TryGetReadAssignability(ref sourceTypeName, ref targetTypeName, out bool readAssignable))
            return readAssignable;
        if (ActiveValidationPolicy.Has("no-implicit-numeric-conversions") &&
            FletTypeFacts.GetNonNullableTypeName(targetTypeName) != FletTypeFacts.Number &&
            FletTypeFacts.IsNumericType(FletTypeFacts.GetNonNullableTypeName(sourceTypeName)) &&
            FletTypeFacts.IsNumericType(FletTypeFacts.GetNonNullableTypeName(targetTypeName)) &&
            FletTypeFacts.GetNonNullableTypeName(sourceTypeName) != FletTypeFacts.GetNonNullableTypeName(targetTypeName))
            return false;
        if (FletTypeFacts.IsTypeAssignableTo(sourceTypeName, targetTypeName))
            return true;
        // A native type declared a subtype of another (std.dom: an Element, a Text or a DocumentFragment is a Node).
        if (_host.IsNativeSubtype(FletTypeFacts.GetNonNullableTypeName(sourceTypeName),
                FletTypeFacts.GetNonNullableTypeName(targetTypeName)) &&
            (!FletTypeFacts.IsNullableType(sourceTypeName) || FletTypeFacts.IsNullableType(targetTypeName)))
        {
            return true;
        }
        if (TryGetGenericAssignability(sourceTypeName, targetTypeName, out bool genericAssignable))
            return genericAssignable;
        if (TryGetNewtypeAssignability(sourceTypeName, targetTypeName, out bool newtypeAssignable))
            return newtypeAssignable;
        if (TryGetReadOnlyViewAssignability(sourceTypeName, targetTypeName, out bool viewAssignable))
            return viewAssignable;
        if (TryGetEnumAssignability(sourceTypeName, targetTypeName, out bool enumAssignable))
            return enumAssignable;
        bool isSourceRecord = _currentModule.Records.TryGetValue(
            FletTypeFacts.GetNonNullableTypeName(sourceTypeName), out RecordBuilder? sourceRecord);
        bool isTargetRecord = _currentModule.Records.TryGetValue(
            FletTypeFacts.GetNonNullableTypeName(targetTypeName), out RecordBuilder? targetRecord);
        if (isSourceRecord || isTargetRecord)
        {
            if (!isSourceRecord || !isTargetRecord || !ReferenceEquals(sourceRecord, targetRecord))
                return false;
            return sourceTypeName == targetTypeName ||
                !FletTypeFacts.IsNullableType(sourceTypeName) && FletTypeFacts.IsNullableType(targetTypeName);
        }
        if (!FletTypeFacts.IsNullableType(sourceTypeName) &&
            !FletTypeFacts.IsNullableType(targetTypeName) &&
            FletTypeFacts.TryGetResultTypes(sourceTypeName, out string sourceSuccessType,
                out string sourceErrorType) &&
            FletTypeFacts.TryGetResultTypes(targetTypeName, out string targetSuccessType,
                out string targetErrorType))
        {
            return IsTypeAssignableTo(sourceSuccessType, targetSuccessType) &&
                IsTypeAssignableTo(sourceErrorType, targetErrorType);
        }
        if (FletTypeFacts.IsNullableType(targetTypeName))
        {
            if (sourceTypeName == FletTypeFacts.Null)
                return true;
            string sourceValueType = FletTypeFacts.IsNullableType(sourceTypeName)
                ? FletTypeFacts.GetNonNullableTypeName(sourceTypeName)
                : sourceTypeName;
            return IsTypeAssignableTo(sourceValueType, FletTypeFacts.GetNonNullableTypeName(targetTypeName));
        }
        if (FletTypeFacts.IsNullableType(sourceTypeName))
            return false;
        if (!_currentModule.Classes.TryGetValue(sourceTypeName, out ClassBuilder? sourceType) &&
            !_currentModule.Classes.TryGetValue(targetTypeName, out _))
        {
            return false;
        }
        if (!_currentModule.Classes.TryGetValue(sourceTypeName, out sourceType))
            return false;
        if (_currentModule.Classes.TryGetValue(targetTypeName, out ClassBuilder? targetType))
            return IsClassAssignableTo(sourceType, targetType);
        return sourceType.ToClass(EncodeRuntimeTypeName).IsAssignableTo(targetTypeName);
    }

    private static bool IsClassAssignableTo(ClassBuilder sourceType, ClassBuilder targetType)
    {
        if (sourceType.Id == targetType.Id)
            return true;
        if (sourceType.BaseClass is not null && IsClassAssignableTo(sourceType.BaseClass, targetType))
            return true;
        return sourceType.Interfaces.Any(interfaceType => IsClassAssignableTo(interfaceType, targetType));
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

        if (expression is MapExpressionSyntax map &&
            FletTypeFacts.TryGetMapTypes(targetType.Name, out string targetKeyType, out string targetValueType))
        {
            foreach (MapEntrySyntax entry in map.Entries)
            {
                ValidateTypeCompatibility(
                    InferExpressionType(entry.Key),
                    targetKeyType,
                    "Map key",
                    targetName,
                    entry.Key.Span);
                if (!ValidateNumericLiteralRange(
                        entry.Value,
                        targetValueType,
                        "Map value",
                        targetName))
                {
                    continue;
                }
                ValidateTypeCompatibility(
                    InferExpressionType(entry.Value),
                    targetValueType,
                    "Map value",
                    targetName,
                    entry.Value.Span);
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

    private void ValidateFunctionArguments(CallExpressionSyntax call, FunctionBuilder function) =>
        ValidateFunctionArguments(call, function.Parameters, function.Module);

    private void ValidateFunctionArguments(
        CallExpressionSyntax call,
        IReadOnlyList<ParameterSyntax> parameters,
        ModuleState? declaringModule = null,
        IReadOnlyDictionary<string, string>? typeArguments = null)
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
            string parameterType = SubstituteParameterType(ResolveVisibleTypeName(
                declaringModule ?? _currentModule,
                parameter.Type.Name), typeArguments);
            // The parameter as written, unless another module wrote it: its spelling may mean nothing here.
            bool writtenInThisModule = declaringModule is null || ReferenceEquals(declaringModule, _currentModule);
            string declaredParameterType = writtenInThisModule && (typeArguments is null || typeArguments.Count == 0)
                ? parameter.Type.Name
                : parameterType;
            bool isCompatible = parameter.IsReference
                ? argumentType == FletTypeFacts.Any ||
                  parameterType == FletTypeFacts.Any ||
                  argumentType == parameterType
                : IsTypeAssignableTo(argumentType, parameterType) ||
                  IsCollectionLiteralAssignableTo(valueExpression, parameterType);
            if (isCompatible)
                continue;

            Report(
                parameter.IsReference ? "FLET1230" : "FLET1216",
                parameter.IsReference
                    ? $"Ref parameter '{parameter.Identifier.Text}' expects exactly '{declaredParameterType}', " +
                      $"but received '{argumentType}'."
                    : $"Argument for parameter '{parameter.Identifier.Text}' expects '{declaredParameterType}', " +
                      $"but received '{argumentType}'.",
                argument.Span);
        }
    }

    private void CompileFunctionArguments(CallExpressionSyntax call, FunctionBuilder function) =>
        CompileFunctionArguments(call, function.Parameters, function.Module);

    private void CompileFunctionArguments(
        CallExpressionSyntax call,
        IReadOnlyList<ParameterSyntax> parameters,
        ModuleState? declaringModule = null,
        IReadOnlyDictionary<string, string>? typeArguments = null)
    {
        ValidateReferenceArgumentAliasing(call);
        if (_argumentEvaluationOrders.Remove(call, out int[]? order) &&
            !order.SequenceEqual(Enumerable.Range(0, call.Arguments.Count)))
        {
            VariableSymbol[] temporaries = new VariableSymbol[call.Arguments.Count];
            foreach (int index in order)
            {
                ExpressionSyntax argument = call.Arguments[index];
                int start = _instructions.Count;
                CompileFunctionArgument(argument, index, parameters, declaringModule, typeArguments);
                temporaries[index] = AllocateTemporary("call-argument", InferExpressionType(argument));
                EmitStore(temporaries[index], argument.Span);
                RespanDefaultArgument(call, index, parameters, start);
            }
            for (int index = 0; index < temporaries.Length; index++)
            {
                int start = _instructions.Count;
                EmitLoad(temporaries[index], call.Arguments[index].Span);
                RespanDefaultArgument(call, index, parameters, start);
            }
            return;
        }
        for (int index = 0; index < call.Arguments.Count; index++)
        {
            int start = _instructions.Count;
            CompileFunctionArgument(call.Arguments[index], index, parameters, declaringModule, typeArguments);
            RespanDefaultArgument(call, index, parameters, start);
        }
    }

    /// <summary>
    /// A default argument is the parameter's own constant, written where the function is declared, which may be
    /// another module's source (`capacity: Int = 16` in std.streams): what it compiles to is placed at the call,
    /// whose source the instructions name, so it carries the call's closing parenthesis as its span.
    /// </summary>
    private void RespanDefaultArgument(CallExpressionSyntax call, int index, IReadOnlyList<ParameterSyntax> parameters,
        int start)
    {
        if (index >= parameters.Count || !ReferenceEquals(call.Arguments[index], parameters[index].DefaultValue))
            return;
        TextSpan span = call.CloseParenthesisToken.Span;
        for (int at = start; at < _instructions.Count; at++)
            _instructions[at] = _instructions[at] with { Span = span };
    }

    private void CompileFunctionArgument(
        ExpressionSyntax argument, int index, IReadOnlyList<ParameterSyntax> parameters, ModuleState? declaringModule,
        IReadOnlyDictionary<string, string>? typeArguments = null)
    {
        bool expectsReference = index < parameters.Count && parameters[index].IsReference;
        if (expectsReference)
        {
            if (argument is ReferenceExpressionSyntax reference)
                CompileReferenceTarget(reference.Target);
            else
            {
                Report("FLET1233", $"Parameter '{parameters[index].Identifier.Text}' requires a ref argument.",
                    argument.Span);
                CompileExpression(argument);
            }
            return;
        }

        string? targetType = index < parameters.Count ? parameters[index].Type?.Name : null;
        if (targetType is not null)
        {
            targetType = SubstituteParameterType(
                ResolveVisibleTypeName(declaringModule ?? _currentModule, targetType), typeArguments);
        }
        if (index < parameters.Count && GetWorkerShape(parameters[index]) is var worker &&
            worker != WorkerFunctionShape.None)
        {
            CompileWorkerFunctionArgument(argument, parameters[index], worker, targetType);
            return;
        }
        CompileValueArgument(argument, targetType);
    }

    private void CompileValueArgument(ExpressionSyntax argument, string? targetType = null)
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

        CompileExpression(argument, targetType);
        EmitCopyIfStruct(SelectCopyType(targetType, InferExpressionType(argument)), argument.Span);
        // A literal that fits the parameter only element by element (`f([])` for a List<Int>) is checked against
        // the parameter's type, as a typed declaration's is: the native backends read the list's type there.
        if (targetType is not null &&
            argument is ListExpressionSyntax or MapExpressionSyntax &&
            InferExpressionType(argument) != targetType &&
            (FletTypeFacts.IsListType(FletTypeFacts.GetNonNullableTypeName(targetType)) ||
             FletTypeFacts.IsMapType(FletTypeFacts.GetNonNullableTypeName(targetType))) &&
            IsCollectionLiteralAssignableTo(argument, targetType))
        {
            EmitTypeCheck(FletTypeFacts.GetNonNullableTypeName(targetType), argument.Span);
        }
    }

    private void CompileNativeArguments(
        CallExpressionSyntax call,
        FletNativeFunctionInterface? functionInterface) =>
        CompileNativeArguments(
            call,
            functionInterface?.Parameters,
            functionInterface?.IsVariadic ?? false);

    private void CompileNativeArguments(
        CallExpressionSyntax call,
        FletNativeMemberInterface? memberInterface) =>
        CompileNativeArguments(
            call,
            memberInterface?.Parameters,
            memberInterface?.IsVariadic ?? false);

    private void CompileNativeArguments(
        CallExpressionSyntax call,
        IReadOnlyList<FletNativeParameterInfo>? parameters,
        bool isVariadic)
    {
        for (int index = 0; index < call.Arguments.Count; index++)
        {
            ExpressionSyntax argument = call.Arguments[index];
            int parameterIndex = isVariadic && parameters is not null
                ? Math.Min(index, parameters.Count - 1)
                : index;
            bool expectsReference = parameters is not null &&
                (uint)parameterIndex < (uint)parameters.Count &&
                parameters[parameterIndex].IsReference;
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
                        $"Native parameter '{parameters![parameterIndex].Name}' requires a ref argument.",
                        argument.Span);
                    CompileExpression(argument);
                }
                continue;
            }

            CompileValueArgument(argument);
        }
    }

    private void ValidateNativeFunctionArguments(
        CallExpressionSyntax call,
        NativeFunctionDescriptor function)
    {
        bool savedReadMayBecomeAny = _readMayBecomeAny;
        _readMayBecomeAny = DisplayFunctions.Contains(function.Name);
        try
        {
            ValidateNativeFunctionArgumentsCore(call, function);
        }
        finally
        {
            _readMayBecomeAny = savedReadMayBecomeAny;
        }
    }

    private void ValidateNativeFunctionArgumentsCore(
        CallExpressionSyntax call,
        NativeFunctionDescriptor function)
    {
        if (TryValidateStandardFunctionArguments(call, function))
            return;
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
            ExpressionSyntax argument = call.Arguments[index];
            ExpressionSyntax valueExpression = argument is ReferenceExpressionSyntax reference
                ? reference.Target
                : argument;
            string argumentType = InferExpressionType(valueExpression);
            bool isCompatible = parameter.IsReference
                ? argumentType == FletTypeFacts.Any ||
                  parameter.TypeName == FletTypeFacts.Any ||
                  argumentType == parameter.TypeName
                : IsTypeAssignableTo(argumentType, parameter.TypeName);
            if (isCompatible)
                continue;

            Report(
                parameter.IsReference ? "FLET1230" : "FLET1216",
                parameter.IsReference
                    ? $"Ref parameter '{parameter.Name}' expects exactly '{parameter.TypeName}', " +
                      $"but received '{argumentType}'."
                    : $"Argument for native parameter '{parameter.Name}' expects '{parameter.TypeName}', " +
                      $"but received '{argumentType}'.",
                argument.Span);
        }
    }

    private void ValidateNativeMemberArguments(
        CallExpressionSyntax call,
        IReadOnlyList<NativeMemberDescriptor> candidates,
        bool skipFirst = false)
    {
        NativeMemberDescriptor? member = candidates.FirstOrDefault(candidate =>
            call.Arguments.Count >= candidate.MinimumArguments &&
            call.Arguments.Count <= candidate.MaximumArguments &&
            candidate.Interface is not null);
        if (member?.Interface is not FletNativeMemberInterface memberInterface)
        {
            return;
        }

        for (int index = skipFirst ? 1 : 0; index < call.Arguments.Count; index++)
        {
            int parameterIndex = memberInterface.IsVariadic
                ? Math.Min(index, memberInterface.Parameters.Count - 1)
                : index;
            if ((uint)parameterIndex >= (uint)memberInterface.Parameters.Count)
            {
                break;
            }

            FletNativeParameterInfo parameter = memberInterface.Parameters[parameterIndex];
            ExpressionSyntax argument = call.Arguments[index];
            ExpressionSyntax valueExpression = argument is ReferenceExpressionSyntax reference
                ? reference.Target
                : argument;
            string argumentType = InferExpressionType(valueExpression);
            bool isCompatible = parameter.IsReference
                ? argumentType == FletTypeFacts.Any ||
                  parameter.TypeName == FletTypeFacts.Any ||
                  argumentType == parameter.TypeName
                : IsTypeAssignableTo(argumentType, parameter.TypeName);
            if (isCompatible)
            {
                continue;
            }

            Report(
                parameter.IsReference ? "FLET1230" : "FLET1216",
                parameter.IsReference
                    ? $"Ref member parameter '{parameter.Name}' expects exactly '{parameter.TypeName}', " +
                      $"but received '{argumentType}'."
                    : $"Argument for member parameter '{parameter.Name}' expects '{parameter.TypeName}', " +
                      $"but received '{argumentType}'.",
                argument.Span);
        }
    }

    private void ValidateTypedListMemberArguments(
        CallExpressionSyntax call,
        MemberAccessExpressionSyntax memberAccess)
    {
        if (memberAccess.NameToken.Text == "sort")
        {
            ValidateListSortArguments(call, memberAccess);
            return;
        }
        // add's value and resize's fill become elements: what the element type takes.
        int element = memberAccess.NameToken.Text switch { "add" => 0, "resize" => 1, _ => -1 };
        if (element < 0 || call.Arguments.Count <= element)
            return;

        ValidateListElementAssignment(memberAccess.Receiver, call.Arguments[element]);
    }

    /// <summary>
    /// <c>list.sort()</c> orders numbers or Strings, so on a List whose element type is known to be neither it is
    /// FLET1249, as a SortedSet of such keys is; a type parameter, a newtype or <c>Any</c> is left to the run-time check
    /// (FLET2508). <c>list.sort(compare)</c> takes a function of two parameters that each accept the element type and an
    /// Int result (or <c>Any</c>, checked when it returns, FLET3002), so an unannotated <c>fun(a, b) =&gt; a - b</c> is a
    /// comparator; a value statically known to be anything else is FLET1216, as any member argument of the wrong type.
    /// </summary>
    private void ValidateListSortArguments(CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess)
    {
        string receiverType = FletTypeFacts.GetNonNullableTypeName(InferExpressionType(memberAccess.Receiver));
        if (!FletTypeFacts.TryGetListElementType(receiverType, out string element))
        {
            if (receiverType is not (FletTypeFacts.Any or FletTypeFacts.List))
                return;
            element = FletTypeFacts.Any;
        }
        if (call.Arguments.Count == 0)
        {
            if (element == FletTypeFacts.Any || IsTypeParameterInScope(element) ||
                _currentModule.Newtypes.ContainsKey(element) ||
                FletTypeFacts.IsOrderableKeyType(element) || element is FletTypeFacts.Duration or FletTypeFacts.Angle)
            {
                return;
            }
            Report(
                "FLET1249",
                $"sort() orders numbers or Strings, so it cannot order the '{element}' values of this List; " +
                $"give it a comparator: sort(fun(a: {element}, b: {element}): Int {{ ... }}).",
                memberAccess.NameToken.Span);
            return;
        }

        ExpressionSyntax argument = call.Arguments[0] is ReferenceExpressionSyntax reference
            ? reference.Target
            : call.Arguments[0];
        string compareType = InferExpressionType(argument);
        if (compareType == FletTypeFacts.Any)
            return;
        if (FletTypeFacts.TryGetFunctionType(compareType, out string[] parameters, out string result) &&
            parameters.Length == 2 &&
            parameters.All(parameter => IsTypeAssignableTo(element, parameter)) &&
            (result == FletTypeFacts.Any || FletTypeFacts.IsIntegerType(result)))
        {
            return;
        }
        Report(
            "FLET1216",
            $"Argument for member parameter 'compare' expects 'fun({element}, {element}): Int', " +
            $"but received '{compareType}'.",
            call.Arguments[0].Span);
    }

    private void ValidateTypedMapMemberArguments(
        CallExpressionSyntax call,
        MemberAccessExpressionSyntax memberAccess)
    {
        string receiverType = InferExpressionType(memberAccess.Receiver);
        if (!FletTypeFacts.TryGetMapTypes(receiverType, out string keyType, out string valueType))
            return;

        string memberName = memberAccess.NameToken.Text;
        if (call.Arguments.Count > 0 && memberName is "containsKey" or "get" or "set" or "remove")
        {
            ValidateTypeCompatibility(
                InferExpressionType(call.Arguments[0]),
                keyType,
                "Map key",
                "key",
                call.Arguments[0].Span);
        }
        if (memberName == "set" && call.Arguments.Count > 1)
        {
            ValidateTypeCompatibility(
                InferExpressionType(call.Arguments[1]),
                valueType,
                "Map value",
                "value",
                call.Arguments[1].Span);
        }
        if (memberName == "get" && call.Arguments.Count > 1)
        {
            ValidateTypeCompatibility(
                InferExpressionType(call.Arguments[1]),
                valueType,
                "Map fallback",
                "fallback",
                call.Arguments[1].Span);
        }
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

    private string InferExpressionType(ExpressionSyntax expression)
    {
        // A call's callee is never read as a style's value (s.card is s.card(), but not the s.card of s.card()).
        if (expression is CallExpressionSyntax { Target: MemberAccessExpressionSyntax callee } && _calledMembers.Add(callee))
        {
            try
            {
                return ApplyReadView(expression, InferExpressionTypeCore(expression));
            }
            finally
            {
                _calledMembers.Remove(callee);
            }
        }
        return ApplyReadView(expression, InferExpressionTypeCore(expression));
    }

    private string InferExpressionTypeCore(ExpressionSyntax expression) => expression switch
    {
        NameExpressionSyntax name when TryInferExternConstantType(name, out string externConstantType) =>
            externConstantType,
        NameExpressionSyntax or MemberAccessExpressionSyntax
            when TryInferConstantType(expression, out string constantType) => constantType,
        LiteralExpressionSyntax literal => TypeAnalysisFacts.InferLiteralType(literal.Value),
        InterpolatedStringExpressionSyntax => FletTypeFacts.String,
        ReferenceExpressionSyntax reference => InferExpressionType(reference.Target),
        MoveExpressionSyntax move => InferExpressionType(move.Target),
        NamedArgumentSyntax named => InferExpressionType(named.Expression),
        ChildBlockSyntax => FletTypeFacts.List,
        NameExpressionSyntax name when TryLookupVariable(name.IdentifierToken.Text, out VariableSymbol? symbol) =>
            GetVariableReferenceType(name, symbol),
        NameExpressionSyntax name when TryResolveFunction(name.IdentifierToken.Text, out FunctionBuilder? function) &&
            function is not null => InferFunctionValueType(name, function),
        NameExpressionSyntax name when TryResolveNativeGlobal(name.IdentifierToken.Text, out NativeFunctionDescriptor? global) =>
            global!.ReturnTypeName ?? FletTypeFacts.Any,
        AnonymousFunctionExpressionSyntax anonymous => InferLambdaType(anonymous),
        AssignmentExpressionSyntax assignment
            when TryLookupVariable(assignment.IdentifierToken.Text, out VariableSymbol? symbol) =>
            symbol?.TypeName ?? symbol?.InferredTypeName ?? InferExpressionType(assignment.Expression),
        MemberAssignmentExpressionSyntax assignment => InferMemberAssignmentType(assignment),
        IndexAssignmentExpressionSyntax assignment => InferIndexAssignmentType(assignment),
        ParenthesizedExpressionSyntax parenthesized => InferExpressionType(parenthesized.Expression),
        IfExpressionSyntax conditional => InferIfExpressionType(conditional),
        MatchExpressionSyntax match => InferMatchExpressionType(match.Subject, match.Arms),
        RecordWithExpressionSyntax withExpression => InferExpressionType(withExpression.Receiver),
        ResultPropagationExpressionSyntax propagation => InferResultPropagationType(propagation.Expression),
        UnaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.BangToken } => FletTypeFacts.Bool,
        UnaryExpressionSyntax unary => InferExpressionType(unary.Operand),
        BinaryExpressionSyntax binary => InferBinaryType(binary),
        ThrowExpressionSyntax => FletTypeFacts.Never,
        IsExpressionSyntax => FletTypeFacts.Bool,
        CastExpressionSyntax cast => InferCastExpressionType(cast),
        GenericConstructionExpressionSyntax construction
            when TryInferExplicitGenericConstructionType(construction, out string explicitType) => explicitType,
        GenericConstructionExpressionSyntax construction => construction.Type.Name,
        CallExpressionSyntax chainCall when TryInferIteratorChainType(chainCall, out string chainType) => chainType,
        CallExpressionSyntax { Target: NameExpressionSyntax newtypeName }
            when TryResolveNewtype(newtypeName.IdentifierToken.Text, out NewtypeBuilder? newtype) &&
                 newtype is not null => GetVisibleNewtypeName(newtype),
        CallExpressionSyntax { Target: MemberAccessExpressionSyntax newtypeMember }
            when TryGetQualifiedModuleMemberName(newtypeMember, out string? qualifiedNewtypeName) &&
                 TryResolveNewtype(qualifiedNewtypeName, out NewtypeBuilder? qualifiedNewtype) &&
                 qualifiedNewtype is not null => GetVisibleNewtypeName(qualifiedNewtype),
        CallExpressionSyntax call when TryInferCopyCallType(call, out string copyType) => copyType,
        CallExpressionSyntax call when TryInferUiCallType(call, out string uiCallType) => uiCallType,
        CallExpressionSyntax call when TryGetInferredCollectionConstruction(call, out string inferredCollection) =>
            inferredCollection,
        CallExpressionSyntax call when TryGetResultConstructorVariant(call, out _) => InferResultConstructorType(call),
        CallExpressionSyntax call when TryInferFutureCallType(call, out string futureCallType) => futureCallType,
        CallExpressionSyntax call when TryInferWorkerCallType(call, out string workerCallType) => workerCallType,
        CallExpressionSyntax call when TryInferFunctionValueCall(call, out string valueResultType) => valueResultType,
        CallExpressionSyntax { Target: NameExpressionSyntax name } call
            when TryResolveRecord(name.IdentifierToken.Text, out RecordBuilder? recordBuilder) &&
                 recordBuilder is not null => InferRecordConstructionType(call, recordBuilder),
        CallExpressionSyntax { Target: MemberAccessExpressionSyntax recordMember } call
            when TryGetQualifiedModuleMemberName(recordMember, out string? recordName) &&
                 TryResolveRecord(recordName, out RecordBuilder? qualifiedRecord) && qualifiedRecord is not null =>
            InferRecordConstructionType(call, qualifiedRecord),
        CallExpressionSyntax { Target: MemberAccessExpressionSyntax enumMember } call
            when TryGetEnumVariant(enumMember, out EnumBuilder? enumBuilder, out int enumVariantIndex) &&
                 enumBuilder is not null =>
            InferEnumConstructionType(call, enumBuilder, enumVariantIndex),
        CallExpressionSyntax { Target: NameExpressionSyntax name }
            when name.IdentifierToken.Text == FletTypeFacts.Error => FletTypeFacts.Error,
        CallExpressionSyntax { Target: NameExpressionSyntax name } call
            when TryResolveFunction(name.IdentifierToken.Text, out FunctionBuilder? function) &&
                 function is not null =>
            InferFletCallReturnType(call, function),
        CallExpressionSyntax { Target: NameExpressionSyntax name }
            when TryResolveClass(name.IdentifierToken.Text, out ClassBuilder? classBuilder) &&
                 classBuilder is not null =>
            classBuilder.Name,
        CallExpressionSyntax { Target: NameExpressionSyntax name } nativeCall
            when TryResolveNativeFunction(name.IdentifierToken.Text, out NativeFunctionDescriptor? function) &&
                 function is not null =>
            InferNativeCallType(nativeCall, function),
        MemberAccessExpressionSyntax memberAccess => NarrowMemberAccessType(memberAccess, InferMemberAccessType(memberAccess)),
        IndexExpressionSyntax index => InferIndexExpressionType(index),
        SliceExpressionSyntax slice => InferSliceExpressionType(slice),
        ListExpressionSyntax list => InferListExpressionType(list),
        MapExpressionSyntax map => InferMapExpressionType(map),
        CallExpressionSyntax { Target: MemberAccessExpressionSyntax memberAccess } call =>
            InferMethodCallType(call, memberAccess),
        _ => InferLoweredAsyncExpressionType(expression)
    };

    private string InferMemberAccessType(MemberAccessExpressionSyntax memberAccess)
    {
        if (TryGetEnumVariant(memberAccess, out EnumBuilder? enumBuilder, out int enumVariantIndex) &&
            enumBuilder is not null)
            return InferEnumMemberType(memberAccess, enumBuilder, enumVariantIndex);
        if (TryInferNewtypeMemberType(memberAccess, out string newtypeMemberType))
            return newtypeMemberType;
        if (IsWorkerStepMember(memberAccess))
            return memberAccess.NameToken.Text == "done" ? FletTypeFacts.Bool : FletTypeFacts.Any;
        if (TryGetQualifiedModuleMemberName(memberAccess, out string? qualifiedName) &&
            TryResolveFunction(qualifiedName, out FunctionBuilder? function) && function is not null)
        {
            return IsStyleRead(memberAccess, function)
                ? InferExpressionType(StyleReadCall(memberAccess))
                : InferFunctionValueType(memberAccess, function);
        }
        string explicitOptionalType = InferExpressionType(memberAccess.Receiver);
        if (FletTypeFacts.TryGetOptionalValueType(explicitOptionalType, out string optionalValueType))
        {
            if (memberAccess.NameToken.Text == "hasValue")
                return FletTypeFacts.Bool;
            if (memberAccess.NameToken.Text == "value")
                return optionalValueType;
        }
        if (TryResolveTypeReceiver(memberAccess.Receiver, out ClassBuilder? staticType) &&
            staticType is not null &&
            staticType.NamedConstructors.TryGetValue(memberAccess.NameToken.Text,
                out List<FunctionBuilder>? namedConstructors))
        {
            FunctionBuilder? chosenConstructor = namedConstructors.Count == 1
                ? namedConstructors[0]
                : SelectOverloadForValue(namedConstructors, GetExpectedTypeHint(memberAccess),
                    constructor => (constructor.Parameters, constructor.Module));
            return chosenConstructor is null
                ? FletTypeFacts.Any
                : InferConstructorValueType(staticType, chosenConstructor);
        }
        if (TryResolveTypeReceiver(memberAccess.Receiver, out staticType) &&
            staticType is not null &&
            staticType.StaticFields.TryGetValue(memberAccess.NameToken.Text, out FieldBuilder? staticField))
        {
            return ResolveVisibleTypeName(staticField.DeclaringType.Module, staticField.StaticTypeName);
        }
        if (TryResolveReceiverRecord(memberAccess.Receiver, out RecordBuilder? recordBuilder) &&
            recordBuilder is not null && TryGetRecordField(recordBuilder, memberAccess.NameToken.Text,
                out int recordFieldIndex))
        {
            return TypeAnalysisFacts.MakeSafeResultType(
                GetRecordFieldType(recordBuilder, recordFieldIndex, InferExpressionType(memberAccess.Receiver)),
                memberAccess.IsSafe);
        }
        if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) &&
            classBuilder is not null &&
            classBuilder.Fields.TryGetValue(memberAccess.NameToken.Text, out FieldBuilder? field))
        {
            if (!CanAccessField(field, classBuilder))
                return FletTypeFacts.Any;
            string fieldType = ResolveVisibleTypeName(field.DeclaringType.Module, field.StaticTypeName);
            return TypeAnalysisFacts.MakeSafeResultType(fieldType, memberAccess.IsSafe);
        }

        string receiverType = InferExpressionType(memberAccess.Receiver);
        if (receiverType == FletTypeFacts.Length)
        {
            return memberAccess.NameToken.Text switch
            {
                "value" => TypeAnalysisFacts.MakeSafeResultType(FletTypeFacts.Float, memberAccess.IsSafe),
                "unit" => TypeAnalysisFacts.MakeSafeResultType(FletTypeFacts.LengthUnit, memberAccess.IsSafe),
                _ => FletTypeFacts.Any
            };
        }
        if (TryInferElementCollectionPropertyType(receiverType, memberAccess, out string collectionPropertyType))
            return collectionPropertyType;
        string runtimeReceiverType = FletTypeFacts.GetRuntimeTypeName(receiverType);
        if (_host.TryResolveMember(
                runtimeReceiverType,
                memberAccess.NameToken.Text,
                out NativeMemberDescriptor? member) &&
            member?.Kind == NativeMemberKind.Property)
        {
            return TypeAnalysisFacts.MakeSafeResultType(
                member.ReturnTypeName ?? FletTypeFacts.Any,
                memberAccess.IsSafe);
        }

        return FletTypeFacts.Any;
    }

    private string InferMethodCallType(MemberAccessExpressionSyntax memberAccess)
    {
        if (TryGetQualifiedModuleMemberName(memberAccess, out string? qualifiedName))
        {
            if (TryResolveFunction(qualifiedName, out FunctionBuilder? aliasedFunction) &&
                aliasedFunction is not null)
            {
                string returnType = aliasedFunction.ReturnType?.Name ?? aliasedFunction.InferredReturnTypeName;
                return ResolveVisibleTypeName(aliasedFunction.Module, returnType);
            }
            if (TryResolveClass(qualifiedName, out ClassBuilder? aliasedClass) && aliasedClass is not null)
                return qualifiedName;
            if (TryResolveNativeFunction(qualifiedName, out NativeFunctionDescriptor? aliasedNative) &&
                aliasedNative is not null)
            {
                return aliasedNative.ReturnTypeName ?? FletTypeFacts.Any;
            }
            return FletTypeFacts.Any;
        }

        string explicitOptionalType = InferExpressionType(memberAccess.Receiver);
        if (memberAccess.NameToken.Text == "orElse" &&
            FletTypeFacts.TryGetOptionalValueType(explicitOptionalType, out string optionalValueType))
        {
            return optionalValueType;
        }
        if (TryResolveTypeReceiver(memberAccess.Receiver, out ClassBuilder? constructedType) &&
            constructedType is not null &&
            constructedType.NamedConstructors.ContainsKey(memberAccess.NameToken.Text))
        {
            return constructedType.Name;
        }
        if (TryResolveTypeReceiver(memberAccess.Receiver, out ClassBuilder? staticType) &&
            staticType is not null &&
            staticType.StaticMethods.TryGetValue(memberAccess.NameToken.Text, out MethodBuilder? staticMethod))
        {
            return staticMethod.ReturnType is null
                ? FletTypeFacts.Any
                : ResolveVisibleTypeName(staticMethod.DeclaringType.Module, staticMethod.ReturnType.Name);
        }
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
            string returnType = method.ReturnType is null
                ? FletTypeFacts.Any
                : ResolveVisibleTypeName(method.DeclaringType.Module, method.ReturnType.Name);
            return TypeAnalysisFacts.MakeSafeResultType(returnType, memberAccess.IsSafe);
        }

        string receiverType = InferExpressionType(memberAccess.Receiver);
        if (TryInferElementCollectionMethodType(receiverType, memberAccess, out string collectionMemberType))
            return collectionMemberType;
        if (memberAccess.NameToken.Text == "removeAt" &&
            FletTypeFacts.TryGetListElementType(receiverType, out string listElementType))
        {
            return TypeAnalysisFacts.MakeSafeResultType(listElementType, memberAccess.IsSafe);
        }
        if (FletTypeFacts.TryGetMapTypes(receiverType, out _, out string mapValueType) &&
            memberAccess.NameToken.Text == "get")
        {
            return TypeAnalysisFacts.MakeSafeResultType(
                TypeAnalysisFacts.MakeSafeResultType(mapValueType, true),
                memberAccess.IsSafe);
        }
        if (FletTypeFacts.TryGetMapTypes(receiverType, out _, out mapValueType) &&
            memberAccess.NameToken.Text == "set")
        {
            return TypeAnalysisFacts.MakeSafeResultType(mapValueType, memberAccess.IsSafe);
        }

        string runtimeReceiverType = FletTypeFacts.GetRuntimeTypeName(receiverType);
        if (_host.TryResolveMember(
                runtimeReceiverType,
                memberAccess.NameToken.Text,
                out NativeMemberDescriptor? member) &&
            member?.Kind == NativeMemberKind.Method)
        {
            return TypeAnalysisFacts.MakeSafeResultType(
                member.ReturnTypeName ?? FletTypeFacts.Any,
                memberAccess.IsSafe);
        }

        return FletTypeFacts.Any;
    }

    private string InferMethodCallType(
        CallExpressionSyntax call,
        MemberAccessExpressionSyntax memberAccess)
    {
        if (TryInferOverloadedMemberCallType(call, memberAccess, out string overloadedType))
            return overloadedType;
        if (TryGetQualifiedModuleMemberName(memberAccess, out string? genericName) &&
            TryResolveFunction(genericName, out FunctionBuilder? genericFunction) && genericFunction is not null &&
            IsGenericFunction(genericFunction))
        {
            return InferFletCallReturnType(call, genericFunction);
        }
        if (TryGetQualifiedModuleMemberName(memberAccess, out string? nativeName) &&
            !TryResolveFunction(nativeName, out _) &&
            !TryResolveClass(nativeName, out _) &&
            TryResolveNativeFunction(nativeName, out NativeFunctionDescriptor? qualifiedNative) &&
            qualifiedNative is not null)
        {
            return InferNativeCallType(call, qualifiedNative);
        }
        string receiverType = InferExpressionType(memberAccess.Receiver);
        if (memberAccess.NameToken.Text == "get" && call.Arguments.Count > 1 &&
            FletTypeFacts.TryGetMapTypes(receiverType, out _, out string mapValueType))
        {
            return TypeAnalysisFacts.MakeSafeResultType(mapValueType, memberAccess.IsSafe);
        }
        if (TryInferCollectionLookupWithFallback(call, receiverType, memberAccess, out string lookupType))
            return lookupType;
        return InferMethodCallType(memberAccess);
    }

    private void ValidateNonNullableReceiver(MemberAccessExpressionSyntax memberAccess)
        => ValidateNonNullableReceiver(memberAccess.Receiver, memberAccess.DotToken.Span, allowSafeMemberAccess: true);

    private void ValidateNonNullableReceiver(ExpressionSyntax receiver, TextSpan span, bool allowSafeMemberAccess = false)
    {
        string receiverType = InferExpressionType(receiver);
        if (!FletTypeFacts.IsNullableType(receiverType))
            return;
        // std.dom reads as JavaScript does: document.getElementById("x").textContent, the call failing (FLET3304) where
        // there is no element, as JavaScript throws a TypeError there (Docs/froglet/dom.md).
        if (IsPageHandleType(FletTypeFacts.GetNonNullableTypeName(receiverType)))
            return;

        Report(
            "FLET1245",
            allowSafeMemberAccess
                ? $"Optional receiver '{receiverType}' requires '?.' or a non-null check."
                : $"Optional receiver '{receiverType}' requires '?[' or a non-null check.",
            span);
    }

    private string InferBinaryType(BinaryExpressionSyntax binary)
    {
        if (binary.OperatorToken.Kind == SyntaxKind.QuestionQuestionToken)
        {
            return InferCoalescingType(binary);
        }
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
        if (TryInferDimensionalBinaryType(binary, left, right, out string dimensionalType))
            return dimensionalType;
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

    private string InferMapExpressionType(MapExpressionSyntax map)
    {
        if (map.Entries.Count == 0)
            return FletTypeFacts.MakeMapType(FletTypeFacts.Any, FletTypeFacts.Any);

        string keyType = InferExpressionType(map.Entries[0].Key);
        string valueType = InferExpressionType(map.Entries[0].Value);
        for (int index = 1; index < map.Entries.Count; index++)
        {
            keyType = FindCommonListElementType(keyType, InferExpressionType(map.Entries[index].Key));
            valueType = FindCommonListElementType(valueType, InferExpressionType(map.Entries[index].Value));
        }
        return FletTypeFacts.MakeMapType(keyType, valueType);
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
        if (FletTypeFacts.TryGetListElementType(receiverType, out string elementType))
            return TypeAnalysisFacts.MakeSafeResultType(elementType, index.IsSafe);
        if (TryInferCollectionIndexType(receiverType, out string collectionElementType))
            return TypeAnalysisFacts.MakeSafeResultType(collectionElementType, index.IsSafe);
        return FletTypeFacts.TryGetMapTypes(receiverType, out _, out string valueType)
            ? TypeAnalysisFacts.MakeSafeResultType(valueType, index.IsSafe)
            : FletTypeFacts.Any;
    }

    private string InferSliceExpressionType(SliceExpressionSyntax slice)
    {
        string receiverType = InferExpressionType(slice.Receiver);
        return FletTypeFacts.IsListType(receiverType) ? GetSliceResultType(receiverType) : FletTypeFacts.Any;
    }

    private void ValidateIndexType(ExpressionSyntax receiver, ExpressionSyntax index, bool allowSafeReceiver = false)
    {
        if (!allowSafeReceiver)
            ValidateNonNullableReceiver(receiver, receiver.Span);
        if (TryValidateCollectionIndex(receiver, index))
            return;
        string receiverType = InferExpressionType(receiver);
        if (FletTypeFacts.TryGetMapTypes(receiverType, out string keyType, out _))
        {
            ValidateTypeCompatibility(InferExpressionType(index), keyType, "Map key", "index", index.Span);
            return;
        }
        if (!FletTypeFacts.IsListType(receiverType))
            return;

        string indexType = InferExpressionType(index);
        if (indexType == FletTypeFacts.Any || FletTypeFacts.IsIntegerType(indexType))
            return;

        Report("FLET1227", $"List index expects 'Int', but received '{indexType}'.", index.Span);
    }

    private void ValidateListElementAssignment(ExpressionSyntax receiver, ExpressionSyntax value)
    {
        if (TryValidateCollectionElementAssignment(receiver, value))
            return;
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

    private void EmitTypeCheck(TypeReferenceSyntax type, TextSpan span) =>
        EmitTypeCheck(type.Name, span);

    private void EmitTypeCheck(string typeName, TextSpan span)
    {
        string runtimeTypeName = EncodeRuntimeTypeName(_currentModule, typeName);
        TagCreatedListForm(runtimeTypeName);
        Emit(OpCode.CheckType, AddConstant(FletValue.FromString(runtimeTypeName)), span);
    }

    /// <summary>
    /// A list built by the instruction just emitted and checked against a list type at once — <c>List&lt;UInt8&gt; xs =
    /// [a, b]</c>, a field, a parameter default — is told the form its element type asks for, in the second operand
    /// of its <c>CreateList</c>. Only a representation: a list that receives a value its form cannot hold widens
    /// itself (FletList), so a hint never changes what a program computes.
    /// </summary>
    private void TagCreatedListForm(string listTypeName)
    {
        if (_instructions.Count == 0)
            return;
        Instruction last = _instructions[^1];
        if (last.OpCode != OpCode.CreateList || last.Operand2 != 0)
            return;
        FletListForm form = FletListForms.ForListType(listTypeName);
        if (form != FletListForm.General)
            _instructions[^1] = last with { Operand2 = (int)form };
    }

    private static string? NormalizeRuntimeTypeName(
        ModuleState module, string typeName, Func<ModuleState, string, string> normalizeTypeName)
    {
        string runtimeTypeName = normalizeTypeName(module, typeName);
        return runtimeTypeName == typeName ? null : runtimeTypeName;
    }

    private string EncodeRuntimeTypeName(ModuleState module, string typeName)
    {
        typeName = EraseGenericTypeName(module, EraseReadViews(typeName), _typeParameterScope);
        StringBuilder result = new(typeName.Length);
        int index = 0;
        while (index < typeName.Length)
        {
            if (!IsTypeNameStart(typeName[index]))
            {
                result.Append(typeName[index++]);
                continue;
            }

            int end = ConsumeTypeNameSegment(typeName, index);
            while (end + 1 < typeName.Length && typeName[end] == '.' && IsTypeNameStart(typeName[end + 1]))
                end = ConsumeTypeNameSegment(typeName, end + 1);

            string name = typeName[index..end];
            if (module.Records.TryGetValue(name, out RecordBuilder? record) && record is not null)
            {
                result.Append(record.RuntimeTypeKey);
                result.Append(FletRecordDefinition.RuntimeTypeDisplaySeparator);
            }
            result.Append(name);
            index = end;
        }
        return result.ToString();
    }

    private static bool IsTypeNameStart(char value) => char.IsLetter(value) || value == '_';

    private static int ConsumeTypeNameSegment(string typeName, int start)
    {
        int end = start + 1;
        while (end < typeName.Length && (char.IsLetterOrDigit(typeName[end]) || typeName[end] == '_'))
            end++;
        return end;
    }

    private int AddConstant(FletValue value)
    {
        int existing = _constants.FindIndex(candidate => candidate.Kind == value.Kind && candidate.Equals(value));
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
        UnitLiteralTokenValue unitLiteral => ToUnitLiteralValue(unitLiteral),
        bool boolValue => FletValue.FromBoolean(boolValue),
        string stringValue => FletValue.FromString(stringValue),
        _ => throw new InvalidOperationException($"Unsupported literal value type '{value.GetType().Name}'.")
    };

    private static bool TryGetFieldDefault(
        ExpressionSyntax? expression,
        TypeReferenceSyntax? type,
        out FletValue value,
        out FletFieldDefaultKind kind)
    {
        if (expression is LiteralExpressionSyntax literal)
        {
            value = ToFletValue(literal.Value);
            kind = FletFieldDefaultKind.Value;
            return true;
        }

        if (expression is ListExpressionSyntax { Elements.Count: 0 })
        {
            value = FletValue.Null;
            kind = FletFieldDefaultKind.EmptyList;
            return true;
        }

        if (expression is MapExpressionSyntax { Entries.Count: 0 })
        {
            value = FletValue.Null;
            kind = FletFieldDefaultKind.EmptyMap;
            return true;
        }

        if (expression is not null || type is null)
        {
            value = FletValue.Null;
            kind = FletFieldDefaultKind.Value;
            return false;
        }

        string typeName = type.Name;
        if (FletTypeFacts.IsNullableType(typeName))
        {
            value = FletValue.Null;
            kind = FletFieldDefaultKind.Value;
            return true;
        }
        if (FletTypeFacts.TryGetNumericType(typeName, out FletNumericType? numericType))
        {
            value = numericType!.IsFloatingPoint ? FletValue.FromFloat(0) : FletValue.FromInteger(0);
            kind = FletFieldDefaultKind.Value;
            return true;
        }
        if (typeName == FletTypeFacts.Bool)
        {
            value = FletValue.False;
            kind = FletFieldDefaultKind.Value;
            return true;
        }
        if (FletTypeFacts.IsListType(typeName))
        {
            value = FletValue.Null;
            kind = FletFieldDefaultKind.EmptyList;
            return true;
        }
        if (FletTypeFacts.IsMapType(typeName))
        {
            value = FletValue.Null;
            kind = FletFieldDefaultKind.EmptyMap;
            return true;
        }
        if (TryGetElementCollectionFieldDefault(typeName, out value, out kind))
            return true;

        value = FletValue.Null;
        kind = FletFieldDefaultKind.Value;
        return false;
    }

    // An instruction of the handle glue reports where the program declared what it was written for: an error
    // it raises (FLET3107, a contract error) would otherwise point past the end of the program's file.
    private void Emit(OpCode opCode, TextSpan span) =>
        _instructions.Add(new Instruction(opCode, InstructionSpan(span), _currentModule.Source.SourceIndex));

    private void Emit(OpCode opCode, int operand, TextSpan span) =>
        _instructions.Add(new Instruction(opCode, operand, InstructionSpan(span), _currentModule.Source.SourceIndex));

    private TextSpan InstructionSpan(TextSpan span) =>
        _syntheticSpan is { } synthetic ? synthetic :
        _currentGlueStart >= 0 && span.Start >= _currentGlueStart ? MapGlueSpan(span) : span;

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
        LoopContext loopContext = new(continueTarget, _deferredScopes.Count, _finallyScopes.Count);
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
            {
                if (_currentFunction is not null && symbol.Storage == VariableStorage.Global &&
                    _loopGlobalSlots.Contains(symbol.Slot))
                    symbol = CaptureGlobalVariable(_currentFunction, symbol, name);
                else if (symbol.Owner is not null && _currentFunction is not null &&
                    !ReferenceEquals(symbol.Owner, _currentFunction))
                    symbol = CaptureVariable(_currentFunction, symbol, name);
                return true;
            }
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
        OpCode opCode = symbol.Storage switch
        {
            VariableStorage.Local => OpCode.LoadLocal,
            VariableStorage.Upvalue => OpCode.LoadUpvalue,
            _ => OpCode.LoadGlobal
        };
        Emit(opCode, symbol.Slot, span);
    }

    private void EmitRawLoad(VariableSymbol symbol, TextSpan span) => EmitLoad(symbol, span);

    private void EmitStore(VariableSymbol symbol, TextSpan span)
    {
        OpCode opCode = symbol.Storage switch
        {
            VariableStorage.Local => OpCode.StoreLocal,
            VariableStorage.Upvalue => OpCode.StoreUpvalue,
            _ => OpCode.StoreGlobal
        };
        Emit(opCode, symbol.Slot, span);
    }

    private void EmitCopyIfStruct(string? typeName, TextSpan span)
    {
        if (typeName is null)
            return;
        string concreteType = FletTypeFacts.GetNonNullableTypeName(typeName);
        if (concreteType == FletTypeFacts.Any ||
            TryResolveClass(concreteType, out ClassBuilder? classBuilder) && classBuilder?.IsStruct == true)
        {
            Emit(OpCode.CopyValue, span);
        }
    }

    private static string? SelectCopyType(string? targetType, string? sourceType)
    {
        if (targetType is null || FletTypeFacts.GetNonNullableTypeName(targetType) == FletTypeFacts.Any)
            return sourceType;
        return targetType;
    }

    private bool TryResolveFunction(string name, out FunctionBuilder? function) =>
        _currentModule.Functions.TryGetValue(name, out function);

    private bool TryGetQualifiedModuleMemberName(
        MemberAccessExpressionSyntax memberAccess,
        out string qualifiedName)
    {
        if (!memberAccess.IsSafe &&
            memberAccess.Receiver is NameExpressionSyntax receiver &&
            _currentModule.Source.ModuleAliases.Contains(receiver.IdentifierToken.Text))
        {
            qualifiedName = $"{receiver.IdentifierToken.Text}.{memberAccess.NameToken.Text}";
            return true;
        }

        // A registered native module qualifies its own functions (`fory.encode(value)`) unless a variable or a
        // type of the same name shadows it, so two modules can both have an `encode`.
        if (!memberAccess.IsSafe &&
            memberAccess.Receiver is NameExpressionSyntax nativeReceiver &&
            IsNativeModuleName(nativeReceiver.IdentifierToken.Text) &&
            _host.TryResolveFunction($"{nativeReceiver.IdentifierToken.Text}.{memberAccess.NameToken.Text}", out _))
        {
            qualifiedName = $"{nativeReceiver.IdentifierToken.Text}.{memberAccess.NameToken.Text}";
            return true;
        }

        qualifiedName = string.Empty;
        return false;
    }

    private bool IsNativeModuleName(string name) =>
        _host.TryGetModuleInfo(name, out _) &&
        !TryLookupVariable(name, out _) &&
        !TryResolveClass(name, out _) &&
        !TryResolveRecord(name, out _);

    private bool TryResolveClass(string name, out ClassBuilder? classBuilder) =>
        _currentModule.Classes.TryGetValue(name, out classBuilder);

    private string ResolveVisibleTypeName(ModuleState declaringModule, string typeName)
    {
        // A callback's signature names types too, and a value reaching this module through it must keep them.
        if (FletTypeFacts.TryGetFunctionType(typeName, out string[] parameterTypes, out string returnType))
        {
            return FletTypeFacts.MakeFunctionType(
                parameterTypes.Select(parameterType => ResolveVisibleTypeName(declaringModule, parameterType)),
                ResolveVisibleTypeName(declaringModule, returnType));
        }

        bool isNullable = FletTypeFacts.IsNullableType(typeName);
        string concreteType = isNullable ? FletTypeFacts.GetNonNullableTypeName(typeName) : typeName;
        int genericStart = concreteType.IndexOf('<');
        if (genericStart > 0 && concreteType.EndsWith('>'))
        {
            string genericName = concreteType[..genericStart];
            string contents = concreteType[(genericStart + 1)..^1];
            string[] arguments = TypeAnalysisFacts.SplitTypeArguments(contents);
            string resolved = $"{ResolveVisibleTypeName(declaringModule, genericName)}<" +
                string.Join(", ", arguments.Select(argument =>
                ResolveVisibleTypeName(declaringModule, argument))) + ">";
            return isNullable ? resolved + "?" : resolved;
        }

        if (TryResolveVisibleNewtypeName(declaringModule, concreteType, out string visibleNewtype))
            return isNullable ? visibleNewtype + "?" : visibleNewtype;
        if (TryResolveVisibleEnumName(declaringModule, concreteType, out string visibleEnum))
            return isNullable ? visibleEnum + "?" : visibleEnum;
        if (!declaringModule.Classes.TryGetValue(concreteType, out ClassBuilder? declaredClass))
        {
            if (!declaringModule.Records.TryGetValue(concreteType, out RecordBuilder? declaredRecord))
                return typeName;
            // A record the current module never imported still has one identity here: its signature name, which
            // this module resolves to the same declaration and which no name of this module can shadow.
            string visibleRecordName = GetVisibleRecordTypeName(declaredRecord);
            return isNullable ? visibleRecordName + "?" : visibleRecordName;
        }

        string? visibleName = _currentModule.Classes
            .Where(pair => ReferenceEquals(pair.Value, declaredClass))
            .Select(pair => pair.Key)
            .OrderBy(name => name.Contains('.') ? 1 : 0)
            .ThenBy(name => name, StringComparer.Ordinal)
            .FirstOrDefault();
        if (visibleName is null)
            return typeName;
        return isNullable ? visibleName + "?" : visibleName;
    }

    private bool TryResolveReceiverClass(ExpressionSyntax receiver, out ClassBuilder? classBuilder)
    {
        if (receiver is NameExpressionSyntax { IdentifierToken.Text: "this" })
        {
            classBuilder = GetLexicalDeclaringClass();
            if (classBuilder is not null)
                return true;
        }

        string receiverType = FletTypeFacts.GetNonNullableTypeName(StripRead(InferExpressionType(receiver)));
        return TryResolveClass(receiverType, out classBuilder);
    }

    private bool TryResolveTypeReceiver(ExpressionSyntax receiver, out ClassBuilder? classBuilder)
    {
        if (receiver is MemberAccessExpressionSyntax qualifiedReceiver &&
            TryGetQualifiedModuleMemberName(qualifiedReceiver, out string qualifiedName) &&
            TryResolveClass(qualifiedName, out classBuilder))
        {
            return true;
        }
        if (receiver is not NameExpressionSyntax name ||
            TryLookupVariable(name.IdentifierToken.Text, out _))
        {
            classBuilder = null;
            return false;
        }
        return TryResolveClass(name.IdentifierToken.Text, out classBuilder);
    }

    private bool TryResolveSuperMethod(
        string methodName,
        out ClassBuilder? baseClass,
        out MethodBuilder? method)
    {
        ClassBuilder? declaringClass = GetLexicalDeclaringClass();
        baseClass = declaringClass?.BaseClass;
        method = null;
        if (baseClass is null)
            return false;

        List<MethodBuilder> found = FindMethods(baseClass.Methods, methodName);
        method = found.FirstOrDefault();
        return method is not null;
    }

    private bool TryResolveSuperMethods(string methodName, out List<MethodBuilder> methods)
    {
        ClassBuilder? baseClass = GetLexicalDeclaringClass()?.BaseClass;
        methods = baseClass is null ? [] : FindMethods(baseClass.Methods, methodName);
        return methods.Count > 0;
    }

    /// <summary>Whether a type is one of std.dom's handles, whose members may be reached through a nullable value.</summary>
    private bool IsPageHandleType(string typeName) =>
        (StandardLibrary.Dom.DomApi.IsHandleType(typeName) || typeName == "Json") && _host.IsKnownType(typeName) &&
        _host.TryResolveFunction(StandardLibrary.Dom.DomApi.ModuleName + ".document", out _);

    /// <summary>A native global the name reads (<see cref="NativeFunctionDescriptor.IsGlobalValue"/>).</summary>
    private bool TryResolveNativeGlobal(string name, out NativeFunctionDescriptor? global)
    {
        if (TryResolveNativeFunction(name, out global) && global is { IsGlobalValue: true })
            return true;
        global = null;
        return false;
    }

    /// <summary>
    /// The flat native a member of a native type compiles to, when its module gives one: <c>$Type.member</c> for a
    /// property read or a method, <c>$Type.member=</c> for a property write (<paramref name="suffix"/>). A backend then
    /// sees a call to a native with the receiver first, which it can emit as a direct call (std.dom: a host call
    /// natively, a DOM call on the web), instead of a dynamic member access on an object it cannot represent.
    /// </summary>
    private bool TryGetFlatNative(ExpressionSyntax receiver, string member, string suffix, int arguments,
        out NativeFunctionDescriptor? flat)
    {
        flat = null;
        string receiverType = FletTypeFacts.GetRuntimeTypeName(InferExpressionType(receiver));
        if (!_host.TryResolveMember(receiverType, member, out NativeMemberDescriptor? descriptor) || descriptor is null)
            return false;
        if (!_host.TryResolveFunction($"{descriptor.ModuleName}.${receiverType}.{member}{suffix}", out flat) ||
            flat is null || arguments < flat.MinimumArguments || arguments > flat.MaximumArguments)
        {
            flat = null;
            return false;
        }
        return true;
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

        // Under a governing manifest a module is reached only once this source brought it in (an include, an
        // import, a manifest auto-include); its functions are then reachable qualified too, as `fory.encode`.
        if (_sourceGraph.EnforceAutoIncludes && !IncludesNativeModule(function.ModuleName))
        {
            function = null;
            return false;
        }

        return true;
    }

    private bool IncludesNativeModule(string moduleName)
    {
        foreach (NativeFunctionDescriptor included in _currentModule.NativeFunctions.Values)
        {
            if (string.Equals(included.ModuleName, moduleName, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private void SetCurrentModule(ModuleState module)
    {
        _currentModule = module;
        _currentGlueStart = GlueStartOf(module);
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
        _diagnostics.Report(code, message, _currentModule.Source.SyntaxTree.Text, MapGlueSpan(span));

    private enum VariableStorage : byte
    {
        Global,
        Local,
        Upvalue
    }

    private sealed record VariableSymbol(
        int Slot,
        bool IsReadOnly,
        VariableStorage Storage,
        string? TypeName,
        string? InferredTypeName,
        bool IsReference = false,
        LengthUnit? KnownLengthUnit = null,
        FunctionBuilder? Owner = null,
        string? MarkupType = null,
        WorkerFunctionShape Worker = WorkerFunctionShape.None);

    private sealed record ConditionBinding(string Name, VariableSymbol Symbol);

    private sealed class ModuleState(
        SourceModule source, IReadOnlyDictionary<string, RecordBuilder> recordsBySignatureName)
    {
        public SourceModule Source { get; } = source;

        public Dictionary<string, FunctionBuilder> LocalFunctions { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, FunctionBuilder> Functions { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, NativeFunctionDescriptor> NativeFunctions { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, EventContractBuilder> LocalEventContracts { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, EventContractBuilder> EventContracts { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, ClassBuilder> Classes { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, ClassBuilder> LocalClasses { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, EnumBuilder> Enums { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, EnumBuilder> LocalEnums { get; } = new(StringComparer.Ordinal);

        public RecordScope Records { get; } = new(recordsBySignatureName);

        public Dictionary<string, RecordBuilder> LocalRecords { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, NewtypeBuilder> Newtypes { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, NewtypeBuilder> LocalNewtypes { get; } = new(StringComparer.Ordinal);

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
        bool isConstructor = false,
        bool isStatic = false,
        IReadOnlyList<string?>? parameterTypeNames = null)
    {
        public int Id { get; } = id;

        /// <summary>The bytecode name: the source name, or the overload name once the name is overloaded.</summary>
        public string Name { get; set; } = name;

        public IReadOnlyList<ParameterSyntax> Parameters { get; } = parameters;

        /// <summary>
        /// The overload set this function belongs to, shared by its members in declaration order (module
        /// functions only; methods and constructors keep their groups on the class).
        /// </summary>
        public List<FunctionBuilder>? Overloads { get; set; }

        /// <summary>Whether the declaration is exported, which decides which overloads another module sees.</summary>
        public bool IsExported { get; init; }

        /// <summary>Where the declaration's name is, for messages that point at it.</summary>
        public TextSpan DeclarationSpan { get; init; }

        public IReadOnlyList<string?> ParameterTypeNames { get; } =
            parameterTypeNames ?? parameters.Select(parameter => parameter.Type?.Name).ToArray();

        public BlockStatementSyntax Body { get; } = body;

        public bool MayCreateClosures { get; } = body.DescendantsAndSelf().Any(node =>
            node is AnonymousFunctionExpressionSyntax or FunctionDeclarationSyntax or IFletClosureCreatingSyntax ||
            IsFutureFromCall(node));

        public ModuleState Module { get; } = module;

        public TypeReferenceSyntax? ReturnType { get; } = returnType;

        public string? EventName { get; } = eventName;

        public TextSpan EventSpan { get; } = eventSpan;

        public bool IsRealTime { get; } = isRealTime;

        public ClassBuilder? DeclaringClass { get; } = declaringClass;

        public bool IsConstructor { get; } = isConstructor;

        public bool IsStatic { get; } = isStatic;

        public int EntryPoint { get; set; }

        /// <summary>Whether this function is an <c>extern</c> declaration rather than a Froglet body.</summary>
        public bool IsExtern { get; init; }

        /// <summary>The name of a named constructor (<c>init polar</c>), or null.</summary>
        public string? ConstructorName { get; init; }

        /// <summary>
        /// For the function a named constructor becomes when used as a value: the constructor it allocates and
        /// runs. Its body is generated, not compiled from syntax.
        /// </summary>
        public FunctionBuilder? ThunkConstructor { get; init; }

        /// <summary>
        /// For a copy helper (BytecodeCompiler.Copies.cs): what emits its body, in place of compiling
        /// <see cref="Body"/>, and returns.
        /// </summary>
        public Action? CopyBody { get; set; }

        /// <summary>
        /// For a function the compiler wrote, with no source of its own: the span its instructions and diagnostics
        /// take, that of the code that asked for it.
        /// </summary>
        public TextSpan? SyntheticSpan { get; init; }

        /// <summary>The extern this function's body calls, or -1 when the declaration was refused.</summary>
        public int ExternId { get; init; } = -1;

        public int LocalCount { get; set; }

        public int NextLocalSlot { get; set; }

        public FunctionBuilder? Parent { get; set; }

        public List<Dictionary<string, VariableSymbol>>? EnclosingScopes { get; set; }

        public HashSet<int> CapturedLocals { get; } = [];

        public List<FletCapture> Captures { get; } = [];

        public Dictionary<(int FunctionId, int Slot), int> CaptureSlots { get; } = [];

        /// <summary>Source names of the captures, by capture index, for debuggers.</summary>
        public Dictionary<int, string> CaptureNames { get; } = [];

        /// <summary>
        /// The variable each capture reads, as declared where it lives: what the checks of a spawned worker's
        /// captures read (constness and type), by capture index.
        /// </summary>
        public Dictionary<int, VariableSymbol> CapturedSymbols { get; } = [];

        /// <summary>
        /// The type each local slot was declared with, where every store into it is checked against it: a
        /// parameter's, a typed variable's, a const's inferred type (FletFunction.CellTypeNames).
        /// </summary>
        public Dictionary<int, string> DeclaredLocalTypes { get; } = [];

        /// <summary>Of the captured local slots, their declared types (FletFunction.CellTypeNames).</summary>
        public Dictionary<int, string> CellTypeNames { get; } = [];

        /// <summary>Of the captures, by index, the declared type of the variable each reads.</summary>
        public Dictionary<int, string> CaptureTypeNames { get; } = [];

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

        public FletFunction ToFunction(Func<ModuleState, string, string> normalizeTypeName)
        {
            IEnumerable<FletParameterInfo> parameters = Parameters.Select((parameter, index) =>
            {
                string? parameterType = ParameterTypeNames[index] is { } declared ? EraseReadViews(declared) : null;
                string? runtimeParameterType = parameterType is null
                    ? null
                    : normalizeTypeName(Module, parameterType);
                return new FletParameterInfo(parameter.Identifier.Text, parameterType, parameter.IsReference)
                {
                    RuntimeTypeName = runtimeParameterType == parameterType ? null : runtimeParameterType
                };
            });
            if (DeclaringClass is not null && !IsStatic)
                parameters = [new FletParameterInfo("this", DeclaringClass.Name), .. parameters];

            string? returnType = EraseReadViews(
                IsConstructor ? DeclaringClass!.Name : ReturnType?.Name ?? InferredReturnTypeName);
            string? runtimeReturnType = returnType is null ? null : normalizeTypeName(Module, returnType);
            return new FletFunction(Name, EntryPoint, parameters.ToArray(), LocalCount, returnType)
            {
                RuntimeReturnTypeName = runtimeReturnType == returnType ? null : runtimeReturnType,
                GeneratedModuleName = Module.Source.GeneratedName,
                CapturedLocals = CapturedLocals.Order().ToArray(),
                Captures = Captures.ToArray(),
                // Runtime names, as a parameter's: an alias-qualified `m.R` names nothing once the module is linked,
                // so a typed reader of the cell (the C and web builds) could not resolve it. For example, with
                // `include a as m;` and `fun len(r: m.R): Int { return run(fun(): Int => r.name.length); }`,
                // CellTypeNames[0] of len and CaptureTypeNames[0] of its closure were "m.R"; they are now the string
                // r's RuntimeTypeName holds (the record's runtime key, U+001E, "R").
                CellTypeNames = CellTypeNames.Count == 0
                    ? null
                    : CellTypeNames.ToDictionary(cell => cell.Key, cell => normalizeTypeName(Module, cell.Value)),
                CaptureTypeNames = CaptureTypeNames.Count == 0
                    ? null
                    : Enumerable.Range(0, Captures.Count)
                        .Select(index => CaptureTypeNames.TryGetValue(index, out string? captureType)
                            ? normalizeTypeName(Module, captureType)
                            : null)
                        .ToArray(),
                LocalTypeNames = DeclaredLocalTypes.Count == 0
                    ? null
                    : DeclaredLocalTypes.ToDictionary(
                        local => local.Key,
                        local => normalizeTypeName(Module, EraseReadViews(local.Value)))
            };
        }

        public FletEventHandler ToEventHandler() => new(
            EventName ?? throw new InvalidOperationException("The function is not an event handler."),
            Id,
            Parameters.Count,
            EventSpan,
            Module.Source.SourceIndex);
    }

    private sealed record EventContractBuilder(
        string Name,
        IReadOnlyList<string> ParameterTypes,
        bool IsRealTime,
        bool IsNative,
        bool IsExported,
        ModuleState? DeclaringModule,
        TextSpan Span,
        EventContractIdentity Identity);

    private sealed class EventContractIdentity;

    private sealed class ClassBuilder
    {
        public ClassBuilder(
            int id,
            string name,
            TextSpan nameSpan,
            ModuleState module,
            bool isExported,
            bool isInterface,
            bool isStruct,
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
            IsStruct = isStruct;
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

        public bool IsStruct { get; }

        public bool IsAbstract { get; set; }

        public TypeReferenceSyntax? BaseType { get; }

        public IReadOnlyList<TypeReferenceSyntax> InterfaceTypes { get; }

        public ClassBuilder? BaseClass { get; set; }

        public bool ExtendsBuiltInError { get; set; }

        public bool ImplementsBuiltInDisposable { get; set; }

        public List<ClassBuilder> Interfaces { get; } = [];

        public Dictionary<string, FieldBuilder> DeclaredFields { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, FieldBuilder> DeclaredStaticFields { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, FieldBuilder> Fields { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, FieldBuilder> StaticFields { get; } = new(StringComparer.Ordinal);

        /// <summary>The first declaration of each method name; <see cref="DeclaredMethodGroups"/> holds them all.</summary>
        public Dictionary<string, MethodBuilder> DeclaredMethods { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, MethodBuilder> DeclaredStaticMethods { get; } = new(StringComparer.Ordinal);

        /// <summary>Every declared instance method, by source name, in declaration order.</summary>
        public Dictionary<string, List<MethodBuilder>> DeclaredMethodGroups { get; } = new(StringComparer.Ordinal);

        /// <summary>Every declared static method, by source name, in declaration order.</summary>
        public Dictionary<string, List<MethodBuilder>> DeclaredStaticMethodGroups { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, MethodBuilder> Methods { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, MethodBuilder> StaticMethods { get; } = new(StringComparer.Ordinal);

        public HashSet<string> ImportedTypeNames { get; } = new(StringComparer.Ordinal);

        /// <summary>The unnamed <c>init</c> constructors, in declaration order.</summary>
        public List<FunctionBuilder> UnnamedConstructors { get; } = [];

        /// <summary>The named constructors (<c>init polar(...)</c>), by name.</summary>
        public Dictionary<string, List<FunctionBuilder>> NamedConstructors { get; } = new(StringComparer.Ordinal);

        public IEnumerable<FunctionBuilder> AllConstructors =>
            UnnamedConstructors.Concat(NamedConstructors.Values.SelectMany(constructors => constructors));

        /// <summary>The unnamed constructor that takes no arguments, which default construction runs.</summary>
        public FunctionBuilder? DefaultConstructor =>
            UnnamedConstructors.FirstOrDefault(constructor => constructor.Parameters.Count == 0);

        public bool CanDefaultConstruct =>
            !IsInterface && !IsAbstract &&
            (UnnamedConstructors.Count > 0
                ? DefaultConstructor is not null
                : Fields.Values.All(candidate => !candidate.RequiresConstructorInitialization));

        public bool HierarchyResolved { get; set; }

        public bool MembersDeclared { get; set; }

        public FletClass ToClass(Func<ModuleState, string, string> normalizeTypeName) => new(
            Id,
            Name,
            IsAbstract,
            IsInterface,
            IsStruct,
            BaseClass?.Id,
            Interfaces.Select(type => type.Name)
                .Concat(ImplementsBuiltInDisposable ? [FletTypeFacts.Disposable] : [])
                .ToArray(),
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
                    field.DefaultValue,
                    field.DefaultKind)
                {
                    RuntimeTypeName = field.TypeName is { } fieldType
                        ? BytecodeCompiler.NormalizeRuntimeTypeName(
                            field.DeclaringType.Module, fieldType, normalizeTypeName)
                        : null
                })
                .ToArray(),
            StaticFields.Values.Select(field => new FletStaticField(
                    field.Name,
                    field.TypeName,
                    field.IsConst,
                    field.IsReadOnly,
                    field.IsPrivate,
                    field.GlobalSlot)
                {
                    RuntimeTypeName = field.TypeName is { } staticFieldType
                        ? BytecodeCompiler.NormalizeRuntimeTypeName(Module, staticFieldType, normalizeTypeName)
                        : null
                })
                .ToArray(),
            UnnamedConstructors.Count == 1 ? ToConstructor(UnnamedConstructors[0], normalizeTypeName) : null,
            Methods.Values
                .Select(method => new FletMethod(
                    method.RuntimeName,
                    method.Implementation?.Id ?? -1,
                    method.Parameters.Count,
                    method.ReturnType?.Name,
                    method.IsAbstract)
                {
                    SourceName = method.Name,
                    RuntimeReturnTypeName = method.ReturnType is { } returnType
                        ? BytecodeCompiler.NormalizeRuntimeTypeName(
                            method.DeclaringType.Module, returnType.Name, normalizeTypeName)
                        : null
                })
                .ToArray(),
            StaticMethods.Values
                .Select(method => new FletMethod(
                    method.RuntimeName,
                    method.Implementation?.Id ?? -1,
                    method.Parameters.Count,
                    method.ReturnType?.Name,
                    method.IsAbstract)
                {
                    SourceName = method.Name,
                    RuntimeReturnTypeName = method.ReturnType is { } returnType
                        ? BytecodeCompiler.NormalizeRuntimeTypeName(
                            method.DeclaringType.Module, returnType.Name, normalizeTypeName)
                        : null
                })
                .ToArray(),
            IsExported)
        {
            Constructors = AllConstructors.Select(constructor => ToConstructor(constructor, normalizeTypeName))
                .ToArray()
        };

        private FletConstructor ToConstructor(
            FunctionBuilder constructor, Func<ModuleState, string, string> normalizeTypeName) => new(
            constructor.Id,
            constructor.Parameters.Select(parameter => new FletParameterInfo(
                parameter.Identifier.Text,
                parameter.Type?.Name,
                parameter.IsReference)
            {
                RuntimeTypeName = parameter.Type is { } parameterType
                    ? BytecodeCompiler.NormalizeRuntimeTypeName(Module, parameterType.Name, normalizeTypeName)
                    : null
            }).ToArray())
        {
            Name = constructor.ConstructorName
        };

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
            if (ExtendsBuiltInError)
                names.Add(FletTypeFacts.Error);
            if (ImplementsBuiltInDisposable)
                names.Add(FletTypeFacts.Disposable);
            ClassBuilder? current = this;
            while (current is not null)
            {
                names.Add(current.Name);
                names.UnionWith(current.ImportedTypeNames);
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
        bool IsStatic,
        TextSpan DeclarationSpan,
        ClassBuilder DeclaringType)
    {
        public bool HasImplementation => Implementation is not null;

        /// <summary>
        /// The name dispatch uses: the source name, or the overload name (<c>describe(Int)</c>) when the class
        /// sees several methods of that name. An override takes the name of the method it overrides.
        /// </summary>
        public string RuntimeName { get; set; } = Name;

        /// <summary>The inherited method this one overrides, if any.</summary>
        public MethodBuilder? Overridden { get; set; }
    }

    private sealed record FieldBuilder(
        int Slot,
        string Name,
        string? TypeName,
        bool IsConst,
        bool IsReadOnly,
        bool IsPrivate,
        FletValue DefaultValue,
        FletFieldDefaultKind DefaultKind,
        bool RequiresConstructorInitialization,
        ClassBuilder DeclaringType,
        bool IsStatic,
        int GlobalSlot)
    {
        public string StaticTypeName => TypeName ?? InferLiteralType(DefaultValue);

        private static string InferLiteralType(FletValue value) => FletTypeFacts.GetTypeName(value);
    }

    private bool CanAccessField(FieldBuilder field, ClassBuilder classBuilder) =>
        !field.IsPrivate || ReferenceEquals(GetLexicalDeclaringClass(), field.DeclaringType) || IsGlueAccess(field);

    private bool CanWriteField(FieldBuilder field, ClassBuilder classBuilder) =>
        !field.IsReadOnly || ReferenceEquals(GetLexicalDeclaringClass(), field.DeclaringType);

    private ClassBuilder? GetLexicalDeclaringClass()
    {
        for (FunctionBuilder? function = _currentFunction ?? _currentValidationFunction;
             function is not null;
             function = function.Parent)
        {
            if (function.DeclaringClass is not null)
                return function.DeclaringClass;
        }
        return null;
    }

    private sealed class LoopContext(int? continueTarget, int deferredScopeCount, int finallyScopeCount)
    {
        public int? ContinueTarget { get; set; } = continueTarget;

        public int DeferredScopeCount { get; } = deferredScopeCount;

        public int FinallyScopeCount { get; } = finallyScopeCount;

        public List<int> BreakPatches { get; } = [];

        public List<int> ContinuePatches { get; } = [];
    }
}
