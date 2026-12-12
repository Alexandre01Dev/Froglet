using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// Lowers the body of an async function, AST to AST, into continuation-passing style before bytecode (A8).
/// </summary>
/// <remarks>
/// <para>
/// The output is ordinary Froglet the compiler already knows how to run — closures capturing by reference,
/// <c>match</c> on a <c>Result</c>, <c>try</c>/<c>catch</c> — plus a few nodes of
/// <see cref="LoweredAwaitStatementSyntax"/>'s family that carry what only the type checker can finish, such as the
/// type of an awaited value. The function builds a pending <c>Future</c>, runs its body until the first
/// <c>await</c>, and hands the Future back; each <c>await</c> registers the rest of the function as a continuation
/// on the awaited Future, and the scheduler, never the code that completed it, runs that continuation.
/// </para>
/// <para>
/// Control that crosses an <c>await</c> is made explicit. Every segment of code that runs on its own — the start of
/// the function, each continuation, each loop iteration — is wrapped in a <c>try</c> that sends an error to the
/// handler of the place it came from: the function's Future, a lowered <c>catch</c>, or a <c>finally</c> on the
/// way out. <c>return</c>, <c>?</c>, <c>break</c> and <c>continue</c> become calls to the continuation they lead
/// to; a <c>finally</c>, a <c>defer</c> and a <c>using</c> become a function that runs the cleanup and then that
/// continuation. Loops become a trampolined recursive closure, so an iteration that does not suspend repeats
/// without growing the stack.
/// </para>
/// <para>
/// Code that neither awaits nor jumps out through a cleanup is left as it was, so a function pays for the parts
/// that actually suspend and nothing else.
/// </para>
/// </remarks>
internal sealed class AsyncLowerer
{
    private readonly TypeReferenceSyntax? _declaredReturnType;
    private readonly string _functionName;
    private readonly bool _isEventHandler;
    private readonly Func<string, string> _freshName;
    private readonly Action<string, string, TextSpan> _report;
    private readonly string _futureName;

    private AsyncLowerer(
        TypeReferenceSyntax? declaredReturnType,
        string functionName,
        bool isEventHandler,
        Func<string, string> freshName,
        Action<string, string, TextSpan> report)
    {
        _declaredReturnType = declaredReturnType;
        _functionName = functionName;
        _isEventHandler = isEventHandler;
        _freshName = freshName;
        _report = report;
        _futureName = freshName("future");
    }

    /// <summary>Whether <paramref name="node"/> awaits, not counting the functions nested in it.</summary>
    public static bool ContainsAwait(SyntaxNode node)
    {
        if (node is AwaitExpressionSyntax or AwaitBindingStatementSyntax or ForStatementSyntax { AwaitKeyword: not null })
            return true;
        if (node is AnonymousFunctionExpressionSyntax or FunctionDeclarationSyntax or ClassDeclarationSyntax or
            InterfaceDeclarationSyntax)
        {
            return false;
        }

        foreach (SyntaxNode child in node.GetChildren())
        {
            if (ContainsAwait(child))
                return true;
        }

        return false;
    }

    /// <summary>Whether a function with this body and modifier is async: declared so, or awaiting.</summary>
    public static bool IsAsyncBody(bool declaredAsync, SyntaxNode? body) =>
        declaredAsync || body is not null && ContainsAwait(body);

    /// <summary>Builds the written type <c>Future&lt;T&gt;</c> over a declared result type, or over Any.</summary>
    public static TypeReferenceSyntax MakeFutureType(TypeReferenceSyntax? awaited, int position)
    {
        TypeReferenceSyntax argument = awaited ?? new TypeReferenceSyntax(
            new SyntaxToken(SyntaxKind.IdentifierToken, position, FletTypeFacts.Any));
        int at = awaited?.Span.Start ?? position;
        return new TypeReferenceSyntax(
            new SyntaxToken(SyntaxKind.IdentifierToken, at, FletTypeFacts.Future),
            new SyntaxToken(SyntaxKind.LessToken, at, string.Empty),
            [argument],
            [],
            new SyntaxToken(SyntaxKind.GreaterToken, at, string.Empty));
    }

    /// <summary>
    /// Lowers <paramref name="body"/>. <paramref name="declaredReturnType"/> is the <c>T</c> the function was
    /// written with; the lowered body returns a <c>Future&lt;T&gt;</c>.
    /// </summary>
    public static BlockStatementSyntax Lower(
        BlockStatementSyntax body,
        TypeReferenceSyntax? declaredReturnType,
        string functionName,
        bool isEventHandler,
        Func<string, string> freshName,
        Action<string, string, TextSpan> report)
    {
        AsyncLowerer lowerer = new(declaredReturnType, functionName, isEventHandler, freshName, report);
        return lowerer.LowerBody(body);
    }

    // ------------------------------------------------------------------------------------------------------------
    // Contexts and continuations
    // ------------------------------------------------------------------------------------------------------------

    private enum Segment
    {
        /// <summary>The function's own frame: leaving it returns the Future.</summary>
        Root,

        /// <summary>A closure the lowering made: leaving it returns nothing anyone reads.</summary>
        Closure
    }

    // Each transfer returns statements that perform it and leave the segment they are emitted in.
    private delegate List<StatementSyntax> ReturnTransfer(Context at, ExpressionSyntax? value, TextSpan span);

    private delegate List<StatementSyntax> ThrowTransfer(Context at, ExpressionSyntax error, TextSpan span);

    private delegate List<StatementSyntax> JumpTransfer(Context at, TextSpan span);

    private sealed record Context(
        Segment Segment,
        ReturnTransfer Return,
        ThrowTransfer Throw,
        JumpTransfer? Break,
        JumpTransfer? Continue,
        string? CaughtError)
    {
        public Context InClosure => this with { Segment = Segment.Closure };
    }

    private abstract class Next
    {
        /// <summary>Statements that run the continuation and leave the segment they are emitted in.</summary>
        public abstract List<StatementSyntax> Emit(Context at, TextSpan span);
    }

    /// <summary>A continuation held in a local function value: emitted as a call, any number of times.</summary>
    private sealed class CallNext(AsyncLowerer owner, string name) : Next
    {
        public override List<StatementSyntax> Emit(Context at, TextSpan span) =>
            [CallStatement(Name(name, span), span), owner.Exit(at, span)];
    }

    /// <summary>A continuation whose statements are small and generated afresh at each use.</summary>
    private sealed class ActionNext(Func<Context, TextSpan, List<StatementSyntax>> action) : Next
    {
        public override List<StatementSyntax> Emit(Context at, TextSpan span) => action(at, span);
    }

    /// <summary>The rest of a statement list, lowered where it is emitted: only ever emitted once.</summary>
    private sealed class InlineNext(AsyncLowerer owner, IReadOnlyList<StatementSyntax> rest, Next after, BlockScope scope)
        : Next
    {
        public IReadOnlyList<StatementSyntax> Rest { get; } = rest;

        public Next After { get; } = after;

        public BlockScope Scope { get; } = scope;

        public override List<StatementSyntax> Emit(Context at, TextSpan span) =>
            owner.LowerList(Rest, at, After, Scope, span);
    }

    /// <summary>
    /// The names one source block declares. A split at an <c>await</c> nests what follows into a closure, where the
    /// compiler would accept a redeclaration it rejects in one block; the lowerer reports it instead.
    /// </summary>
    private sealed class BlockScope
    {
        private readonly HashSet<string> _beforeSplit = new(StringComparer.Ordinal);
        private readonly HashSet<string> _current = new(StringComparer.Ordinal);

        public void Split()
        {
            _beforeSplit.UnionWith(_current);
            _current.Clear();
        }

        public bool Declare(string name)
        {
            // The name is recorded in any case; it is a new declaration only if the split had not seen it either.
            bool added = _current.Add(name);
            return added && !_beforeSplit.Contains(name);
        }

        public bool WasDeclaredBeforeSplit(string name) => _beforeSplit.Contains(name);
    }

    // ------------------------------------------------------------------------------------------------------------
    // The function
    // ------------------------------------------------------------------------------------------------------------

    private BlockStatementSyntax LowerBody(BlockStatementSyntax body)
    {
        TextSpan start = new(body.OpenBraceToken.Span.Start, 0);
        TextSpan end = new(body.CloseBraceToken.Span.Start, 0);
        Context root = new(
            Segment.Root,
            (at, value, span) =>
            [
                new LoweredCompletionStatementSyntax(_futureName, value, isError: false, isReturn: true,
                    _declaredReturnType, _functionName, span),
                Exit(at, span)
            ],
            (at, error, span) =>
            [
                new LoweredCompletionStatementSyntax(_futureName, error, isError: true, isReturn: false,
                    _declaredReturnType, _functionName, span),
                Exit(at, span)
            ],
            null,
            null,
            null);
        Next fallsOffTheEnd = new ActionNext((at, span) =>
        [
            new LoweredCompletionStatementSyntax(_futureName, null, isError: false, isReturn: false,
                _declaredReturnType, _functionName, span),
            Exit(at, span)
        ]);

        VariableDeclarationSyntax future = new(
            Token(SyntaxKind.ConstKeyword, "const", start),
            Identifier(_futureName, start),
            Token(SyntaxKind.ColonToken, ":", start),
            MakeFutureType(_declaredReturnType, start.Start),
            Token(SyntaxKind.EqualsToken, "=", start),
            new LoweredFutureCreationExpressionSyntax(start));
        List<StatementSyntax> lowered = LowerList(body.Statements, root, fallsOffTheEnd, new BlockScope(), end);
        return new BlockStatementSyntax(
            body.OpenBraceToken,
            [future, Wrap(lowered, root, start), new LoweredRootReturnStatementSyntax(_futureName, end)],
            body.CloseBraceToken);
    }

    // ------------------------------------------------------------------------------------------------------------
    // Statement lists
    // ------------------------------------------------------------------------------------------------------------

