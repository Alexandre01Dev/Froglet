using Froglet.Bytecode;
using Froglet.Compilation.Lowering;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

// The checks on workers that need the whole program compiled (FROGLET_SPEC.md §10.6, LILYFRAME_PLAN.md Part F2):
//   - what a spawned closure captures (FLET1982): only const locals holding shareable values;
//   - which statics a worker's code reaches (FLET1983): only const ones holding shareable values, since a worker has
//     statics of its own and sees none of its parent's mutable ones;
//   - the flow-sensitive rules of `move` (FLET1985, FLET1987, FLET1988, FLET1989): a value moves only from a local
//     the function holds the only reference to, and the variable is dead after the move until assigned again.
internal sealed partial class BytecodeCompiler
{
    /// <summary>Runs the checks on captures and statics once every function has been compiled.</summary>
    private void AnalyzeWorkerSpawnSites()
    {
        if (_workerSpawnSites.Count == 0)
            return;
        ModuleState saved = _currentModule;
        foreach (WorkerSpawnSite site in _workerSpawnSites)
        {
            SetCurrentModule(site.Module);
            CheckSpawnedCaptures(site);
        }
        SetCurrentModule(saved);
    }

    // A worker gets a copy of what its closure captures, at spawn time: a variable that can still change would
    // silently diverge, and a mutable value would be shared.
    private void CheckSpawnedCaptures(WorkerSpawnSite site)
    {
        foreach ((int index, VariableSymbol symbol) in site.Entry.CapturedSymbols.OrderBy(pair => pair.Key))
        {
            string name = site.Entry.CaptureNames.GetValueOrDefault(index, "a variable");
            if (!symbol.IsReadOnly)
            {
                Report("FLET1982",
                    $"The function given to {site.Given} captures '{name}', a variable the spawning code can still " +
                    $"change: the worker would run on a copy that silently diverges. Copy it into a const first " +
                    $"('const {name}Now = {name};'), or pass it as an argument.", site.Span);
                continue;
            }
            string type = symbol.TypeName ?? symbol.InferredTypeName ?? FletTypeFacts.Any;
            if (ClassifyCrossing(type, out string? reason) == CrossingKind.Refused)
            {
                Report("FLET1982",
                    $"The function given to {site.Given} captures '{name}', which is '{type}': {reason}. A worker " +
                    "shares nothing mutable with its parent; pass the value as an argument, with 'move' if the worker " +
                    "should own it.", site.Span);
            }
        }
    }

    /// <summary>
    /// The statics a worker's code reaches, checked on the finished module: from the entry, every function it can
    /// call or build (the same conservative reachability the runtime uses to copy statics), and every static those read,
    /// write or capture. A worker has its own statics: it may read a const holding a shareable value, which it gets a
    /// copy of, and nothing else.
    /// </summary>
    private void AnalyzeWorkerStatics(BytecodeModule module)
    {
        if (_workerSpawnSites.Count == 0)
            return;
        Dictionary<int, (string Name, bool IsConst, string? Type)> statics = DescribeStatics(module);
        FletLoweredModule lowered = FletLoweredModule.Create(module);
        ModuleState saved = _currentModule;
        foreach (WorkerSpawnSite site in _workerSpawnSites)
        {
            SetCurrentModule(site.Module);
            HashSet<int> reported = [];
            foreach (int functionId in lowered.CollectReachableFunctionIds(site.Entry.Id).Order())
            {
                FletFunction function = module.Functions[functionId];
                List<(int Slot, bool Writes)> touched = [];
                foreach (FletCapture capture in function.Captures)
                {
                    if (capture.Source == FletCaptureSource.Global)
                        touched.Add((capture.Slot, false));
                }
                for (int index = function.EntryPoint; index < lowered.Functions[functionId].EndPoint; index++)
                {
                    Instruction instruction = module.Instructions[index];
                    if (instruction.OpCode is OpCode.LoadGlobal)
                        touched.Add((instruction.Operand, false));
                    else if (instruction.OpCode is OpCode.StoreGlobal or OpCode.CreateGlobalReference or
                             OpCode.FreshGlobalCell)
                        touched.Add((instruction.Operand, true));
                }

                foreach ((int slot, bool writes) in touched)
                {
                    if (!statics.TryGetValue(slot, out (string Name, bool IsConst, string? Type) global) ||
                        !reported.Add(slot))
                    {
                        continue;
                    }
                    string where = DescribeWorkerFunction(function, site);
                    if (writes || !global.IsConst)
                    {
                        Report("FLET1983",
                            $"{where} {(writes ? "writes" : "reads")} '{global.Name}', a variable of the program's " +
                            "statics. A worker has statics of its own and sees none of its parent's mutable ones, so " +
                            "it would read a copy, or write one nobody else sees. Pass the value as an argument, send " +
                            "results back on a WorkerChannel or as the worker's result, or make it a const.",
                            site.Span);
                        continue;
                    }
                    if (ClassifyCrossing(global.Type ?? FletTypeFacts.Any, out string? reason) == CrossingKind.Refused)
                    {
                        Report("FLET1983",
                            $"{where} reads '{global.Name}', a const that holds '{global.Type}': {reason}. A worker " +
                            "gets copies of the consts it reads, and only immutable values can be copied; pass this " +
                            "one as an argument with 'move'.", site.Span);
                    }
                }
            }
        }
        SetCurrentModule(saved);
    }

