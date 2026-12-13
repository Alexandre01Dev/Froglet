using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

// The standard Future<T> surface: Future.resolved, Future.failed, Future.from, and then on a receiver statically
// known to be a Future. The module builder offers neither statics on a type nor namespaces, so Future is a reserved
// receiver name the compiler recognizes, as it recognizes Ok, Err and Error; then and detach are also registered as
// native members of Future (StandardFletModule), so a dynamically typed receiver reaches them at runtime.
internal sealed partial class BytecodeCompiler
{
    private const string FutureResolved = "resolved";
    private const string FutureFailed = "failed";
    private const string FutureFrom = "from";
    private const string FutureThenMethod = "then";

    private int _futureCompleterCounter;

    private static bool IsFutureFromCall(SyntaxNode node) =>
        node is CallExpressionSyntax
        {
            Target: MemberAccessExpressionSyntax
            {
                Receiver: NameExpressionSyntax { IdentifierToken.Text: FletTypeFacts.Future },
                NameToken.Text: FutureFrom
            }
        };

    /// <summary>Whether <paramref name="call"/> is <c>Future.resolved</c>, <c>Future.failed</c> or <c>Future.from</c>.</summary>
    private bool TryGetFutureFactory(CallExpressionSyntax call, out string factory)
    {
        factory = string.Empty;
        if (call.Target is not MemberAccessExpressionSyntax
            {
                Receiver: NameExpressionSyntax { IdentifierToken.Text: FletTypeFacts.Future } receiver,
                NameToken.Text: FutureResolved or FutureFailed or FutureFrom
            } member)
        {
            return false;
        }

        string name = receiver.IdentifierToken.Text;
        if (TryLookupVariable(name, out _) || TryResolveFunction(name, out _) || TryResolveClass(name, out _) ||
            TryResolveRecord(name, out _) || TryResolveNativeFunction(name, out _) ||
            TryGetQualifiedModuleMemberName(member, out _))
        {
            return false;
        }

        factory = member.NameToken.Text;
        return true;
    }

    /// <summary>The awaited type of a receiver whose static type is a non-nullable Future.</summary>
    private bool TryGetStaticFutureReceiver(ExpressionSyntax receiver, out string awaitedType)
    {
        string receiverType = InferExpressionType(receiver);
        awaitedType = FletTypeFacts.Any;
        if (FletTypeFacts.IsNullableType(receiverType) || !FletTypeFacts.IsFutureTypeName(receiverType))
            return false;
        FletTypeFacts.TryGetFutureType(receiverType, out awaitedType);
        return true;
    }

    /// <summary>
    /// <c>Future.all(futures)</c> or <c>Future.any(futures)</c>, when the module has the function FletFutureSynthesis
    /// wrote for it: the awaited type of each Future in the list.
    /// </summary>
    private bool TryGetFutureCombinator(CallExpressionSyntax call, out FunctionBuilder combinator, out string name,
        out string awaited)
    {
        combinator = null!;
        awaited = FletTypeFacts.Any;
        if (!FletFutureSynthesis.IsCombinatorCall(call, out name) ||
            call.Target is not MemberAccessExpressionSyntax { Receiver: NameExpressionSyntax receiver } ||
            TryLookupVariable(receiver.IdentifierToken.Text, out _) ||
            !TryResolveFunction(name == "all" ? FletFutureSynthesis.AllName : FletFutureSynthesis.AnyName,
                out FunctionBuilder? function) || function is null)
        {
            return false;
        }
        combinator = function;
        if (call.Arguments.Count == 1 &&
            FletTypeFacts.TryGetListElementType(InferExpressionType(UnwrapNamedArgument(call.Arguments[0])),
                out string element) &&
            !FletTypeFacts.IsNullableType(element) && FletTypeFacts.TryGetFutureType(element, out string inner))
        {
            awaited = inner;
        }
        return true;
    }

