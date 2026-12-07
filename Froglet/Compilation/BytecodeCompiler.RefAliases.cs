using Froglet.ProjectSystem;
using Froglet.Syntax;

namespace Froglet.Compilation;

/// <summary>
/// <c>FLET1241</c>: a <c>ref var</c> alias into a container must not be used after the container is resized or
/// replaced (LILYFRAME_PLAN.md, Part F1).
/// </summary>
/// <remarks>
/// <para>
/// <c>ref var first = items[0]; items.clear(); first = 5;</c> fails at run time on the VM, and after
/// <c>items.clear(); items.add(…)</c> it silently writes into the new element 0; a backend that keeps a pointer into
/// the list's storage would write freed memory. The rule refuses, inside one function, a change to a strict prefix of
/// the alias's target — calling a resizing member on the collection (<c>add</c>, <c>removeAt</c>, <c>pop</c>,
/// <c>clear</c>, <c>set</c>, <c>remove</c>, the Deque and PriorityQueue members), assigning the container or anything
/// on the way to the element, or passing it by <c>ref</c> to a call — when the alias is used again after that change
/// on some path. Writing the aliased element itself (<c>items[0] = 3</c>) changes nothing the alias depends on.
/// </para>
/// <para>
/// The pass is syntactic and runs once after compilation, over the modules that declared a ref alias. Its forward
/// data flow knows branches, loops (a change late in a loop body reaches a use early in the next iteration),
/// <c>break</c>, <c>continue</c>, <c>return</c>, <c>throw</c>, <c>try</c>/<c>catch</c>/<c>finally</c> and
/// <c>defer</c>, so the alias may be used freely before the change and the container changed freely after the alias's
/// last use. What it cannot see — a call that changes the container through another path (a global, a method of the
/// object that owns it, a closure) — the backends answer at run time, where an element reference is a (collection,
/// index) handle checked on each access.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    /// <summary>Runs the alias-lifetime rule over every module that declared a ref alias.</summary>
    private void AnalyzeReferenceAliasLifetimes()
    {
        if (_modulesWithReferenceAliases.Count == 0)
            return;

        ModuleState saved = _currentModule;
        foreach (SourceModule sourceModule in _sourceGraph.Modules)
        {
            if (!_modulesWithReferenceAliases.Contains(sourceModule))
                continue;
            SetCurrentModule(_modules[sourceModule]);
            foreach (SyntaxNode node in sourceModule.SyntaxTree.Root.DescendantsAndSelf())
            {
                (IReadOnlyList<ParameterSyntax>? parameters, BlockStatementSyntax? body) = node switch
                {
                    FunctionDeclarationSyntax function => (function.Parameters, function.Body),
                    ConstructorDeclarationSyntax constructor => (constructor.Parameters, constructor.Body),
                    EventDeclarationSyntax eventDeclaration => (eventDeclaration.Parameters, eventDeclaration.Body),
                    AnonymousFunctionExpressionSyntax anonymous => (anonymous.Parameters, anonymous.Body),
                    _ => (null, null)
                };
                if (parameters is not null && body is not null)
                    new RefAliasLifetimeWalker(this).AnalyzeBody(parameters, body);
            }
        }
        SetCurrentModule(saved);
    }

    /// <summary>One variable as the syntax pass sees it; identity is the instance.</summary>
    private sealed class RefBinding(string name)
    {
        public string Name { get; } = name;

        /// <summary>What a ref alias names, already resolved through earlier aliases.</summary>
        public RefPath? AliasTarget { get; init; }
    }

    private sealed class RefScope(RefScope? parent)
    {
        private readonly Dictionary<string, RefBinding> _names = new(StringComparer.Ordinal);

        public void Declare(RefBinding binding) => _names[binding.Name] = binding;

        public RefBinding? Lookup(string name)
        {
            for (RefScope? scope = this; scope is not null; scope = scope.Parent)
            {
                if (scope._names.TryGetValue(name, out RefBinding? binding))
                    return binding;
            }
            return null;
        }

        private RefScope? Parent { get; } = parent;
    }

    /// <summary>
    /// The state of one alias at a program point: whether the point is reachable and, if the alias no longer points
    /// at live storage, the change that invalidated it.
    /// </summary>
    private readonly record struct RefFlow(bool Reachable, SyntaxNode? Invalidator, string? Action)
    {
        public static RefFlow Valid => new(true, null, null);

        public static RefFlow Unreachable => new(false, null, null);

        public static RefFlow Join(RefFlow first, RefFlow second)
        {
            if (!first.Reachable)
                return second;
            if (!second.Reachable)
                return first;
            return first.Invalidator is not null ? first : second;
        }
    }

    private enum RefMutation
    {
        Assign,
        Rebind,
        Resize
    }

    /// <summary>
    /// Walks one function body keeping lexical scopes, and starts a <see cref="RefAliasFlow"/> at every ref alias
    /// whose target goes through a field or an index.
    /// </summary>
    private sealed class RefAliasLifetimeWalker(BytecodeCompiler compiler)
    {
        private readonly Dictionary<string, RefBinding> _free = new(StringComparer.Ordinal);

        public BytecodeCompiler Compiler => compiler;

        public void AnalyzeBody(IReadOnlyList<ParameterSyntax> parameters, BlockStatementSyntax body)
        {
            RefScope scope = new(null);
            foreach (ParameterSyntax parameter in parameters)
                scope.Declare(new RefBinding(parameter.Identifier.Text));
            Discover(body, scope);
        }

        public RefPath? Resolve(ExpressionSyntax expression, RefScope scope) =>
            compiler.ResolveReferencePath(expression, name => ResolveName(name.IdentifierToken.Text, scope));

        public RefPath ResolveName(string name, RefScope scope)
        {
            RefBinding binding = scope.Lookup(name) ?? Free(name);
            return binding.AliasTarget ?? new RefPath(binding, [], name);
        }

        private RefBinding Free(string name)
        {
            if (!_free.TryGetValue(name, out RefBinding? binding))
            {
                binding = new RefBinding(name);
                _free.Add(name, binding);
            }
            return binding;
        }

        private void DiscoverStatements(IReadOnlyList<StatementSyntax> statements, RefScope scope)
        {
            for (int index = 0; index < statements.Count; index++)
            {
                if (statements[index] is not VariableDeclarationSyntax variable)
                {
                    Discover(statements[index], scope);
                    continue;
                }

                RefBinding binding = Declare(variable, scope);
                if (binding.AliasTarget is { Selectors.Length: > 0 })
                    new RefAliasFlow(this, binding).Run(statements, index + 1, scope);
            }
        }

        private RefBinding Declare(VariableDeclarationSyntax variable, RefScope scope)
        {
            if (variable.Initializer is not null)
                Discover(variable.Initializer, scope);
            RefBinding binding = new(variable.Identifier.Text)
            {
                AliasTarget = variable is { IsReference: true, Initializer: { } initializer }
                    ? Resolve(initializer, scope)
                    : null
            };
            scope.Declare(binding);
            return binding;
        }

        private void Discover(SyntaxNode node, RefScope scope)
        {
            switch (node)
            {
                case BlockStatementSyntax block:
                    DiscoverStatements(block.Statements, new RefScope(scope));
                    return;
                case VariableDeclarationSyntax variable:
                    Declare(variable, scope);
                    return;
                case ForStatementSyntax loop:
                    Discover(loop.Collection, scope);
                    RefScope loopScope = new(scope);
                    loopScope.Declare(new RefBinding(loop.Identifier.Text));
                    if (loop.GetValueIdentifier() is { } loopValue)
                        loopScope.Declare(new RefBinding(loopValue.Text));
                    Discover(loop.Body, loopScope);
                    return;
                case UsingStatementSyntax usingStatement:
                    RefScope usingScope = new(scope);
                    Declare(usingStatement.Declaration, usingScope);
                    Discover(usingStatement.Body, usingScope);
                    return;
                case CatchClauseSyntax catchClause:
                    RefScope catchScope = new(scope);
                    catchScope.Declare(new RefBinding(catchClause.ErrorParameter.Identifier.Text));
                    Discover(catchClause.Body, catchScope);
                    return;
                case MatchArmSyntax arm:
                    RefScope armScope = ArmScope(arm, scope);
                    foreach (SyntaxNode child in arm.GetChildren())
                        Discover(child, armScope);
                    return;
                case FunctionDeclarationSyntax or ConstructorDeclarationSyntax or EventDeclarationSyntax
                    or AnonymousFunctionExpressionSyntax or ClassDeclarationSyntax:
                    // Analysed on their own: a closure cannot capture a ref alias (FLET1287).
                    return;
            }
            foreach (SyntaxNode child in node.GetChildren())
                Discover(child, scope);
        }

        public static RefScope ArmScope(MatchArmSyntax arm, RefScope scope)
        {
            RefScope armScope = new(scope);
            if (arm.VariantPattern is not null)
            {
                foreach (MatchBindingPatternSyntax binding in arm.VariantPattern.DescendantsAndSelf()
                             .OfType<MatchBindingPatternSyntax>())
                    armScope.Declare(new RefBinding(binding.Identifier.Text));
                foreach (TypePatternSyntax typed in arm.VariantPattern.DescendantsAndSelf()
                             .OfType<TypePatternSyntax>().Where(pattern => !pattern.Discards))
                    armScope.Declare(new RefBinding(typed.Identifier.Text));
            }
            return armScope;
        }
    }

    /// <summary>The forward data flow of one alias over the rest of the block that declares it.</summary>
    private sealed class RefAliasFlow(RefAliasLifetimeWalker walker, RefBinding alias)
    {
        private readonly RefPath _target = alias.AliasTarget!;
        private readonly List<(SyntaxNode Node, string Action)> _conflicts = [];
        private readonly Stack<LoopFrame> _loops = new();
        private readonly HashSet<SyntaxNode> _reported = new(ReferenceEqualityComparer.Instance);

        private sealed class LoopFrame
        {
            public RefFlow Breaks { get; set; } = RefFlow.Unreachable;

            public RefFlow Continues { get; set; } = RefFlow.Unreachable;
        }

        public void Run(IReadOnlyList<StatementSyntax> statements, int start, RefScope scope) =>
            Statements(statements, start, new RefScope(scope), RefFlow.Valid);

        private RefFlow Statements(IReadOnlyList<StatementSyntax> statements, int start, RefScope scope, RefFlow flow)
        {
            List<(DeferStatementSyntax Defer, RefFlow AtRegistration, int Mark)>? defers = null;
            for (int index = start; index < statements.Count; index++)
            {
                if (statements[index] is DeferStatementSyntax defer)
                {
                    (defers ??= []).Add((defer, flow, _conflicts.Count));
                    continue;
                }
                flow = Statement(statements[index], scope, flow);
            }
            if (defers is null)
                return flow;

            // A deferred action runs when the block exits, on every path, after whatever changed meanwhile.
            for (int index = defers.Count - 1; index >= 0; index--)
            {
                (DeferStatementSyntax defer, RefFlow atRegistration, int mark) = defers[index];
                if (!atRegistration.Reachable)
                    continue;
                RefFlow atExit = atRegistration.Invalidator is not null || _conflicts.Count <= mark
                    ? atRegistration
                    : new RefFlow(true, _conflicts[mark].Node, _conflicts[mark].Action);
                Expression(defer.Expression, scope, atExit);
            }
            return flow;
        }

        private RefFlow Statement(StatementSyntax statement, RefScope scope, RefFlow flow)
        {
            switch (statement)
            {
                case BlockStatementSyntax block:
                    return Statements(block.Statements, 0, new RefScope(scope), flow);
                case VariableDeclarationSyntax variable:
                    return Declaration(variable, scope, flow);
                case ExpressionStatementSyntax expression:
                    return Expression(expression.Expression, scope, flow);
                case IfStatementSyntax conditional:
                {
                    flow = Expression(conditional.Condition, scope, flow);
                    RefFlow whenTrue = Statement(conditional.ThenStatement, scope, flow);
                    RefFlow whenFalse = conditional.ElseStatement is null
                        ? flow
                        : Statement(conditional.ElseStatement, scope, flow);
                    return RefFlow.Join(whenTrue, whenFalse);
                }
                case WhileStatementSyntax loop:
                    return Loop(loop.Condition, loop.Body, null, scope, flow);
                case ForStatementSyntax loop:
                    return Loop(null, loop.Body, loop.Identifier.Text, scope, Expression(loop.Collection, scope, flow),
                        loop.GetValueIdentifier()?.Text);
                case ReturnStatementSyntax returnStatement:
                    if (returnStatement.Expression is not null)
                        Expression(returnStatement.Expression, scope, flow);
                    return RefFlow.Unreachable;
                case ThrowStatementSyntax throwStatement:
                    if (throwStatement.Expression is not null)
                        Expression(throwStatement.Expression, scope, flow);
                    return RefFlow.Unreachable;
                case BreakStatementSyntax:
                    if (_loops.Count > 0)
                        _loops.Peek().Breaks = RefFlow.Join(_loops.Peek().Breaks, flow);
                    return RefFlow.Unreachable;
                case ContinueStatementSyntax:
                    if (_loops.Count > 0)
                        _loops.Peek().Continues = RefFlow.Join(_loops.Peek().Continues, flow);
                    return RefFlow.Unreachable;
                case UsingStatementSyntax usingStatement:
                {
                    RefScope usingScope = new(scope);
                    flow = Declaration(usingStatement.Declaration, usingScope, flow);
                    return Statement(usingStatement.Body, usingScope, flow);
                }
                case TryStatementSyntax tryStatement:
                    return Try(tryStatement, scope, flow);
                case MatchStatementSyntax match:
                {
                    flow = Expression(match.Subject, scope, flow);
                    RefFlow result = flow;
                    foreach (MatchArmSyntax arm in match.Arms)
                        result = RefFlow.Join(result, Arm(arm, scope, flow));
                    return result;
                }
                case DeferStatementSyntax:
                case FunctionDeclarationSyntax or ClassDeclarationSyntax or EventDeclarationSyntax:
                    return flow;
                default:
                    return Children(statement, scope, flow);
            }
        }

        private RefFlow Declaration(VariableDeclarationSyntax variable, RefScope scope, RefFlow flow)
        {
            if (variable.Initializer is not null)
                flow = Expression(variable.Initializer, scope, flow);
            scope.Declare(new RefBinding(variable.Identifier.Text)
            {
                AliasTarget = variable is { IsReference: true, Initializer: { } initializer }
                    ? walker.Resolve(initializer, scope)
                    : null
            });
            return flow;
        }

        private RefFlow Loop(
            ExpressionSyntax? condition,
            BlockStatementSyntax body,
            string? loopVariable,
            RefScope scope,
            RefFlow flow,
            string? valueVariable = null)
        {
            RefFlow entry = flow;
            RefFlow exit = RefFlow.Unreachable;
            // The lattice has three heights, so the head state is stable after at most three passes.
            for (int pass = 0; pass < 3; pass++)
            {
                LoopFrame frame = new();
                _loops.Push(frame);
                RefFlow head = condition is null ? entry : Expression(condition, scope, entry);
                RefScope bodyScope = new(scope);
                if (loopVariable is not null)
                    bodyScope.Declare(new RefBinding(loopVariable));
                if (valueVariable is not null)
                    bodyScope.Declare(new RefBinding(valueVariable));
                RefFlow bodyExit = Statement(body, bodyScope, head);
                _loops.Pop();

                exit = RefFlow.Join(head, frame.Breaks);
                RefFlow next = RefFlow.Join(entry, RefFlow.Join(bodyExit, frame.Continues));
                if (next == entry)
                    break;
                entry = next;
            }
            return exit;
        }

        private RefFlow Try(TryStatementSyntax tryStatement, RefScope scope, RefFlow flow)
        {
            int mark = _conflicts.Count;
            RefFlow result = Statement(tryStatement.TryBody, scope, flow);

            // An exception can leave the try body after any of its changes.
            RefFlow thrown = !flow.Reachable || flow.Invalidator is not null || _conflicts.Count <= mark
                ? flow
                : new RefFlow(true, _conflicts[mark].Node, _conflicts[mark].Action);
            foreach (CatchClauseSyntax catchClause in tryStatement.CatchClauses)
            {
                RefScope catchScope = new(scope);
                catchScope.Declare(new RefBinding(catchClause.ErrorParameter.Identifier.Text));
                result = RefFlow.Join(result, Statement(catchClause.Body, catchScope, thrown));
            }
            if (tryStatement.FinallyClause is not { } finallyClause)
                return result;

            RefFlow finallyExit = Statement(finallyClause.Body, scope, RefFlow.Join(result, thrown));
            return result.Reachable && finallyExit.Reachable
                ? RefFlow.Join(finallyExit, result)
                : RefFlow.Unreachable;
        }

        private RefFlow Arm(MatchArmSyntax arm, RefScope scope, RefFlow flow)
        {
            RefScope armScope = RefAliasLifetimeWalker.ArmScope(arm, scope);
            if (arm.Pattern is not null)
                flow = Expression(arm.Pattern, armScope, flow);
            if (arm.Body is not null)
                return Statement(arm.Body, armScope, flow);
            return arm.Value is null ? flow : Expression(arm.Value, armScope, flow);
        }

        private RefFlow Expression(ExpressionSyntax expression, RefScope scope, RefFlow flow)
        {
            switch (expression)
            {
                case NameExpressionSyntax name:
                    if (IsAlias(name.IdentifierToken.Text, scope))
                        Use(name, flow);
                    return flow;
                case AssignmentExpressionSyntax assignment:
                {
                    bool throughAlias = IsAlias(assignment.IdentifierToken.Text, scope);
                    if (throughAlias && assignment.OperatorToken.Kind != SyntaxKind.EqualsToken)
                        Use(assignment, flow);
                    flow = Expression(assignment.Expression, scope, flow);
                    if (throughAlias)
                    {
                        Use(assignment, flow);
                        return flow;
                    }
                    return Mutate(RefMutation.Assign,
                        walker.ResolveName(assignment.IdentifierToken.Text, scope), assignment, flow);
                }
                case MemberAssignmentExpressionSyntax member:
                    flow = Expression(member.Target.Receiver, scope, flow);
                    flow = Expression(member.Expression, scope, flow);
                    return Mutate(RefMutation.Assign, walker.Resolve(member.Target, scope), member, flow);
                case IndexAssignmentExpressionSyntax index:
                    flow = Expression(index.Target.Receiver, scope, flow);
                    flow = Expression(index.Target.Index, scope, flow);
                    flow = Expression(index.Expression, scope, flow);
                    return Mutate(RefMutation.Assign, walker.Resolve(index.Target, scope), index, flow);
                case CallExpressionSyntax call:
                    return Call(call, scope, flow);
                case ReferenceExpressionSyntax reference:
                    return Expression(reference.Target, scope, flow);
                case AnonymousFunctionExpressionSyntax:
                    return flow;
                case ChildBlockSyntax childBlock:
                    return Statement(childBlock.Body, scope, flow);
                case IfExpressionSyntax conditional:
                    flow = Expression(conditional.Condition, scope, flow);
                    return RefFlow.Join(
                        Expression(conditional.ThenExpression, scope, flow),
                        Expression(conditional.ElseExpression, scope, flow));
                case MatchExpressionSyntax match:
                {
                    flow = Expression(match.Subject, scope, flow);
                    RefFlow result = match.Arms.Count == 0 ? flow : RefFlow.Unreachable;
                    foreach (MatchArmSyntax arm in match.Arms)
                        result = RefFlow.Join(result, Arm(arm, scope, flow));
                    return result;
                }
                case BinaryExpressionSyntax
                {
                    OperatorToken.Kind: SyntaxKind.AmpersandAmpersandToken or SyntaxKind.PipePipeToken
                    or SyntaxKind.QuestionQuestionToken
                } shortCircuit:
                    flow = Expression(shortCircuit.Left, scope, flow);
                    return RefFlow.Join(flow, Expression(shortCircuit.Right, scope, flow));
                case ThrowExpressionSyntax throwExpression:
                    Expression(throwExpression.Expression, scope, flow);
                    return RefFlow.Unreachable;
                default:
                    return Children(expression, scope, flow);
            }
        }

        private RefFlow Call(CallExpressionSyntax call, RefScope scope, RefFlow flow)
        {
            MemberAccessExpressionSyntax? member = call.Target as MemberAccessExpressionSyntax;
            flow = Expression(member?.Receiver ?? call.Target, scope, flow);

            List<(RefPath Path, SyntaxNode Node)>? rebinds = null;
            foreach (ExpressionSyntax argument in call.Arguments)
            {
                ExpressionSyntax value = UnwrapNamedArgument(argument);
                if (value is ReferenceExpressionSyntax reference)
                {
                    flow = Expression(reference.Target, scope, flow);
                    if (walker.Resolve(reference.Target, scope) is { } path)
                        (rebinds ??= []).Add((path, reference));
                }
                else
                {
                    flow = Expression(value, scope, flow);
                }
            }
            // The callee receives every reference at once and may assign any of them.
            foreach ((RefPath path, SyntaxNode node) in rebinds ?? [])
                flow = Mutate(RefMutation.Rebind, path, node, flow);

            if (member is not null && StructuralCollectionMembers.Contains(member.NameToken.Text))
                flow = Mutate(RefMutation.Resize, walker.Resolve(member.Receiver, scope), call, flow);
            return flow;
        }

        private RefFlow Children(SyntaxNode node, RefScope scope, RefFlow flow)
        {
            foreach (SyntaxNode child in node.GetChildren())
            {
                flow = child switch
                {
                    StatementSyntax statement => Statement(statement, scope, flow),
                    ExpressionSyntax expression => Expression(expression, scope, flow),
                    _ => Children(child, scope, flow)
                };
            }
            return flow;
        }

        private bool IsAlias(string name, RefScope scope) => ReferenceEquals(scope.Lookup(name), alias);

        private RefFlow Mutate(RefMutation mutation, RefPath? changed, SyntaxNode node, RefFlow flow)
        {
            if (!flow.Reachable || changed is null ||
                CompareReferencePaths(changed, _target, out _) != RefOverlap.FirstContainsSecond)
            {
                return flow;
            }
            if (mutation == RefMutation.Resize && _target.Selectors[changed.Selectors.Length] is not RefIndexSelector)
                return flow;

            string action = mutation switch
            {
                RefMutation.Resize => $"'{walker.Compiler.SourceTextOf(node)}' resizes '{changed.Display}'",
                RefMutation.Rebind => $"Passing '{walker.Compiler.SourceTextOf(node)}' lets the callee replace " +
                                      $"'{changed.Display}'",
                _ => $"This assignment replaces '{changed.Display}'"
            };
            _conflicts.Add((node, action));
            return flow.Invalidator is null ? flow with { Invalidator = node, Action = action } : flow;
        }

        private void Use(SyntaxNode use, RefFlow flow)
        {
            if (!flow.Reachable || flow.Invalidator is not { } invalidator || !_reported.Add(invalidator))
                return;

            BytecodeCompiler compiler = walker.Compiler;
            compiler.ReportReferenceSafety(
                "FLET1241",
                $"{flow.Action} while the ref alias '{alias.Name}' still points into it, and '{alias.Name}' is " +
                $"used again on line {compiler.LineOf(use)}.",
                invalidator.Span,
                "A ref alias names storage inside its container: once the container is resized or replaced, the " +
                $"alias would point at a stale element. Use '{alias.Name}' before the change, or declare the alias " +
                "again after it.",
                [$"'{alias.Name}' is a ref to '{_target.Display}'."]);
        }
    }
}