    private static string DescribeWorkerFunction(FletFunction function, WorkerSpawnSite site) =>
        function.Name == site.Entry.Name
            ? site.IsLambda ? $"The function given to {site.Given}" : $"The worker's function '{function.Name}'"
            : function.Name.StartsWith('$')
                ? "A function the worker runs"
                : $"'{function.Name}', which the worker calls,";

    // Every static slot with what the checks need: the top-level variables of the entry module and every class static.
    private Dictionary<int, (string Name, bool IsConst, string? Type)> DescribeStatics(BytecodeModule module)
    {
        Dictionary<int, (string Name, bool IsConst, string? Type)> statics = [];
        foreach (ModuleState state in _modules.Values)
        {
            foreach ((string name, VariableSymbol symbol) in state.GlobalScope)
            {
                if (symbol.Storage == VariableStorage.Global && !name.StartsWith('$'))
                    statics.TryAdd(symbol.Slot, (name, symbol.IsReadOnly, symbol.TypeName ?? symbol.InferredTypeName));
            }
        }
        foreach (FletClass classDefinition in module.Classes)
        {
            foreach (FletStaticField field in classDefinition.StaticFields)
            {
                statics.TryAdd(field.GlobalSlot,
                    ($"{classDefinition.Name}.{field.Name}", field.IsConst, field.TypeName));
            }
        }
        return statics;
    }

    private readonly Dictionary<ClassBuilder, string?> _thisEscapes = [];

    /// <summary>
    /// Where a class lets <c>this</c> escape — handed to a function, stored, returned, captured — which makes its
    /// instances impossible to move: someone else may hold the object. Null when no constructor or method of the class
    /// or its bases does. <c>this.field</c> and <c>this.method()</c> are uses, not escapes. The class's declaration is
    /// read as written, before async bodies are lowered into closures that capture <c>this</c>.
    /// </summary>
    private string? FindThisEscape(ClassBuilder classBuilder)
    {
        if (_thisEscapes.TryGetValue(classBuilder, out string? known))
            return known;
        string? escape = null;
        for (ClassBuilder? current = classBuilder; current is not null && escape is null; current = current.BaseClass)
        {
            SyntaxTree tree = current.Module.Source.SyntaxTree;
            ClassDeclarationSyntax? declaration = tree.Root.DescendantsAndSelf().OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(candidate => candidate.Identifier.Span == current.NameSpan);
            if (declaration is not null && FindThisEscape(declaration) is { } node)
            {
                int line = tree.Text.GetPosition(node.Span.Start).Line;
                escape = node is NameExpressionSyntax
                    ? $"'{current.Name}' hands 'this' on as a value on line {line}"
                    : $"'{current.Name}' captures 'this' in a function on line {line}";
            }
        }
        _thisEscapes[classBuilder] = escape;
        return escape;
    }

    // The first escape of `this` in a class declaration: a function written in it that names `this`, or `this` used
    // anywhere but as the receiver of a member or an index.
    private static SyntaxNode? FindThisEscape(ClassDeclarationSyntax declaration)
    {
        // InBody: inside a method or constructor, where a function declaration is a local function, not a member.
        Stack<(SyntaxNode Node, SyntaxNode? Parent, bool InBody)> pending = new();
        pending.Push((declaration, null, false));
        while (pending.Count > 0)
        {
            (SyntaxNode node, SyntaxNode? parent, bool inBody) = pending.Pop();
            bool isLocalFunction = node is AnonymousFunctionExpressionSyntax || inBody && node is FunctionDeclarationSyntax;
            if (isLocalFunction && node.DescendantsAndSelf().Any(IsThis))
                return node;
            bool childrenInBody = inBody || node is FunctionDeclarationSyntax or ConstructorDeclarationSyntax;
            if (IsThis(node))
            {
                bool isReceiver = parent is MemberAccessExpressionSyntax member && ReferenceEquals(member.Receiver, node) ||
                    parent is IndexExpressionSyntax index && ReferenceEquals(index.Receiver, node);
                if (!isReceiver)
                    return node;
                continue;
            }
            foreach (SyntaxNode child in node.GetChildren().Reverse())
                pending.Push((child, node, childrenInBody));
        }
        return null;
    }

    private static bool IsThis(SyntaxNode node) => node is NameExpressionSyntax { IdentifierToken.Text: "this" };

    // ───────────────────────────── move ─────────────────────────────