    private bool TryInferFutureCallType(CallExpressionSyntax call, out string type)
    {
        type = FletTypeFacts.Any;
        if (TryGetFutureCombinator(call, out _, out string combinatorName, out string combinedAwaited))
        {
            type = FletTypeFacts.MakeFutureType(combinatorName == "all"
                ? FletTypeFacts.MakeListType(combinedAwaited)
                : combinedAwaited);
            return true;
        }

        if (TryGetFutureFactory(call, out string factory))
        {
            string? expectedAwaited = GetExpectedAwaitedType(GetExpectedTypeHint(call));
            string awaited = factory switch
            {
                FutureResolved => expectedAwaited ?? (call.Arguments.Count > 0
                    ? InferExpressionType(UnwrapNamedArgument(call.Arguments[0]))
                    : FletTypeFacts.Any),
                FutureFrom => InferCompleterAwaitedType(call) ?? expectedAwaited ?? FletTypeFacts.Any,
                _ => expectedAwaited ?? FletTypeFacts.Any
            };
            type = FletTypeFacts.MakeFutureType(awaited);
            return true;
        }

        if (call.Target is MemberAccessExpressionSyntax { NameToken.Text: FutureThenMethod } member &&
            TryGetStaticFutureReceiver(member.Receiver, out _))
        {
            type = FletTypeFacts.Void;
            return true;
        }

        return false;
    }

    private bool TryCompileFutureCall(CallExpressionSyntax call, string? expectedType)
    {
        if (TryGetFutureCombinator(call, out FunctionBuilder combinator, out string combinatorName, out _))
        {
            if (call.Arguments.Count != 1 || call.Arguments[0] is NamedArgumentSyntax)
            {
                Report("FLET1205", $"Future.{combinatorName} takes one argument, a List of Futures.", call.Span);
            }
            CompileRedirectedCall(call, combinator, combinatorName == "all"
                ? FletFutureSynthesis.AllName
                : FletFutureSynthesis.AnyName, expectedType);
            return true;
        }

        if (TryGetFutureFactory(call, out string factory))
        {
            CompileFutureFactory(call, factory, expectedType);
            return true;
        }

        if (call.Target is MemberAccessExpressionSyntax { NameToken.Text: FutureThenMethod, IsSafe: false } member &&
            TryGetStaticFutureReceiver(member.Receiver, out string awaitedType))
        {
            CompileFutureThen(call, member, awaitedType);
            return true;
        }

        return false;
    }

    // What a Future's continuation receives. An awaited Any may carry null (a function that falls off its end
    // completes with Ok(null)), so the parameter contract is Any? rather than Any.
    private static string MakeFutureResultType(string awaitedType) =>
        FletTypeFacts.MakeResultType(awaitedType == FletTypeFacts.Any ? "Any?" : awaitedType, FletTypeFacts.Error);

    private static string? GetExpectedAwaitedType(string? expectedType) =>
        expectedType is not null && !FletTypeFacts.IsNullableType(expectedType) &&
        FletTypeFacts.TryGetFutureType(expectedType, out string awaited)
            ? awaited
            : null;

    // Future.from(fun(complete: fun(Result<T, Error>): Void) { ... }) names T through its completer's type.
    private string? InferCompleterAwaitedType(CallExpressionSyntax call)
    {
        if (call.Arguments.Count != 1 ||
            UnwrapNamedArgument(call.Arguments[0]) is not AnonymousFunctionExpressionSyntax executor ||
            executor.Parameters.Count != 1 || executor.Parameters[0].Type is not { } completerType)
        {
            return null;
        }

        string completer = ResolveVisibleTypeName(_currentModule, completerType.Name);
        return FletTypeFacts.TryGetFunctionType(completer, out string[] parameters, out _) &&
               parameters.Length == 1 &&
               FletTypeFacts.TryGetResultTypes(parameters[0], out string awaited, out _)
            ? awaited
            : null;
    }

