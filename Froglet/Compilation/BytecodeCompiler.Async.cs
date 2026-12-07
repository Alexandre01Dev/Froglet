using Froglet.Bytecode;
using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

// Async functions (A8): which functions are async, the Future<T> they return instead of T, the AsyncLowerer that
// rewrites their bodies, the nodes it produces, and the ignored-Future diagnostic.
internal sealed partial class BytecodeCompiler
{
    private readonly List<Diagnostic> _warnings = [];
    private readonly Dictionary<string, string> _awaitedValueTypes = new(StringComparer.Ordinal);
    private int _asyncNameCounter;

    private string FreshAsyncName(string purpose) => $"${purpose}{_asyncNameCounter++}";

    /// <summary>
    /// The signature and body a function is compiled with. A function is async when it is declared
    /// <c>async</c> or awaits (an event handler only when declared so: a handler that awaits without it is an
    /// error); an async function returns <c>Future&lt;T&gt;</c> for its declared <c>T</c>, and its body is lowered.
    /// </summary>
    private (TypeReferenceSyntax? ReturnType, BlockStatementSyntax? Body) PrepareFunctionSignature(
        bool declaredAsync,
        TypeReferenceSyntax? returnType,
        BlockStatementSyntax? body,
        string functionName,
        TextSpan span,
        bool isEventHandler = false)
    {
        bool isAsync = isEventHandler ? declaredAsync : AsyncLowerer.IsAsyncBody(declaredAsync, body);
        if (!isAsync)
            return (returnType, body);

        TypeReferenceSyntax future = AsyncLowerer.MakeFutureType(returnType, span.Start);
        if (body is null)
            return (future, null);
        BlockStatementSyntax lowered = AsyncLowerer.Lower(body, returnType, functionName, isEventHandler,
            FreshAsyncName, Report);
        return (future, lowered);
    }

    /// <summary>The static type of a lambda: an async one returns a Future of what it declares.</summary>
    private string InferLambdaType(AnonymousFunctionExpressionSyntax anonymous)
    {
        BlockStatementSyntax? body = anonymous.Body ??
            (anonymous.ExpressionBody is null ? null : MakeExpressionBody(anonymous.ExpressionBody));
        TypeReferenceSyntax? returnType = AsyncLowerer.IsAsyncBody(anonymous.IsAsync, body) && anonymous.ReturnType
            is not null
                ? AsyncLowerer.MakeFutureType(anonymous.ReturnType, anonymous.Span.Start)
                : anonymous.ReturnType;
        return InferFunctionType(anonymous.Parameters, returnType);
    }

    /// <summary>What <c>await</c> yields for an operand of <paramref name="futureType"/>.</summary>
    private string GetAwaitedType(string futureType, TextSpan span, bool report)
    {
        if (futureType is FletTypeFacts.Any or FletTypeFacts.Never)
            return FletTypeFacts.Any;
        if (!FletTypeFacts.IsNullableType(futureType) && FletTypeFacts.IsFutureTypeName(futureType))
        {
            FletTypeFacts.TryGetFutureType(futureType, out string awaited);
            return awaited;
        }

        if (report)
        {
            Report("FLET1960", FletTypeFacts.IsNullableType(futureType)
                ? $"await needs a Future, but this value is '{futureType}', which may be null."
                : $"await needs a Future<T>, but found '{futureType}'.", span);
        }
        return FletTypeFacts.Any;
    }

    // ------------------------------------------------------------------------------------------------------------
    // Ignored Futures
    // ------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A Future computed and dropped is work nobody waits for and an error nobody sees: a warning in the gradual
    /// edition, an error in <c>edition strict</c>. Awaiting it, calling <c>then</c> or <c>detach</c>, or keeping it in
    /// a variable all consume it.
    /// </summary>
    private void ReportIgnoredFuture(ExpressionSyntax expression)
    {
        if (expression is AssignmentExpressionSyntax or MemberAssignmentExpressionSyntax or
            IndexAssignmentExpressionSyntax or AwaitExpressionSyntax)
        {
            return;
        }

        string type = InferExpressionType(expression);
        if (!FletTypeFacts.IsFutureTypeName(FletTypeFacts.GetNonNullableTypeName(type)))
            return;

        const string message = "This Future is ignored: nothing awaits it, so its result and any error are lost. " +
            "Await it, call then or detach on it, or keep it in a variable.";
        if (_edition == FletEdition.Strict || _currentModule.Source.SyntaxTree.IsStrict)
            Report("FLET1961", message, expression.Span);
        else
            ReportWarning("FLET1961", message, expression.Span);
    }