    /// <summary>Runs the flow analysis of <c>move</c> over every function of the modules that wrote one.</summary>
    private void AnalyzeMoves()
    {
        ModuleState saved = _currentModule;
        foreach (SourceModule sourceModule in _sourceGraph.Modules)
        {
            if (!_modulesWithMoves.Contains(sourceModule) && !ContainsMove(sourceModule.SyntaxTree.Root))
                continue;
            SetCurrentModule(_modules[sourceModule]);
            CompilationUnitSyntax root = sourceModule.SyntaxTree.Root;
            foreach (MoveExpressionSyntax move in TopLevelMoves(root))
            {
                Report("FLET1985",
                    $"'{SourceTextOf(move.Target)}' is a top-level variable, which every function of the program can " +
                    "reach, so it is never held by one reference: move a local of a function (fun main() { … }).",
                    move.Span);
            }
            foreach (SyntaxNode node in root.DescendantsAndSelf())
            {
                (IReadOnlyList<ParameterSyntax>? parameters, BlockStatementSyntax? body) = node switch
                {
                    FunctionDeclarationSyntax function => (function.Parameters, function.Body),
                    ConstructorDeclarationSyntax constructor => (constructor.Parameters, constructor.Body),
                    EventDeclarationSyntax eventDeclaration => (eventDeclaration.Parameters, eventDeclaration.Body),
                    AnonymousFunctionExpressionSyntax anonymous => (anonymous.Parameters, anonymous.Body ??
                        (anonymous.ExpressionBody is null ? null : MakeExpressionBody(anonymous.ExpressionBody))),
                    _ => (null, null)
                };
                if (parameters is not null && body is not null && ContainsMove(body))
                    new MoveFlow(this).Run(parameters, body);
            }
        }
        SetCurrentModule(saved);
    }

    private static bool ContainsMove(SyntaxNode node) =>
        node.DescendantsAndSelf().Any(candidate => candidate is MoveExpressionSyntax);

    private static IEnumerable<MoveExpressionSyntax> TopLevelMoves(SyntaxNode node)
    {
        foreach (SyntaxNode child in node.GetChildren())
        {
            if (child is FunctionDeclarationSyntax or ConstructorDeclarationSyntax or EventDeclarationSyntax or
                AnonymousFunctionExpressionSyntax or ClassDeclarationSyntax)
            {
                continue;
            }
            if (child is MoveExpressionSyntax move)
                yield return move;
            foreach (MoveExpressionSyntax inner in TopLevelMoves(child))
                yield return inner;
        }
    }

    /// <summary>One variable as the move analysis sees it; identity is the instance.</summary>
    private sealed class MoveBinding(string name, MoveBindingKind kind)
    {
        public string Name { get; } = name;

        public MoveBindingKind Kind { get; } = kind;
    }

    private enum MoveBindingKind
    {
        Local,
        Parameter,

        /// <summary>Not declared in this function: a global, or a local of an enclosing function.</summary>
        Free
    }

    /// <summary>
    /// What is known of one variable at a program point. <see cref="MovedAt"/>: the <c>move</c> that may have emptied
    /// it. <see cref="SharedWhy"/>: why it may not be the only reference to its value — it was stored, passed or
    /// captured since it was created, or it was not created here at all.
    /// </summary>
    private readonly record struct MoveFact(SyntaxNode? MovedAt, string? SharedWhy)
    {
        public static MoveFact Join(MoveFact first, MoveFact second) =>
            new(first.MovedAt ?? second.MovedAt, first.SharedWhy ?? second.SharedWhy);

        public bool SameShape(MoveFact other) =>
            (MovedAt is null) == (other.MovedAt is null) && (SharedWhy is null) == (other.SharedWhy is null);
    }

    /// <summary>The facts of every variable declared so far at a program point, or an unreachable point.</summary>
    private sealed class MoveState
    {
        private MoveState(bool reachable, Dictionary<MoveBinding, MoveFact> facts)
        {
            Reachable = reachable;
            Facts = facts;
        }

        public bool Reachable { get; }

        public Dictionary<MoveBinding, MoveFact> Facts { get; }

        public static MoveState Start() => new(true, []);

        public static MoveState Unreachable { get; } = new(false, []);

        public MoveState With(MoveBinding binding, MoveFact fact)
        {
            if (!Reachable)
                return this;
            Dictionary<MoveBinding, MoveFact> facts = new(Facts) { [binding] = fact };
            return new MoveState(true, facts);
        }

        public MoveFact Get(MoveBinding binding) => Facts.GetValueOrDefault(binding);

        public static MoveState Join(MoveState first, MoveState second)
        {
            if (!first.Reachable)
                return second;
            if (!second.Reachable)
                return first;
            Dictionary<MoveBinding, MoveFact> facts = new(first.Facts);
            foreach ((MoveBinding binding, MoveFact fact) in second.Facts)
                facts[binding] = facts.TryGetValue(binding, out MoveFact existing) ? MoveFact.Join(existing, fact) : fact;
            return new MoveState(true, facts);
        }