    private List<StatementSyntax> LowerList(
        IReadOnlyList<StatementSyntax> statements,
        Context context,
        Next next,
        BlockScope scope,
        TextSpan endSpan)
    {
        List<StatementSyntax> normalized = Normalize(statements);
        List<StatementSyntax> output = [];
        for (int index = 0; index < normalized.Count; index++)
        {
            StatementSyntax statement = normalized[index];
            DeclareNames(statement, scope);
            if (!NeedsLowering(statement, context))
            {
                output.Add(RewriteStatement(statement, context, new JumpState()));
                continue;
            }

            StatementSyntax[] rest = normalized.Skip(index + 1).ToArray();
            Next statementNext = rest.Length == 0 ? next : new InlineNext(this, rest, next, scope);
            if (statement is not AwaitBindingStatementSyntax)
                statementNext = Materialize(statementNext, context, output, statement.Span);
            else
                scope.Split();
            output.AddRange(LowerStatement(statement, context, statementNext));
            return output;
        }

        output.AddRange(next.Emit(context, endSpan));
        return output;
    }

    // A continuation used from more than one place, or from inside a nested scope, becomes a local function.
    private Next Materialize(Next next, Context context, List<StatementSyntax> output, TextSpan span)
    {
        if (next is not InlineNext inline)
            return next;

        string name = _freshName("k");
        Context inside = context.InClosure;
        List<StatementSyntax> body = LowerList(inline.Rest, inside, inline.After, inline.Scope, span);
        output.Add(LocalFunction(name, [], [Wrap(body, inside, span)], span));
        return new CallNext(this, name);
    }

    private void DeclareNames(StatementSyntax statement, BlockScope scope)
    {
        SyntaxToken? identifier = statement switch
        {
            VariableDeclarationSyntax variable => variable.Identifier,
            FunctionDeclarationSyntax function => function.Identifier,
            _ => null
        };
        if (identifier is null || identifier.Text.StartsWith('$'))
            return;
        if (scope.WasDeclaredBeforeSplit(identifier.Text))
            _report("FLET1201", $"Variable '{identifier.Text}' is already declared.", identifier.Span);
        scope.Declare(identifier.Text);
    }

    // ------------------------------------------------------------------------------------------------------------
    // What needs lowering
    // ------------------------------------------------------------------------------------------------------------

    private static bool NeedsLowering(StatementSyntax statement, Context context) =>
        ContainsAwait(statement) || JumpsOutThroughCleanup(statement, context, insideCleanup: false, loopDepth: 0);