    private void ReportWarning(string code, string message, TextSpan span)
    {
        SourceText source = _currentModule.Source.SyntaxTree.Text;
        TextPosition position = source.GetPosition(Math.Clamp(span.Start, 0, source.Length));
        _warnings.Add(new Diagnostic(code, message, source.FilePath, span, position)
        {
            Severity = FletDiagnosticSeverity.Warning
        });
    }

    // ------------------------------------------------------------------------------------------------------------
    // Lowered nodes
    // ------------------------------------------------------------------------------------------------------------

    private bool TryCompileLoweredAsyncStatement(StatementSyntax statement)
    {
        switch (statement)
        {
            case FutureCompletionStatementSyntax completion:
                EmitLoad(LookupLoweredName(completion.Future.Text), completion.Span);
                CompileExpression(completion.Result);
                Emit(OpCode.CompleteFuture, completion.Span);
                return true;
            case LoweredAwaitStatementSyntax awaitStatement:
                CompileLoweredAwait(awaitStatement);
                return true;
            case LoweredTypedDeclarationSyntax declaration:
                CompileLoweredTypedDeclaration(declaration);
                return true;
            case LoweredCompletionStatementSyntax completion:
                CompileLoweredCompletion(completion);
                return true;
            case LoweredRootReturnStatementSyntax rootReturn:
                EmitLoad(LookupLoweredName(rootReturn.FutureName), rootReturn.Span);
                Emit(OpCode.Return, rootReturn.Span);
                return true;
            case LoweredCheckStatementSyntax check:
                CompileLoweredCheck(check);
                return true;
            case LoweredAwaitedValueStatementSyntax value:
                CompileLoweredAwaitedValue(value);
                return true;
            default:
                return false;
        }
    }