        public bool SameShape(MoveState other)
        {
            if (Reachable != other.Reachable || Facts.Count != other.Facts.Count)
                return false;
            foreach ((MoveBinding binding, MoveFact fact) in Facts)
            {
                if (!other.Facts.TryGetValue(binding, out MoveFact otherFact) || !fact.SameShape(otherFact))
                    return false;
            }
            return true;
        }
    }

    private sealed class MoveScope(MoveScope? parent)
    {
        private readonly Dictionary<string, MoveBinding> _names = new(StringComparer.Ordinal);

        public MoveScope? Parent { get; } = parent;

        public void Declare(MoveBinding binding) => _names[binding.Name] = binding;

        public MoveBinding? Lookup(string name)
        {
            for (MoveScope? scope = this; scope is not null; scope = scope.Parent)
            {
                if (scope._names.TryGetValue(name, out MoveBinding? binding))
                    return binding;
            }
            return null;
        }
    }

    /// <summary>How an expression's value is used by what contains it.</summary>
    private enum MoveUse
    {
        /// <summary>The value may be kept: stored, passed, returned, yielded. A reference to it may survive.</summary>
        Value,

        /// <summary>Only looked at: a receiver, an index base, a condition, a comparison, a loop's collection.</summary>
        Inspect
    }

    /// <summary>
    /// The forward data flow of <c>move</c> over one function body: branches, loops (a move late in a body reaches a
    /// use early in the next iteration), <c>break</c>, <c>continue</c>, <c>return</c>, <c>throw</c>,
    /// <c>try</c>/<c>catch</c>/<c>finally</c> and <c>defer</c>, in the shape of the ref-alias analysis (FLET1241).
    /// </summary>
    private sealed class MoveFlow(BytecodeCompiler compiler)
    {
        // Natives that read their arguments and keep nothing: a value printed is still held by one reference.
        private static readonly HashSet<string> InspectingFunctions = new(StringComparer.Ordinal)
        {
            "print", "str", "len", "typeOf", "assert"
        };

        private readonly Stack<LoopFrame> _loops = new();
        private readonly Stack<MoveState> _tries = new();
        private readonly HashSet<(string Code, TextSpan Span)> _reported = [];

        private sealed class LoopFrame
        {
            public MoveState Breaks { get; set; } = MoveState.Unreachable;

            public MoveState Continues { get; set; } = MoveState.Unreachable;
        }

        public void Run(IReadOnlyList<ParameterSyntax> parameters, BlockStatementSyntax body)
        {
            MoveScope scope = new(null);
            MoveState state = MoveState.Start();
            foreach (ParameterSyntax parameter in parameters)
            {
                MoveBinding binding = new(parameter.Identifier.Text, MoveBindingKind.Parameter);
                scope.Declare(binding);
                state = state.With(binding, new MoveFact(null,
                    "it is a parameter, so the caller may still hold the value"));
            }
            Statements(body.Statements, new MoveScope(scope), state);
        }

        private MoveState Statements(IReadOnlyList<StatementSyntax> statements, MoveScope scope, MoveState state)
        {
            List<(DeferStatementSyntax Defer, MoveState AtRegistration)>? defers = null;
            foreach (StatementSyntax statement in statements)
            {
                if (statement is DeferStatementSyntax defer)
                {
                    (defers ??= []).Add((defer, state));
                    continue;
                }
                state = Statement(statement, scope, state);
                Observe(state);
            }
            if (defers is null)
                return state;
            // A deferred action runs when the block exits, after everything the block did.
            MoveState exit = state;
            foreach ((DeferStatementSyntax defer, MoveState atRegistration) in Enumerable.Reverse(defers))
            {
                if (atRegistration.Reachable)
                    exit = Expression(defer.Expression, scope, MoveState.Join(exit, atRegistration), MoveUse.Inspect);
            }
            return state.Reachable ? exit : state;
        }

        // Inside a try, every statement boundary is a point an error may leave from.
        private void Observe(MoveState state)
        {
            if (_tries.Count > 0)
            {
                MoveState accumulated = _tries.Pop();
                _tries.Push(MoveState.Join(accumulated, state));
            }
        }