    // A jump that leaves through a finally, a defer or a using must run that cleanup before the continuation it
    // leads to, which an in-place rewrite cannot order; the construct is lowered instead.
    private static bool JumpsOutThroughCleanup(SyntaxNode node, Context context, bool insideCleanup, int loopDepth)
    {
        switch (node)
        {
            case AnonymousFunctionExpressionSyntax or FunctionDeclarationSyntax:
                return false;
            case ReturnStatementSyntax or ResultPropagationExpressionSyntax when insideCleanup:
                return true;
            case BreakStatementSyntax or ContinueStatementSyntax when insideCleanup && loopDepth == 0:
                return context.Break is not null;
            case WhileStatementSyntax or ForStatementSyntax:
                return node.GetChildren().Any(child =>
                    JumpsOutThroughCleanup(child, context, insideCleanup, loopDepth + 1));
            case TryStatementSyntax { FinallyClause: not null } tryStatement:
                return JumpsOutThroughCleanup(tryStatement.TryBody, context, true, loopDepth) ||
                    tryStatement.CatchClauses.Any(clause =>
                        JumpsOutThroughCleanup(clause.Body, context, true, loopDepth)) ||
                    JumpsOutThroughCleanup(tryStatement.FinallyClause.Body, context, insideCleanup, loopDepth);
            case BlockStatementSyntax block when block.Statements.Any(statement => statement is DeferStatementSyntax):
                return block.Statements.Any(statement => JumpsOutThroughCleanup(statement, context, true, loopDepth));
            case UsingStatementSyntax usingStatement:
                return JumpsOutThroughCleanup(usingStatement.Declaration, context, insideCleanup, loopDepth) ||
                    JumpsOutThroughCleanup(usingStatement.Body, context, true, loopDepth);
            default:
                return node.GetChildren().Any(child =>
                    JumpsOutThroughCleanup(child, context, insideCleanup, loopDepth));
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Lowering one statement that suspends or jumps through a cleanup
    // ------------------------------------------------------------------------------------------------------------

    private List<StatementSyntax> LowerStatement(StatementSyntax statement, Context context, Next next) =>
        statement switch
        {
            AwaitBindingStatementSyntax binding => LowerAwait(binding, context, next),
            IfStatementSyntax conditional => LowerIf(conditional, context, next),
            BlockStatementSyntax block =>
            [
                Block(LowerList(block.Statements, context, next, new BlockScope(), block.CloseBraceToken.Span),
                    block.Span),
                Exit(context, block.Span)
            ],
            WhileStatementSyntax loop => LowerWhile(loop.Condition, loop.Body.Statements, loop.Span, context, next),
            ForStatementSyntax loop => LowerFor(loop, context, next),
            TryStatementSyntax tryStatement => LowerTry(tryStatement, context, next),
            UsingStatementSyntax usingStatement => LowerUsing(usingStatement, context, next),
            MatchStatementSyntax match => LowerMatch(match, context, next),
            _ => LowerUnsupported(statement, context, next)
        };

    private List<StatementSyntax> LowerUnsupported(StatementSyntax statement, Context context, Next next)
    {
        // Every statement that can hold an await in its own expressions was normalized; what reaches here holds
        // one where the lowering cannot reach (a trailing child block). The compiler reports that await at its
        // own position; the rest of the function still lowers.
        List<StatementSyntax> output = [RewriteStatement(statement, context, new JumpState())];
        output.AddRange(next.Emit(context, statement.Span));
        return output;
    }

    // await, in its one normalized form: `$v = await future`, then the rest. The rest runs in the continuation,
    // after a match that turns an Err into a throw at the point of the await.
    private List<StatementSyntax> LowerAwait(AwaitBindingStatementSyntax binding, Context context, Next next)
    {
        TextSpan span = binding.AwaitSpan;
        string result = _freshName("r");
        string error = _freshName("e");
        string raw = binding.Name + "raw";
        Context inside = context.InClosure;
        MatchArmSyntax success = new(
            null,
            null,
            Token(SyntaxKind.ArrowToken, "=>", span),
            null,
            Block([new LoweredAwaitedValueStatementSyntax(binding.Name, raw, span), .. next.Emit(inside, span)], span),
            new EnumVariantPatternSyntax(null, Identifier("Ok", span),
                [new MatchBindingPatternSyntax(Identifier(raw, span))], span));
        MatchArmSyntax failure = new(
            null,
            null,
            Token(SyntaxKind.ArrowToken, "=>", span),
            null,
            Block(inside.Throw(inside, Name(error, span), span), span),
            new EnumVariantPatternSyntax(null, Identifier("Err", span),
                [new MatchBindingPatternSyntax(Identifier(error, span))], span));
        MatchStatementSyntax dispatch = new(
            Identifier("match", span),
            Token(SyntaxKind.OpenParenthesisToken, "(", span),
            Name(result, span),
            Token(SyntaxKind.CloseParenthesisToken, ")", span),
            Token(SyntaxKind.OpenBraceToken, "{", span),
            [success, failure],
            Token(SyntaxKind.CloseBraceToken, "}", span));
        AnonymousFunctionExpressionSyntax continuation = Lambda([Parameter(result, null, span)],
            [Wrap([dispatch], inside, span)], span);
        return [new LoweredAwaitStatementSyntax(binding.Future, continuation, raw, span), Exit(context, span)];
    }

    private List<StatementSyntax> LowerIf(IfStatementSyntax conditional, Context context, Next next)
    {
        ExpressionSyntax condition = RewriteExpression(conditional.Condition, context, new JumpState());
        BlockStatementSyntax thenBlock = Block(
            LowerList(conditional.ThenStatement.Statements, context, next, new BlockScope(),
                conditional.ThenStatement.CloseBraceToken.Span),
            conditional.ThenStatement.Span);
        BlockStatementSyntax elseBlock = conditional.ElseStatement switch
        {
            null => Block(next.Emit(context, conditional.Span), conditional.Span),
            BlockStatementSyntax block => Block(
                LowerList(block.Statements, context, next, new BlockScope(), block.CloseBraceToken.Span),
                block.Span),
            StatementSyntax other => Block(
                LowerList([other], context, next, new BlockScope(), other.Span), other.Span)
        };
        return
        [
            new IfStatementSyntax(conditional.IfKeyword, condition, thenBlock,
                conditional.ElseKeyword ?? Token(SyntaxKind.ElseKeyword, "else", conditional.Span), elseBlock),
            Exit(context, conditional.Span)
        ];
    }

    // A loop that awaits is a trampoline: $loop runs iterations ($iter) while each one ends without suspending,
    // and an iteration that suspended calls $loop again when it ends. $state says which case an iteration's end
    // is in: 1 while the trampoline is on the stack, 2 once an iteration has ended inside it, 0 otherwise.
    private List<StatementSyntax> LowerWhile(
        ExpressionSyntax condition,
        IReadOnlyList<StatementSyntax> body,
        TextSpan span,
        Context context,
        Next next,
        IReadOnlyList<StatementSyntax>? iterationPrologue = null)
    {
        string state = _freshName("state");
        string loop = _freshName("loop");
        string iteration = _freshName("iter");
        Next after = next;
        Next iterationEnd = new ActionNext((at, end) =>
        [
            new IfStatementSyntax(
                Token(SyntaxKind.IfKeyword, "if", end),
                Binary(Name(state, end), SyntaxKind.EqualsEqualsToken, "==", IntLiteral(1, end)),
                Block([Assign(state, IntLiteral(2, end), end)], end),
                Token(SyntaxKind.ElseKeyword, "else", end),
                Block([CallStatement(Name(loop, end), end)], end)),
            Exit(at, end)
        ]);
        Context loopContext = context with
        {
            Break = (at, jump) => after.Emit(at, jump),
            Continue = (at, jump) => iterationEnd.Emit(at, jump)
        };
        Context inside = loopContext.InClosure;
        List<StatementSyntax> iterationBody = [.. iterationPrologue ?? [], .. body];
        StatementSyntax test = new IfStatementSyntax(
            Token(SyntaxKind.IfKeyword, "if", span),
            RewriteExpression(condition, inside, new JumpState()),
            Block(LowerList(iterationBody, inside, iterationEnd, new BlockScope(), span), span),
            Token(SyntaxKind.ElseKeyword, "else", span),
            Block(after.Emit(inside, span), span));
        AnonymousFunctionExpressionSyntax iterate = Lambda([], [Wrap([test], inside, span)], span);

        StatementSyntax trampoline = new WhileStatementSyntax(
            Token(SyntaxKind.WhileKeyword, "while", span),
            new LiteralExpressionSyntax(Token(SyntaxKind.TrueKeyword, "true", span, true)),
            Block(
            [
                Assign(state, IntLiteral(1, span), span),
                CallStatement(Name(iteration, span), span),
                new IfStatementSyntax(
                    Token(SyntaxKind.IfKeyword, "if", span),
                    Binary(Name(state, span), SyntaxKind.EqualsEqualsToken, "==", IntLiteral(2, span)),
                    Block([new ContinueStatementSyntax(Token(SyntaxKind.ContinueKeyword, "continue", span))], span),
                    null,
                    null),
                Assign(state, IntLiteral(0, span), span),
                new ReturnStatementSyntax(ReturnKeyword(span), null)
            ], span));
        return
        [
            Var(state, IntLiteral(0, span), span),
            LocalFunction(loop, [], [Const(iteration, iterate, span), trampoline], span),
            CallStatement(Name(loop, span), span),
            Exit(context, span)
        ];
    }

    // for … in, when its body awaits: the same iteration the compiler emits for an ordinary loop (one evaluation of
    // the collection, a version checked at every step, an item typed like the loop variable), spelled as a while.
    private List<StatementSyntax> LowerFor(ForStatementSyntax loop, Context context, Next next)
    {
        TextSpan span = loop.Span;
        List<StatementSyntax> output = [];
        string index = _freshName("index");
        ExpressionSyntax condition;
        List<StatementSyntax> prologue = [];
        if (loop.Collection is RangeExpressionSyntax range)
        {
            string end = _freshName("end");
            string step = _freshName("step");
            output.Add(Var(index, new LoweredRangeValueExpressionSyntax(
                RewriteExpression(range.Start, context, new JumpState()), "start", range.Start.Span), span));
            output.Add(Const(end, new LoweredRangeValueExpressionSyntax(
                RewriteExpression(range.End, context, new JumpState()), "end", range.End.Span), span));
            output.Add(Const(step, new LoweredRangeValueExpressionSyntax(
                range.Step is null ? null : RewriteExpression(range.Step, context, new JumpState()), "step",
                range.Step?.Span ?? range.DotDotToken.Span), span));
            condition = new IfExpressionSyntax(
                Token(SyntaxKind.IfKeyword, "if", span),
                Token(SyntaxKind.OpenParenthesisToken, "(", span),
                Binary(Name(step, span), SyntaxKind.GreaterToken, ">", IntLiteral(0, span)),
                Token(SyntaxKind.CloseParenthesisToken, ")", span),
                Binary(Name(index, span), SyntaxKind.LessToken, "<", Name(end, span)),
                Token(SyntaxKind.ElseKeyword, "else", span),
                Binary(Name(index, span), SyntaxKind.GreaterToken, ">", Name(end, span)));
            prologue.Add(new VariableDeclarationSyntax(
                Token(SyntaxKind.VarKeyword, "var", loop.Identifier.Span),
                loop.Identifier,
                Token(SyntaxKind.ColonToken, ":", loop.Identifier.Span),
                new TypeReferenceSyntax(Identifier(FletTypeFacts.Int, loop.Identifier.Span)),
                Token(SyntaxKind.EqualsToken, "=", loop.Identifier.Span),
                Name(index, loop.Identifier.Span)));
            prologue.Add(Assign(index, Binary(Name(index, span), SyntaxKind.PlusToken, "+", Name(step, span)), span));
        }
        else
        {
            string collection = _freshName("collection");
            string version = _freshName("version");
            // for (item in x?): the compiler reads the `?` by the type of x, which is not known here.
            ExpressionSyntax source = loop.Collection is ResultPropagationExpressionSyntax optionalSource
                ? new LoweredOptionalSourceExpressionSyntax(
                    LowerPropagation(optionalSource,
                        RewriteExpression(optionalSource.Expression, context, new JumpState()), context),
                    collection)
                : RewriteExpression(loop.Collection, context, new JumpState());
            output.Add(new LoweredTypedDeclarationSyntax(Identifier(collection, loop.Collection.Span), source,
                source));
            output.Add(Const(version, new LoweredIterationExpressionSyntax(LoweredIterationPart.Version, collection,
                null, null, loop.Collection.Span, loop.Identifier.Span), span));
            output.Add(Var(index, IntLiteral(0, span), span));
            condition = Binary(Name(index, span), SyntaxKind.LessToken, "<",
                new LoweredIterationExpressionSyntax(LoweredIterationPart.Count, collection, null, version,
                    loop.Collection.Span, loop.Identifier.Span));
            LoweredIterationExpressionSyntax item = new(LoweredIterationPart.Item, collection, index, version,
                loop.Collection.Span, loop.Identifier.Span);
            prologue.Add(new LoweredTypedDeclarationSyntax(loop.Identifier, item, item));
            if (loop.GetValueIdentifier() is { } valueIdentifier)
            {
                // for (key, value in map): the value at the same index, against the same version.
                LoweredIterationExpressionSyntax value = new(LoweredIterationPart.Value, collection, index, version,
                    loop.Collection.Span, valueIdentifier.Span);
                prologue.Add(new LoweredTypedDeclarationSyntax(valueIdentifier, value, value));
            }
            prologue.Add(Assign(index, Binary(Name(index, span), SyntaxKind.PlusToken, "+", IntLiteral(1, span)),
                span));
        }

        output.AddRange(LowerWhile(condition, loop.Body.Statements, span, context, next, prologue));
        return output;
    }

    // try / catch / finally. A finally becomes `$finally($then)`, which runs the cleanup and then whatever was
    // leaving — the next statement, a return, an error, a break — passed as $then. The catch clauses become
    // `$catch($err)`, which tests them in order and sends an error none of them takes on outward.
    private List<StatementSyntax> LowerTry(TryStatementSyntax tryStatement, Context context, Next next)
    {
        TextSpan span = tryStatement.Span;
        List<StatementSyntax> output = [];
        string? cleanup = tryStatement.FinallyClause is null ? null : _freshName("finally");
        string? handler = tryStatement.CatchClauses.Count == 0 ? null : _freshName("catch");

        // Runs `transfer` after the finally; without one, at once.
        List<StatementSyntax> Through(Func<Context, List<StatementSyntax>> transfer, Context at, TextSpan jump)
        {
            if (cleanup is null)
                return transfer(at);
            Context afterCleanup = context.InClosure;
            AnonymousFunctionExpressionSyntax then = Lambda([], [Wrap(transfer(afterCleanup), afterCleanup, jump)],
                jump);
            return [CallStatement(Name(cleanup, jump), jump, then), Exit(at, jump)];
        }

        ReturnTransfer returnThrough = (at, value, jump) =>
        {
            if (cleanup is null)
                return context.Return(at, value, jump);
            if (value is null)
                return Through(inner => context.Return(inner, null, jump), at, jump);
            string saved = _freshName("returned");
            return
            [
                new LoweredTypedDeclarationSyntax(Identifier(saved, jump), value, value),
                .. Through(inner => context.Return(inner, Name(saved, jump), jump), at, jump)
            ];
        };
        ThrowTransfer throwOutward = (at, error, jump) => Through(inner => context.Throw(inner, error, jump), at, jump);
        JumpTransfer? breakThrough = context.Break is null
            ? null
            : (at, jump) => Through(inner => context.Break(inner, jump), at, jump);
        JumpTransfer? continueThrough = context.Continue is null
            ? null
            : (at, jump) => Through(inner => context.Continue(inner, jump), at, jump);
        Next completes = new ActionNext((at, jump) => Through(inner => next.Emit(inner, jump), at, jump));

        if (cleanup is not null)
        {
            string then = _freshName("then");
            Context cleanupContext = context.InClosure;
            List<StatementSyntax> cleanupBody = LowerList(tryStatement.FinallyClause!.Body.Statements,
                cleanupContext, new CallNext(this, then), new BlockScope(),
                tryStatement.FinallyClause.Body.CloseBraceToken.Span);
            output.Add(LocalFunction(cleanup, [Parameter(then, null, span)],
                [Wrap(cleanupBody, cleanupContext, tryStatement.FinallyClause.Span)], span));
        }

        if (handler is not null)
        {
            string error = _freshName("err");
            Context catchContext = new(Segment.Closure, returnThrough, throwOutward, breakThrough, continueThrough,
                error);
            StatementSyntax chain = Block(throwOutward(catchContext, Name(error, span), span), span);
            for (int index = tryStatement.CatchClauses.Count - 1; index >= 0; index--)
            {
                CatchClauseSyntax clause = tryStatement.CatchClauses[index];
                ParameterSyntax parameter = clause.ErrorParameter;
                TypeReferenceSyntax caught = parameter.Type ?? new TypeReferenceSyntax(
                    Identifier(FletTypeFacts.Error, parameter.Span));
                BlockStatementSyntax clauseBody = Block(
                [
                    new LoweredCheckStatementSyntax(null, parameter, parameter.Span),
                    .. LowerList(clause.Body.Statements, catchContext, completes, new BlockScope(),
                        clause.Body.CloseBraceToken.Span)
                ], clause.Body.Span);
                chain = new IfStatementSyntax(
                    Token(SyntaxKind.IfKeyword, "if", clause.CatchKeyword.Span),
                    new IsExpressionSyntax(Name(error, parameter.Span), Token(SyntaxKind.IsKeyword, "is", parameter.Span),
                        caught, parameter.Identifier),
                    clauseBody,
                    Token(SyntaxKind.ElseKeyword, "else", clause.Span),
                    chain);
            }

            output.Add(LocalFunction(handler,
                [Parameter(error, new TypeReferenceSyntax(Identifier(FletTypeFacts.Error, span)), span)],
                [Wrap([chain], catchContext, span)], span));
        }

        ThrowTransfer throwFromBody = handler is null
            ? throwOutward
            : (at, error, jump) => [CallStatement(Name(handler, jump), jump, error), Exit(at, jump)];
        Context bodyContext = context with
        {
            Return = returnThrough,
            Throw = throwFromBody,
            Break = breakThrough,
            Continue = continueThrough
        };
        List<StatementSyntax> body = LowerList(tryStatement.TryBody.Statements, bodyContext, completes,
            new BlockScope(), tryStatement.TryBody.CloseBraceToken.Span);
        output.Add(Wrap(body, bodyContext, tryStatement.TryKeyword.Span));
        output.Add(Exit(context, span));
        return output;
    }

    // using (var x = e) { body }: { var x = e; check; try { body } finally { x.dispose(); } }, then lowered.
    private List<StatementSyntax> LowerUsing(UsingStatementSyntax usingStatement, Context context, Next next)
    {
        TextSpan span = usingStatement.Span;
        SyntaxToken resource = usingStatement.Declaration.Identifier;
        StatementSyntax dispose = new ExpressionStatementSyntax(new CallExpressionSyntax(
            new MemberAccessExpressionSyntax(Name(resource.Text, resource.Span),
                Token(SyntaxKind.DotToken, ".", resource.Span), Identifier("dispose", resource.Span)),
            Token(SyntaxKind.OpenParenthesisToken, "(", resource.Span),
            [],
            Token(SyntaxKind.CloseParenthesisToken, ")", resource.Span)));
        TryStatementSyntax guarded = new(
            usingStatement.UsingKeyword,
            usingStatement.Body,
            [],
            new FinallyClauseSyntax(Token(SyntaxKind.FinallyKeyword, "finally", span), Block([dispose], span)));
        BlockStatementSyntax scope = Block(
        [
            usingStatement.Declaration,
            new LoweredCheckStatementSyntax(resource, null, usingStatement.Declaration.Span),
            guarded
        ], span);
        return LowerStatement(scope, context, next);
    }

    private List<StatementSyntax> LowerMatch(MatchStatementSyntax match, Context context, Next next)
    {
        List<MatchArmSyntax> arms = [];
        foreach (MatchArmSyntax arm in match.Arms)
        {
            IReadOnlyList<StatementSyntax> statements = arm.Body?.Statements ??
                [new ExpressionStatementSyntax(arm.Value!)];
            TextSpan end = arm.Body?.CloseBraceToken.Span ?? arm.Value!.Span;
            arms.Add(new MatchArmSyntax(arm.Pattern, arm.Wildcard, arm.Arrow, null,
                Block(LowerList(statements, context, next, new BlockScope(), end), arm.Span), arm.VariantPattern));
        }

        return
        [
            new MatchStatementSyntax(match.Keyword, match.OpenParenthesis,
                RewriteExpression(match.Subject, context, new JumpState()), match.CloseParenthesis, match.OpenBrace,
                arms, match.CloseBrace),
            Exit(context, match.Span)
        ];
    }

    // ------------------------------------------------------------------------------------------------------------
    // Normalization: every await moved out of expressions into `$v = await future`, in evaluation order
    // ------------------------------------------------------------------------------------------------------------

    private List<StatementSyntax> Normalize(IReadOnlyList<StatementSyntax> statements)
    {
        List<StatementSyntax> output = [];
        for (int index = 0; index < statements.Count; index++)
        {
            StatementSyntax statement = statements[index];
            if (statement is DeferStatementSyntax defer)
            {
                // `defer d; rest` is `try { rest } finally { d; }`: the cleanup runs on every way out, after rest.
                TextSpan span = defer.Span;
                output.Add(new TryStatementSyntax(
                    Token(SyntaxKind.TryKeyword, "try", span),
                    Block(statements.Skip(index + 1).ToArray(), span),
                    [],
                    new FinallyClauseSyntax(Token(SyntaxKind.FinallyKeyword, "finally", span),
                        Block([new ExpressionStatementSyntax(defer.Expression)], span))));
                return output;
            }

            output.AddRange(NormalizeStatement(statement));
        }

        return output;
    }

    private List<StatementSyntax> NormalizeStatement(StatementSyntax statement)
    {
        List<StatementSyntax> before = [];
        switch (statement)
        {
            case ExpressionStatementSyntax expression when ContainsAwait(expression.Expression):
            {
                ExpressionSyntax residual = Linearize(expression.Expression, before);
                if (residual is not NameExpressionSyntax { IdentifierToken.Text: ['$', ..] })
                    before.Add(new ExpressionStatementSyntax(residual));
                return before;
            }
            case VariableDeclarationSyntax { Initializer: { } initializer } variable when ContainsAwait(initializer):
                before.Add(new VariableDeclarationSyntax(variable.Keyword, variable.Identifier, variable.ColonToken,
                    variable.Type, variable.EqualsToken, Linearize(initializer, before), variable.RefKeyword,
                    variable.PrivateKeyword, variable.ReadonlyKeyword, variable.StaticKeyword));
                return before;
            case ReturnStatementSyntax { Expression: { } value } returnStatement when ContainsAwait(value):
                before.Add(new ReturnStatementSyntax(returnStatement.ReturnKeyword, Linearize(value, before)));
                return before;
            case ThrowStatementSyntax { Expression: { } error } throwStatement when ContainsAwait(error):
                before.Add(new ThrowStatementSyntax(throwStatement.ThrowKeyword, Linearize(error, before)));
                return before;
            case IfStatementSyntax conditional:
            {
                StatementSyntax? elseStatement = conditional.ElseStatement is IfStatementSyntax elseIf &&
                    ContainsAwait(elseIf.Condition)
                        ? Block([elseIf], elseIf.Span)
                        : conditional.ElseStatement;
                ExpressionSyntax condition = ContainsAwait(conditional.Condition)
                    ? Linearize(conditional.Condition, before)
                    : conditional.Condition;
                before.Add(new IfStatementSyntax(conditional.IfKeyword, condition, conditional.ThenStatement,
                    conditional.ElseKeyword, elseStatement));
                return before;
            }
            case WhileStatementSyntax loop when ContainsAwait(loop.Condition):
            {
                // The condition is evaluated before every iteration, so it moves inside: while (true) { if (c)
                // { body } else { break; } }. A continue still reaches the condition first.
                TextSpan span = loop.Condition.Span;
                IfStatementSyntax test = new(
                    Token(SyntaxKind.IfKeyword, "if", span),
                    loop.Condition,
                    loop.Body,
                    Token(SyntaxKind.ElseKeyword, "else", span),
                    Block([new BreakStatementSyntax(Token(SyntaxKind.BreakKeyword, "break", span))], span));
                before.Add(new WhileStatementSyntax(loop.WhileKeyword,
                    new LiteralExpressionSyntax(Token(SyntaxKind.TrueKeyword, "true", span, true)),
                    Block([test], loop.Body.Span)));
                return before;
            }
            case ForStatementSyntax { AwaitKeyword: not null } loop:
                return NormalizeForAwait(loop);
            case ForStatementSyntax loop when ContainsAwait(loop.Collection):
            {
                ExpressionSyntax collection = loop.Collection is RangeExpressionSyntax range
                    ? new RangeExpressionSyntax(
                        LinearizeSpilled(range.Start, before, ContainsAwait(range.End) ||
                            range.Step is not null && ContainsAwait(range.Step)),
                        range.DotDotToken,
                        LinearizeSpilled(range.End, before, range.Step is not null && ContainsAwait(range.Step)),
                        range.StepToken,
                        range.Step is null ? null : Linearize(range.Step, before))
                    : Linearize(loop.Collection, before);
                before.Add(new ForStatementSyntax(loop.ForKeyword, loop.OpenParenthesisToken, loop.Identifier,
                    loop.InKeyword, collection, loop.CloseParenthesisToken, loop.Body, null, loop.CommaTokens,
                    loop.AdditionalIdentifiers));
                return before;
            }
            case UsingStatementSyntax usingStatement when usingStatement.Declaration.Initializer is { } resource &&
                                                         ContainsAwait(resource):
            {
                VariableDeclarationSyntax declaration = usingStatement.Declaration;
                before.Add(new UsingStatementSyntax(usingStatement.UsingKeyword,
                    new VariableDeclarationSyntax(declaration.Keyword, declaration.Identifier,
                        declaration.ColonToken, declaration.Type, declaration.EqualsToken,
                        Linearize(resource, before), declaration.RefKeyword, declaration.PrivateKeyword,
                        declaration.ReadonlyKeyword, declaration.StaticKeyword),
                    usingStatement.Body));
                return before;
            }
            case MatchStatementSyntax match when ContainsAwait(match.Subject):
                before.Add(new MatchStatementSyntax(match.Keyword, match.OpenParenthesis,
                    Linearize(match.Subject, before), match.CloseParenthesis, match.OpenBrace, match.Arms,
                    match.CloseBrace));
                return before;
            case EmitStatementSyntax emit when emit.Arguments.Any(ContainsAwait):
                before.Add(new EmitStatementSyntax(emit.EmitKeyword, emit.PathSegments, emit.OpenParenthesisToken,
                    LinearizeSequence(emit.Arguments, before), emit.CloseParenthesisToken));
                return before;
            default:
                return [statement];
        }
    }

    // for await (item in source) { body }, over anything whose next() returns a Future of a value with `done` and
    // `value` (std.sync's Received):
    //   const $source = source;
    //   while (true) { var $step = await $source.next(); if ($step.done) { break; } var item = $step.value; body }
    // The source is evaluated once, before the first item; continue fetches the next item, break leaves.
    private List<StatementSyntax> NormalizeForAwait(ForStatementSyntax loop)
    {
        TextSpan span = loop.Collection.Span;
        List<StatementSyntax> before = [];
        ExpressionSyntax source = Linearize(loop.Collection, before);
        string sourceName = _freshName("source");
        string step = _freshName("step");
        before.Add(new LoweredTypedDeclarationSyntax(Identifier(sourceName, span), source, source));
        ExpressionSyntax next = new AwaitExpressionSyntax(
            loop.AwaitKeyword!,
            new CallExpressionSyntax(
                new MemberAccessExpressionSyntax(Name(sourceName, span), Token(SyntaxKind.DotToken, ".", span),
                    Identifier("next", span)),
                Token(SyntaxKind.OpenParenthesisToken, "(", span),
                [],
                Token(SyntaxKind.CloseParenthesisToken, ")", span)));
        StatementSyntax done = new IfStatementSyntax(
            Token(SyntaxKind.IfKeyword, "if", span),
            new MemberAccessExpressionSyntax(Name(step, span), Token(SyntaxKind.DotToken, ".", span),
                Identifier("done", span)),
            Block([new BreakStatementSyntax(Token(SyntaxKind.BreakKeyword, "break", span))], span),
            null,
            null);
        StatementSyntax item = new VariableDeclarationSyntax(
            Token(SyntaxKind.VarKeyword, "var", loop.Identifier.Span),
            loop.Identifier,
            null,
            null,
            Token(SyntaxKind.EqualsToken, "=", loop.Identifier.Span),
            new MemberAccessExpressionSyntax(Name(step, loop.Identifier.Span),
                Token(SyntaxKind.DotToken, ".", loop.Identifier.Span), Identifier("value", loop.Identifier.Span)));
        before.Add(new WhileStatementSyntax(
            loop.ForKeyword,
            new LiteralExpressionSyntax(Token(SyntaxKind.TrueKeyword, "true", span, true)),
            Block([Var(step, next, loop.AwaitKeyword!.Span), done, item, .. loop.Body.Statements], loop.Body.Span)));
        return before;
    }

    /// <summary>
    /// Moves every await of <paramref name="expression"/> into <paramref name="before"/>, keeping Froglet's left to
    /// right evaluation order: an operand evaluated before an await is saved first, so what the awaited code does
    /// cannot change it. Returns what is left to evaluate once every await has produced its value.
    /// </summary>
    private ExpressionSyntax Linearize(ExpressionSyntax expression, List<StatementSyntax> before)
    {
        if (!ContainsAwait(expression))
            return expression;

        switch (expression)
        {
            case AwaitExpressionSyntax awaitExpression:
            {
                ExpressionSyntax future = Linearize(awaitExpression.Operand, before);
                string value = _freshName("v");
                before.Add(new AwaitBindingStatementSyntax(value, future, awaitExpression.AwaitKeyword.Span));
                return Name(value, awaitExpression.Span);
            }
            case ParenthesizedExpressionSyntax parenthesized:
                return new ParenthesizedExpressionSyntax(parenthesized.OpenParenthesisToken,
                    Linearize(parenthesized.Expression, before), parenthesized.CloseParenthesisToken);
            case UnaryExpressionSyntax unary:
                return new UnaryExpressionSyntax(unary.OperatorToken, Linearize(unary.Operand, before));
            case BinaryExpressionSyntax binary when binary.OperatorToken.Kind is SyntaxKind.AmpersandAmpersandToken or
                SyntaxKind.PipePipeToken or SyntaxKind.QuestionQuestionToken && ContainsAwait(binary.Right):
                return LinearizeShortCircuit(binary, before);
            case BinaryExpressionSyntax binary:
                return new BinaryExpressionSyntax(
                    LinearizeSpilled(binary.Left, before, ContainsAwait(binary.Right)),
                    binary.OperatorToken,
                    Linearize(binary.Right, before));
            case IfExpressionSyntax conditional:
                return LinearizeConditional(conditional, before);
            case MatchExpressionSyntax match:
                return LinearizeMatch(match, before);
            case MemberAccessExpressionSyntax member:
                return new MemberAccessExpressionSyntax(Linearize(member.Receiver, before), member.DotToken,
                    member.NameToken);
            case IndexExpressionSyntax index:
                return new IndexExpressionSyntax(
                    LinearizeSpilled(index.Receiver, before, ContainsAwait(index.Index)),
                    index.OpenBracketToken,
                    Linearize(index.Index, before),
                    index.CloseBracketToken);
            case SliceExpressionSyntax slice:
            {
                ExpressionSyntax?[] parts = [slice.Start, slice.End, slice.Step];
                ExpressionSyntax receiver = LinearizeSpilled(slice.Receiver, before,
                    parts.Any(part => part is not null && ContainsAwait(part)));
                ExpressionSyntax? start = LinearizeOptional(slice.Start, before, [slice.End, slice.Step]);
                ExpressionSyntax? end = LinearizeOptional(slice.End, before, [slice.Step]);
                ExpressionSyntax? step = slice.Step is null ? null : Linearize(slice.Step, before);
                return new SliceExpressionSyntax(receiver, slice.OpenBracketToken, start, slice.FirstColonToken, end,
                    slice.SecondColonToken, step, slice.CloseBracketToken);
            }
            case CallExpressionSyntax call:
                return LinearizeCall(call, before);
            case GenericConstructionExpressionSyntax construction:
                return new GenericConstructionExpressionSyntax(construction.Type,
                    construction.OpenParenthesisToken, LinearizeSequence(construction.Arguments, before),
                    construction.CloseParenthesisToken);
            case ListExpressionSyntax list:
                return new ListExpressionSyntax(list.OpenBracketToken, LinearizeSequence(list.Elements, before),
                    list.CloseBracketToken);
            case MapExpressionSyntax map:
            {
                List<ExpressionSyntax> flat = map.Entries.SelectMany(entry => new[] { entry.Key, entry.Value })
                    .ToList();
                List<ExpressionSyntax> linear = LinearizeSequence(flat, before);
                MapEntrySyntax[] entries = map.Entries.Select((entry, position) =>
                    new MapEntrySyntax(linear[position * 2], entry.ColonToken, linear[position * 2 + 1])).ToArray();
                return new MapExpressionSyntax(map.OpenBraceToken, entries, map.CloseBraceToken);
            }
            case InterpolatedStringExpressionSyntax interpolated:
            {
                List<ExpressionSyntax> values = interpolated.Parts
                    .OfType<InterpolatedStringExpressionPartSyntax>()
                    .Select(part => part.Expression)
                    .ToList();
                List<ExpressionSyntax> linear = LinearizeSequence(values, before);
                int next = 0;
                InterpolatedStringPartSyntax[] parts = interpolated.Parts.Select(part =>
                    part is InterpolatedStringExpressionPartSyntax expressionPart
                        ? new InterpolatedStringExpressionPartSyntax(linear[next++], expressionPart.Span)
                        : part).ToArray();
                return new InterpolatedStringExpressionSyntax(interpolated.InterpolatedStringToken, parts);
            }
            case RecordWithExpressionSyntax withExpression:
            {
                ExpressionSyntax receiver = LinearizeSpilled(withExpression.Receiver, before,
                    withExpression.Updates.Any(ContainsAwait));
                List<ExpressionSyntax> values = LinearizeSequence(
                    withExpression.Updates.Select(update => update.Expression).ToList(), before);
                NamedArgumentSyntax[] updates = withExpression.Updates.Select((update, position) =>
                    new NamedArgumentSyntax(update.NameToken, update.ColonToken, values[position])).ToArray();
                return new RecordWithExpressionSyntax(receiver, withExpression.WithKeyword, withExpression.OpenBrace,
                    updates, withExpression.CloseBrace);
            }
            case NamedArgumentSyntax named:
                return new NamedArgumentSyntax(named.NameToken, named.ColonToken, Linearize(named.Expression, before));
            case AssignmentExpressionSyntax assignment:
                return LinearizeAssignment(assignment, before);
            case MemberAssignmentExpressionSyntax assignment:
                return LinearizeMemberAssignment(assignment, before);
            case IndexAssignmentExpressionSyntax assignment:
                return LinearizeIndexAssignment(assignment, before);
            case IsExpressionSyntax isExpression:
                return new IsExpressionSyntax(Linearize(isExpression.Expression, before), isExpression.IsKeyword,
                    isExpression.Type, isExpression.BindingIdentifier);
            case CastExpressionSyntax cast:
                return new CastExpressionSyntax(Linearize(cast.Expression, before), cast.AsKeyword,
                    cast.QuestionToken, cast.Type);
            case ThrowExpressionSyntax throwExpression:
                return new ThrowExpressionSyntax(throwExpression.ThrowKeyword,
                    Linearize(throwExpression.Expression, before));
            case ResultPropagationExpressionSyntax propagation:
                return new ResultPropagationExpressionSyntax(Linearize(propagation.Expression, before),
                    propagation.QuestionToken);
            case ReferenceExpressionSyntax reference:
                return new ReferenceExpressionSyntax(reference.RefKeyword, Linearize(reference.Target, before));
            case MoveExpressionSyntax move:
                return move;
            default:
                // A trailing child block, or anything else whose statements the lowering cannot split: the
                // compiler reports the await it finds there.
                return expression;
        }
    }

    // Saves an operand that is evaluated before a later await, unless it is a constant or a lowering temporary.
    private ExpressionSyntax LinearizeSpilled(ExpressionSyntax expression, List<StatementSyntax> before, bool laterAwaits)
    {
        ExpressionSyntax residual = Linearize(expression, before);
        if (!laterAwaits || residual is LiteralExpressionSyntax ||
            residual is NameExpressionSyntax { IdentifierToken.Text: ['$', ..] })
        {
            return residual;
        }

        string temporary = _freshName("t");
        before.Add(new LoweredTypedDeclarationSyntax(Identifier(temporary, residual.Span), residual, residual));
        return Name(temporary, residual.Span);
    }

    private ExpressionSyntax? LinearizeOptional(
        ExpressionSyntax? expression,
        List<StatementSyntax> before,
        IReadOnlyList<ExpressionSyntax?> later) =>
        expression is null
            ? null
            : LinearizeSpilled(expression, before, later.Any(part => part is not null && ContainsAwait(part)));

    private List<ExpressionSyntax> LinearizeSequence(IReadOnlyList<ExpressionSyntax> items, List<StatementSyntax> before)
    {
        List<ExpressionSyntax> output = [];
        for (int index = 0; index < items.Count; index++)
        {
            bool laterAwaits = items.Skip(index + 1).Any(ContainsAwait);
            output.Add(items[index] switch
            {
                NamedArgumentSyntax named => new NamedArgumentSyntax(named.NameToken, named.ColonToken,
                    LinearizeSpilled(named.Expression, before, laterAwaits)),
                ReferenceExpressionSyntax reference => reference,
                MoveExpressionSyntax move => move,
                ChildBlockSyntax childBlock => childBlock,
                ExpressionSyntax item => LinearizeSpilled(item, before, laterAwaits)
            });
        }

        return output;
    }

    // A receiver written as a name (a variable, a class, a module alias) stays a name: it is read where the call
    // happens, and a class or an alias could not be saved at all. Any other receiver is evaluated first and saved.
    private ExpressionSyntax LinearizeReceiver(ExpressionSyntax receiver, List<StatementSyntax> before, bool laterAwaits) =>
        receiver is NameExpressionSyntax or MemberAccessExpressionSyntax { Receiver: NameExpressionSyntax }
            ? Linearize(receiver, before)
            : LinearizeSpilled(receiver, before, laterAwaits);

    private CallExpressionSyntax LinearizeCall(CallExpressionSyntax call, List<StatementSyntax> before)
    {
        bool argumentsAwait = call.Arguments.Any(ContainsAwait);
        ExpressionSyntax target = call.Target switch
        {
            NameExpressionSyntax name => name,
            MemberAccessExpressionSyntax member => new MemberAccessExpressionSyntax(
                LinearizeReceiver(member.Receiver, before, argumentsAwait), member.DotToken, member.NameToken),
            ExpressionSyntax other => LinearizeSpilled(other, before, argumentsAwait)
        };
        return new CallExpressionSyntax(target, call.OpenParenthesisToken, LinearizeSequence(call.Arguments, before),
            call.CloseParenthesisToken);
    }

    // a && b, a || b, a ?? b, when b awaits: b must only be evaluated, and awaited, when a says so.
    private NameExpressionSyntax LinearizeShortCircuit(BinaryExpressionSyntax binary, List<StatementSyntax> before)
    {
        TextSpan span = binary.Span;
        ExpressionSyntax left = Linearize(binary.Left, before);
        string result = _freshName("t");
        switch (binary.OperatorToken.Kind)
        {
            case SyntaxKind.AmpersandAmpersandToken:
            {
                ExpressionSyntax truth = Binary(left, SyntaxKind.AmpersandAmpersandToken, "&&",
                    BoolLiteral(true, End(left)));
                before.Add(new LoweredTypedDeclarationSyntax(Identifier(result, span), truth, truth));
                before.Add(new IfStatementSyntax(Token(SyntaxKind.IfKeyword, "if", span), Name(result, span),
                    Block([Assign(result, Binary(binary.Right, SyntaxKind.AmpersandAmpersandToken, "&&",
                        BoolLiteral(true, End(binary.Right))), span)], span), null, null));
                break;
            }
            case SyntaxKind.PipePipeToken:
            {
                ExpressionSyntax truth = Binary(left, SyntaxKind.PipePipeToken, "||", BoolLiteral(false, End(left)));
                before.Add(new LoweredTypedDeclarationSyntax(Identifier(result, span), truth, truth));
                before.Add(new IfStatementSyntax(Token(SyntaxKind.IfKeyword, "if", span),
                    new UnaryExpressionSyntax(Token(SyntaxKind.BangToken, "!", span), Name(result, span)),
                    Block([Assign(result, Binary(binary.Right, SyntaxKind.PipePipeToken, "||",
                        BoolLiteral(false, End(binary.Right))), span)], span), null, null));
                break;
            }
            default:
                before.Add(new LoweredTypedDeclarationSyntax(Identifier(result, span), binary, left));
                before.Add(new IfStatementSyntax(Token(SyntaxKind.IfKeyword, "if", span),
                    Binary(Name(result, span), SyntaxKind.EqualsEqualsToken, "==", NullLiteral(span)),
                    Block([Assign(result, binary.Right, span)], span), null, null));
                break;
        }

        return Name(result, span);
    }

    // if (c) a else b, when a branch awaits: a temporary typed as the whole expression, assigned in an if.
    private ExpressionSyntax LinearizeConditional(IfExpressionSyntax conditional, List<StatementSyntax> before)
    {
        ExpressionSyntax condition = Linearize(conditional.Condition, before);
        if (!ContainsAwait(conditional.ThenExpression) && !ContainsAwait(conditional.ElseExpression))
        {
            return new IfExpressionSyntax(conditional.IfKeyword, conditional.OpenParenthesisToken, condition,
                conditional.CloseParenthesisToken, conditional.ThenExpression, conditional.ElseKeyword,
                conditional.ElseExpression);
        }

        TextSpan span = conditional.Span;
        string result = _freshName("t");
        before.Add(new LoweredTypedDeclarationSyntax(Identifier(result, span), conditional, null));
        before.Add(new IfStatementSyntax(conditional.IfKeyword, condition,
            Block([Assign(result, conditional.ThenExpression, span)], conditional.ThenExpression.Span),
            conditional.ElseKeyword,
            Block([Assign(result, conditional.ElseExpression, span)], conditional.ElseExpression.Span)));
        return Name(result, span);
    }

    private ExpressionSyntax LinearizeMatch(MatchExpressionSyntax match, List<StatementSyntax> before)
    {
        ExpressionSyntax subject = Linearize(match.Subject, before);
        if (!match.Arms.Any(arm => arm.Value is not null && ContainsAwait(arm.Value)))
        {
            return new MatchExpressionSyntax(match.Keyword, match.OpenParenthesis, subject, match.CloseParenthesis,
                match.OpenBrace, match.Arms, match.CloseBrace);
        }

        TextSpan span = match.Span;
        string result = _freshName("t");
        before.Add(new LoweredTypedDeclarationSyntax(Identifier(result, span), match, null));
        MatchArmSyntax[] arms = match.Arms.Select(arm => new MatchArmSyntax(arm.Pattern, arm.Wildcard, arm.Arrow,
            null, Block([Assign(result, arm.Value!, arm.Value!.Span)], arm.Span), arm.VariantPattern)).ToArray();
        before.Add(new MatchStatementSyntax(match.Keyword, match.OpenParenthesis, subject, match.CloseParenthesis,
            match.OpenBrace, arms, match.CloseBrace));
        return Name(result, span);
    }

    private AssignmentExpressionSyntax LinearizeAssignment(AssignmentExpressionSyntax assignment, List<StatementSyntax> before)
    {
        if (assignment.OperatorToken.Kind == SyntaxKind.EqualsToken)
        {
            return new AssignmentExpressionSyntax(assignment.IdentifierToken, assignment.OperatorToken,
                Linearize(assignment.Expression, before));
        }

        // x op= e reads x before e: x = x op e, with that read saved when e awaits.
        ExpressionSyntax current = new NameExpressionSyntax(assignment.IdentifierToken);
        ExpressionSyntax combined = Linearize(Compound(current, assignment.OperatorToken, assignment.Expression),
            before);
        return new AssignmentExpressionSyntax(assignment.IdentifierToken,
            Token(SyntaxKind.EqualsToken, "=", assignment.OperatorToken.Span), combined);
    }

    private MemberAssignmentExpressionSyntax LinearizeMemberAssignment(
        MemberAssignmentExpressionSyntax assignment,
        List<StatementSyntax> before)
    {
        MemberAccessExpressionSyntax target = assignment.Target;
        ExpressionSyntax receiver = LinearizeReceiver(target.Receiver, before, true);
        MemberAccessExpressionSyntax savedTarget = new(receiver, target.DotToken, target.NameToken);
        if (assignment.OperatorToken.Kind == SyntaxKind.QuestionQuestionEqualsToken &&
            !ContainsAwait(assignment.Expression))
        {
            return new MemberAssignmentExpressionSyntax(savedTarget, assignment.OperatorToken,
                Linearize(assignment.Expression, before));
        }
        ExpressionSyntax value = assignment.OperatorToken.Kind == SyntaxKind.EqualsToken
            ? Linearize(assignment.Expression, before)
            : Linearize(Compound(savedTarget, assignment.OperatorToken, assignment.Expression), before);
        return new MemberAssignmentExpressionSyntax(savedTarget,
            Token(SyntaxKind.EqualsToken, "=", assignment.OperatorToken.Span), value);
    }

    private IndexAssignmentExpressionSyntax LinearizeIndexAssignment(
        IndexAssignmentExpressionSyntax assignment,
        List<StatementSyntax> before)
    {
        IndexExpressionSyntax target = assignment.Target;
        ExpressionSyntax receiver = LinearizeSpilled(target.Receiver, before, true);
        ExpressionSyntax index = LinearizeSpilled(target.Index, before, true);
        IndexExpressionSyntax savedTarget = new(receiver, target.OpenBracketToken, index, target.CloseBracketToken);
        if (assignment.OperatorToken.Kind == SyntaxKind.QuestionQuestionEqualsToken &&
            !ContainsAwait(assignment.Expression))
        {
            return new IndexAssignmentExpressionSyntax(savedTarget, assignment.OperatorToken,
                Linearize(assignment.Expression, before));
        }
        ExpressionSyntax value = assignment.OperatorToken.Kind == SyntaxKind.EqualsToken
            ? Linearize(assignment.Expression, before)
            : Linearize(Compound(savedTarget, assignment.OperatorToken, assignment.Expression), before);
        return new IndexAssignmentExpressionSyntax(savedTarget,
            Token(SyntaxKind.EqualsToken, "=", assignment.OperatorToken.Span), value);
    }

    // x += e as x + e, x ??= e as x ?? e: the read of x first, then e.
    private static BinaryExpressionSyntax Compound(ExpressionSyntax current, SyntaxToken compound, ExpressionSyntax value)
    {
        (SyntaxKind kind, string text) = compound.Kind switch
        {
            SyntaxKind.PlusEqualsToken => (SyntaxKind.PlusToken, "+"),
            SyntaxKind.MinusEqualsToken => (SyntaxKind.MinusToken, "-"),
            SyntaxKind.StarEqualsToken => (SyntaxKind.StarToken, "*"),
            SyntaxKind.SlashEqualsToken => (SyntaxKind.SlashToken, "/"),
            SyntaxKind.PercentEqualsToken => (SyntaxKind.PercentToken, "%"),
            _ => (SyntaxKind.QuestionQuestionToken, "??")
        };
        return new BinaryExpressionSyntax(current, Token(kind, text, compound.Span), value);
    }

    // ------------------------------------------------------------------------------------------------------------
    // In-place rewriting of code that neither suspends nor jumps out through a cleanup
    // ------------------------------------------------------------------------------------------------------------

    /// <summary>How deep the rewriting is inside loops and catch blocks that stay native.</summary>
    private readonly record struct JumpState(int NativeLoops = 0, int NativeCatches = 0)
    {
        public JumpState InLoop => this with { NativeLoops = NativeLoops + 1 };

        public JumpState InCatch => this with { NativeCatches = NativeCatches + 1 };
    }

    private StatementSyntax RewriteStatement(StatementSyntax statement, Context context, JumpState state)
    {
        switch (statement)
        {
            case ReturnStatementSyntax returnStatement:
            {
                if (_isEventHandler && returnStatement.Expression is not null)
                {
                    _report("FLET1266", "An event handler cannot return a value.",
                        returnStatement.Expression.Span);
                }
                ExpressionSyntax? value = returnStatement.Expression is null || _isEventHandler
                    ? null
                    : RewriteExpression(returnStatement.Expression, context, state);
                return Block(context.Return(context, value, returnStatement.Span), returnStatement.Span);
            }
            case BreakStatementSyntax breakStatement when state.NativeLoops == 0 && context.Break is not null:
                return Block(context.Break(context, breakStatement.Span), breakStatement.Span);
            case ContinueStatementSyntax continueStatement when state.NativeLoops == 0 && context.Continue is not null:
                return Block(context.Continue(context, continueStatement.Span), continueStatement.Span);
            case ThrowStatementSyntax { Expression: null } rethrow when state.NativeCatches == 0 &&
                                                                       context.CaughtError is not null:
                return new ThrowStatementSyntax(rethrow.ThrowKeyword, Name(context.CaughtError, rethrow.Span));
            case ThrowStatementSyntax { Expression: { } error } throwStatement:
                return new ThrowStatementSyntax(throwStatement.ThrowKeyword, RewriteExpression(error, context, state));
            case BlockStatementSyntax block:
                return new BlockStatementSyntax(block.OpenBraceToken,
                    block.Statements.Select(inner => RewriteStatement(inner, context, state)).ToArray(),
                    block.CloseBraceToken);
            case ExpressionStatementSyntax expression:
                return new ExpressionStatementSyntax(RewriteExpression(expression.Expression, context, state));
            case VariableDeclarationSyntax { Initializer: { } initializer } variable:
                return new VariableDeclarationSyntax(variable.Keyword, variable.Identifier, variable.ColonToken,
                    variable.Type, variable.EqualsToken, RewriteExpression(initializer, context, state),
                    variable.RefKeyword, variable.PrivateKeyword, variable.ReadonlyKeyword, variable.StaticKeyword);
            case IfStatementSyntax conditional:
                return new IfStatementSyntax(conditional.IfKeyword,
                    RewriteExpression(conditional.Condition, context, state),
                    (BlockStatementSyntax)RewriteStatement(conditional.ThenStatement, context, state),
                    conditional.ElseKeyword,
                    conditional.ElseStatement is null ? null : RewriteStatement(conditional.ElseStatement, context, state));
            case WhileStatementSyntax loop:
                return new WhileStatementSyntax(loop.WhileKeyword, RewriteExpression(loop.Condition, context, state),
                    (BlockStatementSyntax)RewriteStatement(loop.Body, context, state.InLoop));
            case ForStatementSyntax loop:
                return new ForStatementSyntax(loop.ForKeyword, loop.OpenParenthesisToken, loop.Identifier,
                    loop.InKeyword, RewriteExpression(loop.Collection, context, state), loop.CloseParenthesisToken,
                    (BlockStatementSyntax)RewriteStatement(loop.Body, context, state.InLoop), loop.AwaitKeyword,
                    loop.CommaTokens, loop.AdditionalIdentifiers);
            case TryStatementSyntax tryStatement:
                return new TryStatementSyntax(tryStatement.TryKeyword,
                    (BlockStatementSyntax)RewriteStatement(tryStatement.TryBody, context, state),
                    tryStatement.CatchClauses.Select(clause => new CatchClauseSyntax(clause.CatchKeyword,
                        clause.OpenParenthesisToken, clause.ErrorParameter, clause.CloseParenthesisToken,
                        (BlockStatementSyntax)RewriteStatement(clause.Body, context, state.InCatch))).ToArray(),
                    tryStatement.FinallyClause is null
                        ? null
                        : new FinallyClauseSyntax(tryStatement.FinallyClause.FinallyKeyword,
                            (BlockStatementSyntax)RewriteStatement(tryStatement.FinallyClause.Body, context, state)));
            case UsingStatementSyntax usingStatement:
                return new UsingStatementSyntax(usingStatement.UsingKeyword,
                    (VariableDeclarationSyntax)RewriteStatement(usingStatement.Declaration, context, state),
                    (BlockStatementSyntax)RewriteStatement(usingStatement.Body, context, state));
            case DeferStatementSyntax defer:
                return new DeferStatementSyntax(defer.DeferKeyword, RewriteExpression(defer.Expression, context, state));
            case MatchStatementSyntax match:
                return new MatchStatementSyntax(match.Keyword, match.OpenParenthesis,
                    RewriteExpression(match.Subject, context, state), match.CloseParenthesis, match.OpenBrace,
                    match.Arms.Select(arm => RewriteArm(arm, context, state)).ToArray(), match.CloseBrace);
            case EmitStatementSyntax emit:
                return new EmitStatementSyntax(emit.EmitKeyword, emit.PathSegments, emit.OpenParenthesisToken,
                    emit.Arguments.Select(argument => RewriteExpression(argument, context, state)).ToArray(),
                    emit.CloseParenthesisToken);
            default:
                // Local functions and classes are other functions: their own returns are theirs.
                return statement;
        }
    }

    private MatchArmSyntax RewriteArm(MatchArmSyntax arm, Context context, JumpState state) => new(
        arm.Pattern,
        arm.Wildcard,
        arm.Arrow,
        arm.Value is null ? null : RewriteExpression(arm.Value, context, state),
        arm.Body is null ? null : (BlockStatementSyntax)RewriteStatement(arm.Body, context, state),
        arm.VariantPattern);

    private ExpressionSyntax RewriteExpression(ExpressionSyntax expression, Context context, JumpState state)
    {
        if (!ContainsPropagation(expression))
            return expression;

        ExpressionSyntax Inner(ExpressionSyntax inner) => RewriteExpression(inner, context, state);
        ExpressionSyntax? Optional(ExpressionSyntax? inner) => inner is null ? null : Inner(inner);

        return expression switch
        {
            ResultPropagationExpressionSyntax propagation => LowerPropagation(propagation, Inner(propagation.Expression),
                context),
            ParenthesizedExpressionSyntax parenthesized => new ParenthesizedExpressionSyntax(
                parenthesized.OpenParenthesisToken, Inner(parenthesized.Expression),
                parenthesized.CloseParenthesisToken),
            UnaryExpressionSyntax unary => new UnaryExpressionSyntax(unary.OperatorToken, Inner(unary.Operand)),
            BinaryExpressionSyntax binary => new BinaryExpressionSyntax(Inner(binary.Left), binary.OperatorToken,
                Inner(binary.Right)),
            IfExpressionSyntax conditional => new IfExpressionSyntax(conditional.IfKeyword,
                conditional.OpenParenthesisToken, Inner(conditional.Condition), conditional.CloseParenthesisToken,
                Inner(conditional.ThenExpression), conditional.ElseKeyword, Inner(conditional.ElseExpression)),
            MatchExpressionSyntax match => new MatchExpressionSyntax(match.Keyword, match.OpenParenthesis,
                Inner(match.Subject), match.CloseParenthesis, match.OpenBrace,
                match.Arms.Select(arm => RewriteArm(arm, context, state)).ToArray(), match.CloseBrace),
            MemberAccessExpressionSyntax member => new MemberAccessExpressionSyntax(Inner(member.Receiver),
                member.DotToken, member.NameToken),
            IndexExpressionSyntax index => new IndexExpressionSyntax(Inner(index.Receiver), index.OpenBracketToken,
                Inner(index.Index), index.CloseBracketToken),
            SliceExpressionSyntax slice => new SliceExpressionSyntax(Inner(slice.Receiver), slice.OpenBracketToken,
                Optional(slice.Start), slice.FirstColonToken, Optional(slice.End), slice.SecondColonToken,
                Optional(slice.Step), slice.CloseBracketToken),
            CallExpressionSyntax call => new CallExpressionSyntax(Inner(call.Target), call.OpenParenthesisToken,
                call.Arguments.Select(Inner).ToArray(), call.CloseParenthesisToken),
            GenericConstructionExpressionSyntax construction => new GenericConstructionExpressionSyntax(
                construction.Type, construction.OpenParenthesisToken, construction.Arguments.Select(Inner).ToArray(),
                construction.CloseParenthesisToken),
            ListExpressionSyntax list => new ListExpressionSyntax(list.OpenBracketToken,
                list.Elements.Select(Inner).ToArray(), list.CloseBracketToken),
            MapExpressionSyntax map => new MapExpressionSyntax(map.OpenBraceToken,
                map.Entries.Select(entry => new MapEntrySyntax(Inner(entry.Key), entry.ColonToken,
                    Inner(entry.Value))).ToArray(), map.CloseBraceToken),
            InterpolatedStringExpressionSyntax interpolated => new InterpolatedStringExpressionSyntax(
                interpolated.InterpolatedStringToken,
                interpolated.Parts.Select(part => part is InterpolatedStringExpressionPartSyntax expressionPart
                    ? new InterpolatedStringExpressionPartSyntax(Inner(expressionPart.Expression), expressionPart.Span)
                    : part).ToArray()),
            RecordWithExpressionSyntax withExpression => new RecordWithExpressionSyntax(
                Inner(withExpression.Receiver), withExpression.WithKeyword, withExpression.OpenBrace,
                withExpression.Updates.Select(update => new NamedArgumentSyntax(update.NameToken, update.ColonToken,
                    Inner(update.Expression))).ToArray(), withExpression.CloseBrace),
            NamedArgumentSyntax named => new NamedArgumentSyntax(named.NameToken, named.ColonToken,
                Inner(named.Expression)),
            AssignmentExpressionSyntax assignment => new AssignmentExpressionSyntax(assignment.IdentifierToken,
                assignment.OperatorToken, Inner(assignment.Expression)),
            MemberAssignmentExpressionSyntax assignment => new MemberAssignmentExpressionSyntax(
                (MemberAccessExpressionSyntax)Inner(assignment.Target), assignment.OperatorToken,
                Inner(assignment.Expression)),
            IndexAssignmentExpressionSyntax assignment => new IndexAssignmentExpressionSyntax(
                (IndexExpressionSyntax)Inner(assignment.Target), assignment.OperatorToken,
                Inner(assignment.Expression)),
            IsExpressionSyntax isExpression => new IsExpressionSyntax(Inner(isExpression.Expression),
                isExpression.IsKeyword, isExpression.Type, isExpression.BindingIdentifier),
            CastExpressionSyntax cast => new CastExpressionSyntax(Inner(cast.Expression), cast.AsKeyword,
                cast.QuestionToken, cast.Type),
            ThrowExpressionSyntax throwExpression => new ThrowExpressionSyntax(throwExpression.ThrowKeyword,
                Inner(throwExpression.Expression)),
            ReferenceExpressionSyntax reference => new ReferenceExpressionSyntax(reference.RefKeyword,
                Inner(reference.Target)),
            MoveExpressionSyntax move => new MoveExpressionSyntax(move.MoveKeyword, Inner(move.Target)),
            LoweredRangeValueExpressionSyntax rangeValue => new LoweredRangeValueExpressionSyntax(
                Optional(rangeValue.Value), rangeValue.Role, rangeValue.Span),
            _ => expression
        };
    }

    private static bool ContainsPropagation(SyntaxNode node) =>
        node is ResultPropagationExpressionSyntax ||
        node is not (AnonymousFunctionExpressionSyntax or FunctionDeclarationSyntax) &&
        node.GetChildren().Any(ContainsPropagation);

    // `x?` in an async function: an Err completes the function's Future with that Err and leaves.
    private LoweredPropagationExpressionSyntax LowerPropagation(
        ResultPropagationExpressionSyntax propagation,
        ExpressionSyntax operand,
        Context context)
    {
        string error = _freshName("propagated");
        TextSpan span = propagation.QuestionToken.Span;
        BlockStatementSyntax onError = Block(context.Return(context, Name(error, span), span), span);
        return new LoweredPropagationExpressionSyntax(operand, propagation.QuestionToken, error, onError,
            _declaredReturnType);
    }

    // ------------------------------------------------------------------------------------------------------------
    // Syntax builders. Every token is anchored at the source position of the construct it stands for, so a
    // diagnostic raised against lowered code points back at what the user wrote.
    // ------------------------------------------------------------------------------------------------------------

    private StatementSyntax Exit(Context context, TextSpan span) => context.Segment == Segment.Root
        ? new LoweredRootReturnStatementSyntax(_futureName, span)
        : new ReturnStatementSyntax(ReturnKeyword(span), null);

    // The `return` an exit adds is no text of the source: it takes none, so its span stays within the construct it
    // stands for. Six characters at a closing brace ran past the end of the source when the brace was nearly its last
    // character (std.streams with LF line endings), and the bytecode file then refused the span (FLET6001).
    private static SyntaxToken ReturnKeyword(TextSpan span) => Token(SyntaxKind.ReturnKeyword, string.Empty, span);

    // try { statements } catch ($x) { send $x where this segment's errors go }
    private TryStatementSyntax Wrap(IReadOnlyList<StatementSyntax> statements, Context context, TextSpan span)
    {
        string caught = _freshName("x");
        return new TryStatementSyntax(
            Token(SyntaxKind.TryKeyword, "try", span),
            Block(statements, span),
            [
                new CatchClauseSyntax(
                    Token(SyntaxKind.CatchKeyword, "catch", span),
                    Token(SyntaxKind.OpenParenthesisToken, "(", span),
                    Parameter(caught, null, span),
                    Token(SyntaxKind.CloseParenthesisToken, ")", span),
                    Block(context.Throw(context, Name(caught, span), span), span))
            ],
            null);
    }

    // A zero-width position right after a node, for a token written after it.
    private static TextSpan End(SyntaxNode node) => new(node.Span.End, 0);

    private static SyntaxToken Token(SyntaxKind kind, string text, TextSpan span, object? value = null) =>
        new(kind, span.Start, text, value);

    private static SyntaxToken Identifier(string text, TextSpan span) =>
        new(SyntaxKind.IdentifierToken, span.Start, text);

    private static NameExpressionSyntax Name(string text, TextSpan span) => new(Identifier(text, span));

    private static LiteralExpressionSyntax IntLiteral(long value, TextSpan span) =>
        new(Token(SyntaxKind.NumberToken, value.ToString(System.Globalization.CultureInfo.InvariantCulture), span,
            value));

    private static LiteralExpressionSyntax BoolLiteral(bool value, TextSpan span) =>
        new(Token(value ? SyntaxKind.TrueKeyword : SyntaxKind.FalseKeyword, value ? "true" : "false", span, value));

    private static LiteralExpressionSyntax NullLiteral(TextSpan span) =>
        new(Token(SyntaxKind.NullKeyword, "null", span));

    private static BinaryExpressionSyntax Binary(
        ExpressionSyntax left,
        SyntaxKind kind,
        string text,
        ExpressionSyntax right) =>
        new(left, Token(kind, text, End(left)), right);

    private static BlockStatementSyntax Block(IReadOnlyList<StatementSyntax> statements, TextSpan span) => new(
        Token(SyntaxKind.OpenBraceToken, "{", span),
        statements,
        Token(SyntaxKind.CloseBraceToken, "}", new TextSpan(span.End, 0)));

    private static ExpressionStatementSyntax CallStatement(ExpressionSyntax target, TextSpan span,
        params ExpressionSyntax[] arguments) =>
        new(new CallExpressionSyntax(target, Token(SyntaxKind.OpenParenthesisToken, "(", span), arguments,
            Token(SyntaxKind.CloseParenthesisToken, ")", span)));

    private static ExpressionStatementSyntax Assign(string name, ExpressionSyntax value, TextSpan span) =>
        new(new AssignmentExpressionSyntax(Identifier(name, span), Token(SyntaxKind.EqualsToken, "=", span), value));

    private static VariableDeclarationSyntax Var(string name, ExpressionSyntax value, TextSpan span) =>
        new(Token(SyntaxKind.VarKeyword, "var", span), Identifier(name, span), null, null,
            Token(SyntaxKind.EqualsToken, "=", span), value);

    private static VariableDeclarationSyntax Const(string name, ExpressionSyntax value, TextSpan span) =>
        new(Token(SyntaxKind.ConstKeyword, "const", span), Identifier(name, span), null, null,
            Token(SyntaxKind.EqualsToken, "=", span), value);

    private static ParameterSyntax Parameter(string name, TypeReferenceSyntax? type, TextSpan span) =>
        type is null
            ? new ParameterSyntax(Identifier(name, span))
            : new ParameterSyntax(Identifier(name, span), Token(SyntaxKind.ColonToken, ":", span), type);

    private static AnonymousFunctionExpressionSyntax Lambda(
        IReadOnlyList<ParameterSyntax> parameters,
        IReadOnlyList<StatementSyntax> body,
        TextSpan span) => new(
        Token(SyntaxKind.FunKeyword, "fun", span),
        Token(SyntaxKind.OpenParenthesisToken, "(", span),
        parameters,
        Token(SyntaxKind.CloseParenthesisToken, ")", span),
        null,
        null,
        Block(body, span),
        null,
        null);

    private static FunctionDeclarationSyntax LocalFunction(
        string name,
        IReadOnlyList<ParameterSyntax> parameters,
        IReadOnlyList<StatementSyntax> body,
        TextSpan span) => new(
        null,
        null,
        null,
        Token(SyntaxKind.FunKeyword, "fun", span),
        Identifier(name, span),
        Token(SyntaxKind.OpenParenthesisToken, "(", span),
        parameters,
        Token(SyntaxKind.CloseParenthesisToken, ")", span),
        null,
        null,
        Block(body, span));
}

/// <summary>
/// The one form an <c>await</c> takes after normalization: <c>name = await future</c>, with
/// <see cref="Future"/> free of awaits. It never leaves the lowerer.
/// </summary>
internal sealed class AwaitBindingStatementSyntax(string name, ExpressionSyntax future, TextSpan awaitSpan)
    : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public string Name { get; } = name;
    public ExpressionSyntax Future { get; } = future;
    public TextSpan AwaitSpan { get; } = awaitSpan;
    public override TextSpan Span => AwaitSpan;
}