    private bool TryCompileLoweredAsyncExpression(ExpressionSyntax expression)
    {
        switch (expression)
        {
            case AwaitExpressionSyntax awaitExpression:
                ReportMisplacedAwait(awaitExpression);
                CompileExpression(awaitExpression.Operand);
                Emit(OpCode.Pop, awaitExpression.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), awaitExpression.Span);
                return true;
            case LoweredFutureCreationExpressionSyntax creation:
                Emit(OpCode.CreateFuture, creation.Span);
                return true;
            case LoweredPropagationExpressionSyntax propagation:
                CompileLoweredPropagation(propagation);
                return true;
            case LoweredOptionalSourceExpressionSyntax optionalSource:
                CompileLoweredOptionalSource(optionalSource);
                return true;
            case LoweredIterationExpressionSyntax iteration:
                CompileLoweredIteration(iteration);
                return true;
            case LoweredRangeValueExpressionSyntax rangeValue:
                CompileLoweredRangeValue(rangeValue);
                return true;
            default:
                return false;
        }
    }

    private string InferLoweredAsyncExpressionType(ExpressionSyntax expression) => expression switch
    {
        AwaitExpressionSyntax awaitExpression =>
            GetAwaitedType(InferExpressionType(awaitExpression.Operand), awaitExpression.Span, report: false),
        LoweredFutureCreationExpressionSyntax => FletTypeFacts.Future,
        LoweredPropagationExpressionSyntax propagation => InferResultPropagationType(propagation.Operand),
        LoweredOptionalSourceExpressionSyntax optionalSource => InferLoweredOptionalSourceType(optionalSource),
        LoweredIterationExpressionSyntax { Part: LoweredIterationPart.Item } item =>
            GetIterationItemType(GetLoweredCollectionType(item.CollectionName)),
        LoweredIterationExpressionSyntax { Part: LoweredIterationPart.Value } value =>
            GetLoweredIterationValueType(GetLoweredCollectionType(value.CollectionName)),
        LoweredIterationExpressionSyntax or LoweredRangeValueExpressionSyntax => FletTypeFacts.Int,
        _ => FletTypeFacts.Any
    };

    // An await that reaches the compiler was not in an async function's body: the lowering removes every one there.
    private void ReportMisplacedAwait(AwaitExpressionSyntax awaitExpression) =>
        ReportMisplacedAwait(awaitExpression.AwaitKeyword);

    private void ReportMisplacedAwait(SyntaxToken awaitKeyword)
    {
        TextSpan span = awaitKeyword.Span;
        if (_childAccumulator is not null)
        {
            Report("FLET1963", "await cannot be used inside a trailing child block; await the value before the call.",
                span);
        }
        else if (_currentFunction?.EventName is not null)
        {
            Report("FLET1965",
                $"Event handler '{_currentFunction.EventName}' awaits, so it must be declared async: " +
                $"on {_currentFunction.EventName}(...) async {{ ... }}.", span);
        }
        else if (_currentFunction?.IsConstructor == true)
        {
            Report("FLET1966",
                "A constructor cannot await: it must return the new object, not a Future of it. Move the " +
                "asynchronous work into an async method.", span);
        }
        else if (_childAccumulator is null && _currentFunction is not null)
        {
            Report("FLET1963", "This await is inside an expression the async lowering cannot split, such as a " +
                "trailing child block; await the value first and use the result.", span);
        }
        else
        {
            Report("FLET1962",
                "await is only valid inside a function, which then becomes async; top-level code and field " +
                "initializers cannot await. Wrap the code in a function and call it.", span);
        }
    }

    private VariableSymbol LookupLoweredName(string name) =>
        TryLookupVariable(name, out VariableSymbol? symbol) && symbol is not null
            ? symbol
            : throw new InvalidOperationException($"The async lowering refers to '{name}', which is not in scope.");

    private string GetLoweredSymbolType(string name) =>
        TryLookupVariable(name, out VariableSymbol? symbol) && symbol is not null
            ? symbol.TypeName ?? symbol.InferredTypeName ?? FletTypeFacts.Any
            : FletTypeFacts.Any;

    private void CompileLoweredAwait(LoweredAwaitStatementSyntax node)
    {
        string awaited = GetAwaitedType(InferExpressionType(node.Future), node.Future.Span, report: true);
        _awaitedValueTypes[node.RawValueName] = awaited;
        CompileExpression(node.Future);
        CompileAnonymousFunction(node.Continuation, [MakeFutureResultType(awaited)]);
        Emit(OpCode.FutureThen, node.AwaitSpan);
    }

    private void CompileLoweredTypedDeclaration(LoweredTypedDeclarationSyntax node)
    {
        string type = InferExpressionType(node.TypeSource);
        if (node.Initializer is null)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), node.Span);
        }
        else
        {
            CompileExpression(node.Initializer);
            EmitCopyIfStruct(SelectCopyType(type, InferExpressionType(node.Initializer)), node.Span);
        }

        DeclareLoweredLocal(node.Identifier.Text, type, node.Span);
    }

    private void CompileLoweredAwaitedValue(LoweredAwaitedValueStatementSyntax node)
    {
        string type = _awaitedValueTypes.TryGetValue(node.RawName, out string? awaited) ? awaited : FletTypeFacts.Any;
        EmitLoad(LookupLoweredName(node.RawName), node.Span);
        DeclareLoweredLocal(node.Name, type, node.Span);
    }

    private void DeclareLoweredLocal(string name, string type, TextSpan span)
    {
        string? kept = type is FletTypeFacts.Any or FletTypeFacts.Null or FletTypeFacts.Void or FletTypeFacts.Never
            ? null
            : type;
        FunctionBuilder function = _currentFunction ??
            throw new InvalidOperationException("Lowered async code runs only inside a function.");
        VariableSymbol symbol = new(function.NextLocalSlot++, false, VariableStorage.Local, null, kept);
        _scopes[^1][name] = symbol;
        ReserveFreshLoopCell(symbol, span);
        EmitStore(symbol, span);
    }

    private void CompileLoweredCompletion(LoweredCompletionStatementSyntax node)
    {
        EmitLoad(LookupLoweredName(node.FutureName), node.Span);
        EnumBuilder resultEnum = _currentModule.Enums[FletTypeFacts.Result];
        if (node.IsError)
        {
            CompileExpression(node.Value!);
            EmitEnumInstruction(OpCode.MakeEnum, resultEnum.Id, 1, node.Span);
            Emit(OpCode.CompleteFuture, node.Span);
            return;
        }

        string? declared = node.DeclaredReturnType is null
            ? null
            : ResolveVisibleTypeName(_currentModule, node.DeclaredReturnType.Name);
        if (node.Value is null)
        {
            if (node.IsReturn)
                ValidateAsyncReturnType(FletTypeFacts.Null, declared, node.FunctionName, node.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), node.Span);
        }
        else
        {
            NoteExpectedType(node.Value, declared);
            string actual = InferExpressionType(node.Value);
            if (node.IsReturn)
                ValidateAsyncReturnType(actual, declared, node.FunctionName, node.Value.Span);
            CompileExpression(node.Value, declared);
            EmitCopyIfStruct(SelectCopyType(declared, actual), node.Value.Span);
            if (declared is not null && declared != FletTypeFacts.Void)
            {
                EmitIfNumericWidening(actual, declared, node.Value.Span);
                EmitTypeCheck(declared, node.Value.Span);
            }
        }

        EmitEnumInstruction(OpCode.MakeEnum, resultEnum.Id, 0, node.Span);
        Emit(OpCode.CompleteFuture, node.Span);
    }

    // The check a return makes in a synchronous function, against the T an async one was declared with.
    private void ValidateAsyncReturnType(string sourceType, string? declared, string functionName, TextSpan span)
    {
        if (declared is null || IsTypeAssignableTo(sourceType, declared))
            return;
        Report("FLET1217",
            $"Function '{functionName}' returns '{declared}', but this expression is '{sourceType}'.", span);
    }

    private void CompileLoweredPropagation(LoweredPropagationExpressionSyntax node)
    {
        string operandType = InferExpressionType(node.Operand);
        bool isDynamic = operandType == FletTypeFacts.Any;
        bool hasResultType = !FletTypeFacts.IsNullableType(operandType) &&
            FletTypeFacts.TryGetResultTypes(operandType, out _, out string errorType);
        errorType = hasResultType && FletTypeFacts.TryGetResultTypes(operandType, out _, out string found)
            ? found
            : FletTypeFacts.Any;
        string? declared = node.DeclaredReturnType is null
            ? null
            : ResolveVisibleTypeName(_currentModule, node.DeclaredReturnType.Name);
        string enclosingErrorType = FletTypeFacts.Any;
        bool enclosingIsResult = declared is not null && !FletTypeFacts.IsNullableType(declared) &&
            FletTypeFacts.TryGetResultTypes(declared, out _, out enclosingErrorType);
        if (!enclosingIsResult)
        {
            Report("FLET1268", "Postfix '?' requires an enclosing function with an explicit Result<T, E> return type.",
                node.QuestionToken.Span);
        }

        if (!hasResultType && !isDynamic)
        {
            Report("FLET1268", $"Postfix '?' requires a Result<T, E> operand, but found '{operandType}'.",
                node.Operand.Span);
        }
        else if (hasResultType && enclosingIsResult && !IsTypeAssignableTo(errorType, enclosingErrorType))
        {
            Report("FLET1269", $"Cannot propagate error type '{errorType}' into enclosing Result error type " +
                $"'{enclosingErrorType}'.", node.QuestionToken.Span);
        }

        CompileExpression(node.Operand);
        if (hasResultType)
            EmitTypeCheck(operandType, node.Operand.Span);
        else if (isDynamic)
            EmitTypeCheck(FletTypeFacts.MakeResultType("Any?", "Any?"), node.Operand.Span);

        EnumBuilder resultEnum = _currentModule.Enums[FletTypeFacts.Result];
        Emit(OpCode.Duplicate, node.Span);
        EmitEnumInstruction(OpCode.IsEnumVariant, resultEnum.Id, 1, node.Span);
        int continueWithSuccess = EmitJump(OpCode.JumpIfFalse, node.Span);

        Emit(OpCode.GetEnumPayload, 0, node.Span);
        if (enclosingIsResult)
            EmitTypeCheck(enclosingErrorType, node.Span);
        EmitEnumInstruction(OpCode.MakeEnum, resultEnum.Id, 1, node.Span);
        Dictionary<string, VariableSymbol> scope = new(StringComparer.Ordinal);
        _scopes.Add(scope);
        // Typed so that completing the function's Future with it is accepted; when the enclosing function does not
        // return a Result, FLET1268 above already says what is wrong.
        VariableSymbol propagated = AllocateTemporary("propagated", enclosingIsResult
            ? FletTypeFacts.MakeResultType(FletTypeFacts.Never, enclosingErrorType)
            : FletTypeFacts.Any);
        scope.Add(node.ErrorName, propagated);
        EmitStore(propagated, node.Span);
        CompileBlockStatement(node.ErrorBody);
        PopScope();

        PatchJump(continueWithSuccess, _instructions.Count);
        Emit(OpCode.GetEnumPayload, 0, node.Span);
    }

    private static string GetIterationItemType(string collectionType)
    {
        if (FletTypeFacts.TryGetListElementType(collectionType, out string listElementType))
            return listElementType;
        if (FletTypeFacts.TryGetMapTypes(collectionType, out string mapKeyType, out _))
            return mapKeyType;
        return IsIterableElementCollection(collectionType, out string itemType) ? itemType : FletTypeFacts.Any;
    }

    private static string GetLoweredIterationValueType(string collectionType)
    {
        TryGetIterationValueType(collectionType, out string valueType);
        return valueType;
    }

    private void CompileLoweredIteration(LoweredIterationExpressionSyntax node)
    {
        VariableSymbol collection = LookupLoweredName(node.CollectionName);
        string collectionType = GetLoweredCollectionType(node.CollectionName);
        bool optional = _optionalSourceNames.Contains(node.CollectionName);
        switch (node.Part)
        {
            case LoweredIterationPart.Version:
            {
                string runtimeCollectionType = FletTypeFacts.GetRuntimeTypeName(collectionType);
                if (runtimeCollectionType is not FletTypeFacts.Any and not FletTypeFacts.List and
                        not FletTypeFacts.Map && !IsIterableElementCollection(collectionType, out _))
                {
                    Report("FLET1219",
                        $"Cannot iterate over '{collectionType}'. A for-in collection must be a List, Map, Set or " +
                        "Deque.", node.CollectionSpan);
                }
                int versionToZero = optional ? EmitZeroWhenNullStart(collection, node.CollectionSpan) : -1;
                EmitLoad(collection, node.CollectionSpan);
                Emit(OpCode.GetIterationVersion, node.CollectionSpan);
                if (optional)
                    EmitZeroWhenNullEnd(versionToZero, node.CollectionSpan);
                break;
            }
            case LoweredIterationPart.Count:
            {
                int countToZero = optional ? EmitZeroWhenNullStart(collection, node.CollectionSpan) : -1;
                EmitLoad(collection, node.CollectionSpan);
                EmitLoad(LookupLoweredName(node.VersionName!), node.CollectionSpan);
                Emit(OpCode.GetIterationCount, node.CollectionSpan);
                if (optional)
                    EmitZeroWhenNullEnd(countToZero, node.CollectionSpan);
                break;
            }
            case LoweredIterationPart.Value:
            {
                // FLET1473 unless the collection is a map; one that is not iterable at all has its FLET1219.
                string runtimeCollectionType = FletTypeFacts.GetRuntimeTypeName(collectionType);
                bool iterable = runtimeCollectionType is FletTypeFacts.Any or FletTypeFacts.List or FletTypeFacts.Map ||
                    IsIterableElementCollection(collectionType, out _);
                if (iterable && !TryGetIterationValueType(collectionType, out _))
                    ReportTwoNamesOverItems(collectionType, node.CollectionSpan);
                EmitLoad(collection, node.CollectionSpan);
                EmitLoad(LookupLoweredName(node.IndexName!), node.IdentifierSpan);
                EmitLoad(LookupLoweredName(node.VersionName!), node.CollectionSpan);
                Emit(OpCode.GetIterationValue, node.IdentifierSpan);
                EmitCopyIfStruct(GetLoweredIterationValueType(collectionType), node.IdentifierSpan);
                break;
            }
            default:
                EmitLoad(collection, node.CollectionSpan);
                EmitLoad(LookupLoweredName(node.IndexName!), node.IdentifierSpan);
                EmitLoad(LookupLoweredName(node.VersionName!), node.CollectionSpan);
                Emit(OpCode.GetIterationItem, node.IdentifierSpan);
                EmitCopyIfStruct(GetIterationItemType(collectionType), node.IdentifierSpan);
                break;
        }
    }

    private void CompileLoweredRangeValue(LoweredRangeValueExpressionSyntax node)
    {
        if (node.Value is null)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(1)), node.Span);
        }
        else
        {
            ValidateRangeInteger(node.Value, node.Role);
            CompileExpression(node.Value);
            EmitTypeCheck(FletTypeFacts.Int, node.Value.Span);
        }

        if (node.IsStep)
            Emit(OpCode.CheckRangeStep, node.Span);
    }

    private void CompileLoweredCheck(LoweredCheckStatementSyntax node)
    {
        if (node.Resource is { } resource)
        {
            string resourceType = GetLoweredSymbolType(resource.Text);
            if (!IsDisposableType(resourceType))
            {
                Report("FLET1243", $"A using resource must implement Disposable; '{resourceType}' does not.",
                    node.Span);
            }
            return;
        }

        if (node.CatchParameter is not { } parameter)
            return;
        if (parameter.IsReference)
            Report("FLET1237", "A catch parameter cannot use ref.", parameter.Span);
        string catchType = parameter.Type?.Name ?? FletTypeFacts.Error;
        if (!IsErrorType(catchType))
        {
            Report("FLET1238", "A catch parameter must have type Error or an Error subclass.",
                parameter.Type?.Span ?? parameter.Span);
        }
    }
}