        private MoveState Statement(StatementSyntax statement, MoveScope scope, MoveState state)
        {
            switch (statement)
            {
                case BlockStatementSyntax block:
                    return Statements(block.Statements, new MoveScope(scope), state);
                case VariableDeclarationSyntax variable:
                    return Declaration(variable, scope, state);
                case ExpressionStatementSyntax expression:
                    return Expression(expression.Expression, scope, state, MoveUse.Inspect);
                case IfStatementSyntax conditional:
                {
                    state = Expression(conditional.Condition, scope, state, MoveUse.Inspect);
                    MoveState whenTrue = Statement(conditional.ThenStatement, new MoveScope(scope), state);
                    MoveState whenFalse = conditional.ElseStatement is null
                        ? state
                        : Statement(conditional.ElseStatement, new MoveScope(scope), state);
                    return MoveState.Join(whenTrue, whenFalse);
                }
                case WhileStatementSyntax loop:
                    return Loop(loop.Condition, loop.Body, null, scope, state);
                case ForStatementSyntax loop:
                    return Loop(null, loop.Body, loop.Identifier.Text, scope,
                        Expression(loop.Collection, scope, state, MoveUse.Inspect),
                        valueVariable: loop.GetValueIdentifier()?.Text,
                        // `for await` over a WorkerChannel receives each item: it crossed by move, or is immutable.
                        freshItems: loop.AwaitKeyword is not null &&
                            compiler._forAwaitChannelStarts.Contains(loop.Collection.Span.Start));
                case ReturnStatementSyntax returnStatement:
                    if (returnStatement.Expression is not null)
                        Expression(returnStatement.Expression, scope, state, MoveUse.Value);
                    return MoveState.Unreachable;
                case ThrowStatementSyntax throwStatement:
                    if (throwStatement.Expression is not null)
                        Expression(throwStatement.Expression, scope, state, MoveUse.Value);
                    return MoveState.Unreachable;
                case BreakStatementSyntax:
                    if (_loops.Count > 0)
                        _loops.Peek().Breaks = MoveState.Join(_loops.Peek().Breaks, state);
                    return MoveState.Unreachable;
                case ContinueStatementSyntax:
                    if (_loops.Count > 0)
                        _loops.Peek().Continues = MoveState.Join(_loops.Peek().Continues, state);
                    return MoveState.Unreachable;
                case UsingStatementSyntax usingStatement:
                {
                    MoveScope usingScope = new(scope);
                    state = Declaration(usingStatement.Declaration, usingScope, state);
                    return Statement(usingStatement.Body, usingScope, state);
                }
                case TryStatementSyntax tryStatement:
                    return Try(tryStatement, scope, state);
                case MatchStatementSyntax match:
                {
                    state = Expression(match.Subject, scope, state, MoveUse.Inspect);
                    MoveState result = match.Arms.Count == 0 ? state : MoveState.Unreachable;
                    bool exhaustive = match.Arms.Any(arm => arm.Wildcard is not null);
                    foreach (MatchArmSyntax arm in match.Arms)
                        result = MoveState.Join(result, Arm(arm, scope, state));
                    return exhaustive ? result : MoveState.Join(result, state);
                }
                case FunctionDeclarationSyntax function:
                    // A local function captures what it names, as a lambda does.
                    scope.Declare(new MoveBinding(function.Identifier.Text, MoveBindingKind.Local));
                    return Captures(function, scope, state);
                case ClassDeclarationSyntax or EventDeclarationSyntax or DeferStatementSyntax:
                    return state;
                default:
                    return Children(statement, scope, state, MoveUse.Value);
            }
        }

        private MoveState Declaration(VariableDeclarationSyntax variable, MoveScope scope, MoveState state)
        {
            string? origin = null;
            if (variable.Initializer is { } initializer)
            {
                state = Expression(initializer, scope, state, MoveUse.Value);
                if (variable.IsReference)
                {
                    state = Share(initializer, scope, state, $"the ref alias '{variable.Identifier.Text}' names it");
                    origin = "it is a ref alias of another variable";
                }
                else if (!IsFresh(initializer))
                {
                    origin = $"it holds the value of '{compiler.SourceTextOf(initializer)}', which may be " +
                        "referenced elsewhere";
                }
            }
            MoveBinding binding = new(variable.Identifier.Text, MoveBindingKind.Local);
            scope.Declare(binding);
            return state.With(binding, new MoveFact(null, origin));
        }

        private MoveState Loop(
            ExpressionSyntax? condition,
            BlockStatementSyntax body,
            string? loopVariable,
            MoveScope scope,
            MoveState state,
            string? valueVariable = null,
            bool freshItems = false)
        {
            MoveState entry = state;
            MoveState exit = MoveState.Unreachable;
            for (int pass = 0; pass < 8; pass++)
            {
                LoopFrame frame = new();
                _loops.Push(frame);
                MoveState head = condition is null ? entry : Expression(condition, scope, entry, MoveUse.Inspect);
                MoveScope bodyScope = new(scope);
                if (loopVariable is not null)
                {
                    MoveBinding item = new(loopVariable, MoveBindingKind.Local);
                    bodyScope.Declare(item);
                    head = head.With(item, new MoveFact(null, freshItems
                        ? null
                        : "it is an element of the collection the loop reads, which still holds it"));
                }
                if (valueVariable is not null)
                {
                    // for (key, value in map): the value stays in the map as the key does.
                    MoveBinding value = new(valueVariable, MoveBindingKind.Local);
                    bodyScope.Declare(value);
                    head = head.With(value,
                        new MoveFact(null, "it is a value of the map the loop reads, which still holds it"));
                }
                MoveState bodyExit = Statement(body, bodyScope, head);
                _loops.Pop();

                exit = MoveState.Join(head, frame.Breaks);
                MoveState next = MoveState.Join(entry, MoveState.Join(bodyExit, frame.Continues));
                if (next.SameShape(entry))
                    break;
                entry = next;
            }
            return exit;
        }