    private void CompileFutureFactory(CallExpressionSyntax call, string factory, string? expectedType)
    {
        call = RejectNamedArguments(call, $"Future.{factory} takes one positional argument.");
        if (call.Arguments.Count != 1)
        {
            Report("FLET1205",
                $"Future.{factory} expects exactly one argument, but received {call.Arguments.Count}.", call.Span);
            foreach (ExpressionSyntax extra in call.Arguments)
            {
                CompileExpression(extra);
                Emit(OpCode.Pop, extra.Span);
            }
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        string? expectedAwaited = GetExpectedAwaitedType(expectedType);
        ExpressionSyntax argument = call.Arguments[0];
        switch (factory)
        {
            case FutureResolved:
            {
                if (expectedAwaited is null)
                {
                    CompileExpression(argument);
                }
                else
                {
                    CompileExpression(argument, expectedAwaited);
                    string actual = InferExpressionType(argument);
                    ValidateTypeCompatibility(actual, expectedAwaited, "Future value", FutureResolved, argument.Span);
                    EmitIfNumericWidening(actual, expectedAwaited, argument.Span);
                    EmitTypeCheck(expectedAwaited, argument.Span);
                }
                Emit(OpCode.CompletedFuture, 0, call.Span);
                break;
            }
            case FutureFailed:
            {
                string errorType = InferExpressionType(argument);
                if (errorType != FletTypeFacts.Any && !IsErrorType(errorType))
                {
                    Report("FLET1970",
                        $"Future.failed needs an Error, but found '{errorType}'.", argument.Span);
                }
                CompileExpression(argument);
                Emit(OpCode.CompletedFuture, 1, call.Span);
                break;
            }
            default:
                CompileFutureFrom(argument, InferCompleterAwaitedType(call) ?? expectedAwaited ?? FletTypeFacts.Any,
                    call.Span);
                break;
        }
    }

    /// <summary>
    /// <c>Future.from(executor)</c>: makes a pending future, calls the executor at once with a completer, and yields
    /// the future. The completer is an ordinary function value, <c>fun(Result&lt;T, Error&gt;): Void</c>, so the
    /// executor may keep it and complete the future later, from a callback; completing it twice fails (FLET2031).
    /// </summary>
    /// <remarks>
    /// An exception the executor itself throws propagates to the caller of <c>Future.from</c>: the executor runs
    /// as an ordinary call. Once it has returned, a failure travels through <c>complete(Err(...))</c>.
    /// </remarks>
    private void CompileFutureFrom(ExpressionSyntax executor, string awaitedType, TextSpan span)
    {
        string futureType = FletTypeFacts.MakeFutureType(awaitedType);
        string resultType = MakeFutureResultType(awaitedType);
        string completerType = FletTypeFacts.MakeFunctionType([resultType], FletTypeFacts.Void);

        string executorType = InferExpressionType(executor);
        if (executor is AnonymousFunctionExpressionSyntax executorLambda
                ? !AcceptsSingleArgument(executorLambda, completerType)
                : executorType != FletTypeFacts.Any &&
                  (!FletTypeFacts.TryGetFunctionType(executorType, out string[] executorParameters, out _) ||
                   executorParameters.Length != 1 || !IsTypeAssignableTo(completerType, executorParameters[0])))
        {
            Report("FLET1971",
                $"Future.from needs a function that receives the completer, '{completerType}', " +
                $"but found '{executorType}'.", executor.Span);
        }

        Dictionary<string, VariableSymbol> scope = new(StringComparer.Ordinal);
        _scopes.Add(scope);
        string futureName = $"$future:{_futureCompleterCounter++}";
        VariableSymbol future = AllocateTemporary("future", futureType);
        scope.Add(futureName, future);
        ReserveFreshLoopCell(future, span, includeGlobal: true);
        Emit(OpCode.CreateFuture, span);
        EmitStore(future, span);

        if (executor is AnonymousFunctionExpressionSyntax lambda)
        {
            CompileAnonymousFunction(lambda, [completerType]);
        }
        else
        {
            CompileExpression(executor);
        }

        CompileAnonymousFunction(CreateCompleterLambda(futureName, span), [resultType]);
        _instructions.Add(new Instruction(OpCode.CallValue, 0, 1, span, _currentModule.Source.SourceIndex));
        Emit(OpCode.Pop, span);
        EmitLoad(future, span);
        PopScope();
    }

    private static AnonymousFunctionExpressionSyntax CreateCompleterLambda(string futureName, TextSpan span)
    {
        int position = span.Start;
        SyntaxToken Token(SyntaxKind kind, string text) => new(kind, position, text);
        const string resultName = "$result";
        FutureCompletionStatementSyntax completion = new(
            Token(SyntaxKind.IdentifierToken, futureName),
            new NameExpressionSyntax(Token(SyntaxKind.IdentifierToken, resultName)),
            span);
        BlockStatementSyntax body = new(
            Token(SyntaxKind.OpenBraceToken, string.Empty),
            [completion],
            Token(SyntaxKind.CloseBraceToken, string.Empty));
        return new AnonymousFunctionExpressionSyntax(
            Token(SyntaxKind.FunKeyword, string.Empty),
            Token(SyntaxKind.OpenParenthesisToken, string.Empty),
            [new ParameterSyntax(Token(SyntaxKind.IdentifierToken, resultName))],
            Token(SyntaxKind.CloseParenthesisToken, string.Empty),
            null,
            null,
            body,
            null,
            null);
    }

    /// <summary>
    /// <c>future.then(callback)</c> on a receiver statically known to be a <c>Future&lt;T&gt;</c>. The callback
    /// receives a <c>Result&lt;T, Error&gt;</c>; a lambda that leaves its one parameter unannotated gets that type,
    /// the way an <c>await</c>'s continuation does.
    /// </summary>
    private void CompileFutureThen(CallExpressionSyntax call, MemberAccessExpressionSyntax member, string awaitedType)
    {
        call = RejectNamedArguments(call, "then takes one positional callback.");
        string resultType = MakeFutureResultType(awaitedType);
        string callbackType = FletTypeFacts.MakeFunctionType([resultType], FletTypeFacts.Void);
        CompileExpression(member.Receiver);
        if (call.Arguments.Count != 1)
        {
            Report("FLET1205",
                $"then expects exactly one callback, '{callbackType}', but received {call.Arguments.Count} " +
                "argument(s).", call.Span);
            foreach (ExpressionSyntax extra in call.Arguments)
            {
                CompileExpression(extra);
                Emit(OpCode.Pop, extra.Span);
            }
            Emit(OpCode.Pop, call.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        ExpressionSyntax callback = call.Arguments[0];
        if (callback is AnonymousFunctionExpressionSyntax lambda)
        {
            if (!AcceptsSingleArgument(lambda, resultType))
            {
                Report("FLET1972",
                    $"then needs a callback of type '{callbackType}', but this function does not accept a " +
                    $"'{resultType}'.", callback.Span);
            }
            CompileAnonymousFunction(lambda, [resultType]);
        }
        else
        {
            string actual = InferExpressionType(callback);
            if (actual != FletTypeFacts.Any &&
                (!FletTypeFacts.TryGetFunctionType(actual, out string[] parameters, out _) ||
                 parameters.Length != 1 || !IsTypeAssignableTo(resultType, parameters[0])))
            {
                Report("FLET1972",
                    $"then needs a callback of type '{callbackType}', but found '{actual}'.", callback.Span);
            }
            CompileExpression(callback);
        }

        Emit(OpCode.FutureThen, call.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
    }

    // A lambda written for a then callback or a Future.from executor takes one by-value parameter, and an
    // annotation on it must accept what it will receive; an unannotated one is given that type.
    private bool AcceptsSingleArgument(AnonymousFunctionExpressionSyntax lambda, string argumentType) =>
        lambda.Parameters.Count == 1 && !lambda.Parameters[0].IsReference &&
        (lambda.Parameters[0].Type is not { } annotation ||
         IsTypeAssignableTo(argumentType, ResolveVisibleTypeName(_currentModule, annotation.Name)));
}