        private MoveState Try(TryStatementSyntax tryStatement, MoveScope scope, MoveState state)
        {
            _tries.Push(state);
            MoveState result = Statement(tryStatement.TryBody, scope, state);
            MoveState thrown = _tries.Pop();
            Observe(thrown);
            foreach (CatchClauseSyntax catchClause in tryStatement.CatchClauses)
            {
                MoveScope catchScope = new(scope);
                catchScope.Declare(new MoveBinding(catchClause.ErrorParameter.Identifier.Text, MoveBindingKind.Local));
                result = MoveState.Join(result, Statement(catchClause.Body, catchScope, thrown));
            }
            if (tryStatement.FinallyClause is not { } finallyClause)
                return result;
            MoveState finallyExit = Statement(finallyClause.Body, scope, MoveState.Join(result, thrown));
            return result.Reachable && finallyExit.Reachable ? finallyExit : MoveState.Unreachable;
        }

        private MoveState Arm(MatchArmSyntax arm, MoveScope scope, MoveState state)
        {
            MoveScope armScope = new(scope);
            if (arm.VariantPattern is not null)
            {
                foreach (MatchBindingPatternSyntax binding in arm.VariantPattern.DescendantsAndSelf()
                             .OfType<MatchBindingPatternSyntax>())
                {
                    MoveBinding bound = new(binding.Identifier.Text, MoveBindingKind.Local);
                    armScope.Declare(bound);
                    state = state.With(bound, new MoveFact(null, "it is a value inside the matched one"));
                }
            }
            if (arm.Pattern is not null)
                state = Expression(arm.Pattern, armScope, state, MoveUse.Inspect);
            if (arm.Body is not null)
                return Statement(arm.Body, armScope, state);
            return arm.Value is null ? state : Expression(arm.Value, armScope, state, MoveUse.Value);
        }

        private MoveState Expression(ExpressionSyntax expression, MoveScope scope, MoveState state, MoveUse use)
        {
            switch (expression)
            {
                case NameExpressionSyntax name:
                    return Read(name, scope, state, use);
                case MoveExpressionSyntax move:
                    return Move(move, scope, state);
                case AssignmentExpressionSyntax assignment:
                {
                    MoveBinding? target = scope.Lookup(assignment.IdentifierToken.Text);
                    bool compound = assignment.OperatorToken.Kind != SyntaxKind.EqualsToken;
                    if (compound && target is not null)
                        CheckNotMoved(target, assignment, state, "read");
                    state = Expression(assignment.Expression, scope, state, MoveUse.Value);
                    if (target is null || target.Kind == MoveBindingKind.Free)
                        return state;
                    string? origin = compound || !IsFresh(assignment.Expression)
                        ? $"it was assigned '{compiler.SourceTextOf(assignment.Expression)}' on line " +
                          $"{compiler.LineOf(assignment)}, a value that may be referenced elsewhere"
                        : null;
                    return state.With(target, new MoveFact(null, origin));
                }
                case MemberAssignmentExpressionSyntax member:
                    state = Expression(member.Target.Receiver, scope, state, MoveUse.Inspect);
                    return Expression(member.Expression, scope, state, MoveUse.Value);
                case IndexAssignmentExpressionSyntax index:
                    state = Expression(index.Target.Receiver, scope, state, MoveUse.Inspect);
                    state = Expression(index.Target.Index, scope, state, MoveUse.Inspect);
                    return Expression(index.Expression, scope, state, MoveUse.Value);
                case MemberAccessExpressionSyntax member:
                    return Expression(member.Receiver, scope, state, MoveUse.Inspect);
                case IndexExpressionSyntax index:
                    state = Expression(index.Receiver, scope, state, MoveUse.Inspect);
                    return Expression(index.Index, scope, state, MoveUse.Inspect);
                case SliceExpressionSyntax:
                    return Children(expression, scope, state, MoveUse.Inspect);
                case CallExpressionSyntax call:
                    return Call(call, scope, state);
                case ReferenceExpressionSyntax reference:
                    state = Expression(reference.Target, scope, state, MoveUse.Inspect);
                    return Share(reference.Target, scope, state,
                        $"it is passed by ref on line {compiler.LineOf(reference)}, which lets the callee replace it");
                case AnonymousFunctionExpressionSyntax lambda:
                    return Captures(lambda, scope, state);
                case ChildBlockSyntax childBlock:
                    return Statement(childBlock.Body, scope, state);
                case ParenthesizedExpressionSyntax parenthesized:
                    return Expression(parenthesized.Expression, scope, state, use);
                case IfExpressionSyntax conditional:
                    state = Expression(conditional.Condition, scope, state, MoveUse.Inspect);
                    return MoveState.Join(
                        Expression(conditional.ThenExpression, scope, state, use),
                        Expression(conditional.ElseExpression, scope, state, use));
                case MatchExpressionSyntax match:
                {
                    state = Expression(match.Subject, scope, state, MoveUse.Inspect);
                    MoveState result = match.Arms.Count == 0 ? state : MoveState.Unreachable;
                    foreach (MatchArmSyntax arm in match.Arms)
                        result = MoveState.Join(result, Arm(arm, scope, state));
                    return result;
                }
                case BinaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.QuestionQuestionToken } coalesce:
                    state = Expression(coalesce.Left, scope, state, use);
                    return MoveState.Join(state, Expression(coalesce.Right, scope, state, use));
                case BinaryExpressionSyntax
                {
                    OperatorToken.Kind: SyntaxKind.AmpersandAmpersandToken or SyntaxKind.PipePipeToken
                } shortCircuit:
                    state = Expression(shortCircuit.Left, scope, state, MoveUse.Inspect);
                    return MoveState.Join(state, Expression(shortCircuit.Right, scope, state, MoveUse.Inspect));
                case BinaryExpressionSyntax binary:
                    state = Expression(binary.Left, scope, state, MoveUse.Inspect);
                    return Expression(binary.Right, scope, state, MoveUse.Inspect);
                case UnaryExpressionSyntax or IsExpressionSyntax or InterpolatedStringExpressionSyntax or
                    AwaitExpressionSyntax:
                    return Children(expression, scope, state, MoveUse.Inspect);
                case ThrowExpressionSyntax throwExpression:
                    Expression(throwExpression.Expression, scope, state, MoveUse.Value);
                    return MoveState.Unreachable;
                default:
                    return Children(expression, scope, state, MoveUse.Value);
            }
        }

        private MoveState Call(CallExpressionSyntax call, MoveScope scope, MoveState state)
        {
            bool inspects = false;
            if (call.Target is MemberAccessExpressionSyntax member)
            {
                state = Expression(member.Receiver, scope, state, MoveUse.Inspect);
            }
            else
            {
                inspects = call.Target is NameExpressionSyntax { IdentifierToken.Text: var callee } &&
                    InspectingFunctions.Contains(callee) && scope.Lookup(callee) is null;
                state = Expression(call.Target, scope, state, MoveUse.Inspect);
            }
            foreach (ExpressionSyntax argument in call.Arguments)
            {
                ExpressionSyntax value = UnwrapNamedArgument(argument);
                state = Expression(value, scope, state, inspects ? MoveUse.Inspect : MoveUse.Value);
            }
            return state;
        }

        private MoveState Children(SyntaxNode node, MoveScope scope, MoveState state, MoveUse use)
        {
            foreach (SyntaxNode child in node.GetChildren())
            {
                state = child switch
                {
                    StatementSyntax statement => Statement(statement, scope, state),
                    ExpressionSyntax expression => Expression(expression, scope, state, use),
                    _ => Children(child, scope, state, use)
                };
            }
            return state;
        }

        private MoveState Read(NameExpressionSyntax name, MoveScope scope, MoveState state, MoveUse use)
        {
            MoveBinding? binding = scope.Lookup(name.IdentifierToken.Text);
            if (binding is null || binding.Kind == MoveBindingKind.Free || !state.Reachable)
                return state;
            CheckNotMoved(binding, name, state, "used");
            if (use == MoveUse.Inspect)
                return state;
            MoveFact fact = state.Get(binding);
            return fact.SharedWhy is not null
                ? state
                : state.With(binding, fact with { SharedWhy = DescribeEscape(name) });
        }

        // A value read where it may be kept: say how, for the error a later `move` reports.
        private string DescribeEscape(NameExpressionSyntax name) =>
            $"'{compiler.SourceTextOf(name)}' was stored, passed or returned on line {compiler.LineOf(name)}, so " +
            "another reference to its value may exist";

        private static MoveState Share(ExpressionSyntax target, MoveScope scope, MoveState state, string why)
        {
            if (target is not NameExpressionSyntax name ||
                scope.Lookup(name.IdentifierToken.Text) is not { Kind: not MoveBindingKind.Free } binding)
            {
                return state;
            }
            MoveFact fact = state.Get(binding);
            return fact.SharedWhy is not null ? state : state.With(binding, fact with { SharedWhy = why });
        }

        private MoveState Move(MoveExpressionSyntax move, MoveScope scope, MoveState state)
        {
            // A move refused where it was compiled (by its place or its type) is a plain read here.
            if (move.Target is not NameExpressionSyntax name ||
                !compiler._movableMoveTypes.TryGetValue(move.Span, out string? movedType))
            {
                return Expression(move.Target, scope, state, MoveUse.Value);
            }
            if (!state.Reachable)
                return state;
            string copyHint = FletTypeFacts.IsListType(FletTypeFacts.GetNonNullableTypeName(movedType))
                ? $"or move a copy ('var copy = {name.IdentifierToken.Text}[:];', then 'move copy')"
                : "or move a new object built from it";
            string variable = name.IdentifierToken.Text;
            MoveBinding? binding = scope.Lookup(variable);
            if (binding is null || binding.Kind == MoveBindingKind.Free)
            {
                Report("FLET1985",
                    $"'{variable}' is not a local variable of this function: it is a static, or belongs to an " +
                    "enclosing function, so other code can reach it. Move a local declared in this function.",
                    move.Span);
                return state;
            }

            MoveFact fact = state.Get(binding);
            if (fact.MovedAt is { } earlier)
            {
                Report("FLET1989",
                    $"'{variable}' may already have been moved, on line {compiler.LineOf(earlier)}: a value moves " +
                    "once. Assign the variable a new value before moving it again.",
                    move.Span);
            }
            else if (fact.SharedWhy is { } why)
            {
                Report("FLET1987",
                    $"'{variable}' cannot move: {why}. A value moves only from a local this function created (a " +
                    "literal, a constructor, a slice, a value received from a worker) and has not stored, passed or " +
                    $"captured since: move such a value, {copyHint}.",
                    move.Span);
            }
            return state.With(binding, new MoveFact(move, null));
        }

        private void CheckNotMoved(MoveBinding binding, SyntaxNode use, MoveState state, string verb)
        {
            if (!state.Reachable || state.Get(binding).MovedAt is not { } moved)
                return;
            Report("FLET1988",
                $"'{binding.Name}' was moved to another worker on line {compiler.LineOf(moved)} and is {verb} here. " +
                "After 'move' the variable holds nothing until it is assigned again; read what you need before " +
                "moving it, or assign it a new value.",
                use.Span);
        }

        // A function written inside this one captures the outer variables it names: a capture keeps a reference.
        private MoveState Captures(SyntaxNode function, MoveScope scope, MoveState state)
        {
            HashSet<string> declaredInside = new(StringComparer.Ordinal);
            foreach (SyntaxNode node in function.DescendantsAndSelf())
            {
                switch (node)
                {
                    case ParameterSyntax parameter:
                        declaredInside.Add(parameter.Identifier.Text);
                        break;
                    case VariableDeclarationSyntax variable:
                        declaredInside.Add(variable.Identifier.Text);
                        break;
                    case ForStatementSyntax loop:
                        declaredInside.Add(loop.Identifier.Text);
                        if (loop.GetValueIdentifier() is { } loopValue)
                            declaredInside.Add(loopValue.Text);
                        break;
                }
            }
            foreach (NameExpressionSyntax name in function.DescendantsAndSelf().OfType<NameExpressionSyntax>())
            {
                string text = name.IdentifierToken.Text;
                if (declaredInside.Contains(text) || scope.Lookup(text) is not { Kind: not MoveBindingKind.Free } binding)
                    continue;
                CheckNotMoved(binding, name, state, "captured");
                MoveFact fact = state.Get(binding);
                if (fact.SharedWhy is null)
                {
                    state = state.With(binding, fact with
                    {
                        SharedWhy = $"the function on line {compiler.LineOf(function)} captures it, and keeps a " +
                            "reference to it"
                    });
                }
            }
            return state;
        }

        // Whether an initializer creates a value nothing else references: a literal, a constructor, a slice, or what a
        // worker or a WorkerChannel hands over (it crossed by move, or its worker has ended).
        private bool IsFresh(ExpressionSyntax expression)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    return IsFresh(parenthesized.Expression);
                case ListExpressionSyntax or MapExpressionSyntax or GenericConstructionExpressionSyntax or
                    SliceExpressionSyntax or LiteralExpressionSyntax or InterpolatedStringExpressionSyntax:
                    return true;
                case AwaitExpressionSyntax awaited:
                    return compiler._freshWorkerResults.Contains(awaited.Operand.Span);
                case CallExpressionSyntax call when compiler._freshWorkerResults.Contains(call.Span):
                    return true;
                case CallExpressionSyntax { Target: NameExpressionSyntax callee }:
                {
                    string name = callee.IdentifierToken.Text;
                    return compiler.TryResolveClass(name, out _) ||
                        name is FletTypeFacts.List or FletTypeFacts.Map or FletTypeFacts.Set or FletTypeFacts.Deque or
                            FletTypeFacts.PriorityQueue or FletTypeFacts.SortedSet or FletTypeFacts.SortedMap or
                            FletTypeFacts.SlotMap;
                }
                default:
                    return false;
            }
        }

        // One report per code and place: the loop fixpoint walks a body several times.
        private void Report(string code, string message, TextSpan span)
        {
            if (_reported.Add((code, span)))
                compiler.Report(code, message, span);
        }
    }
}
