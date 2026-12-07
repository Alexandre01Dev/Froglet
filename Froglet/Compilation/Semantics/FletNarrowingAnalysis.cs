using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation.Semantics;

/// <summary>
/// One fact the narrowing analysis established: inside <see cref="Region"/>, <see cref="Path"/> (a local or
/// parameter name, or <c>this.field</c>) is a <see cref="TypeName"/>, or is not null when the type is null.
/// </summary>
/// <param name="Path">The narrowed variable: <c>thing</c>, or <c>this.target</c>.</param>
/// <param name="Region">Where the fact holds, in source positions.</param>
/// <param name="TypeName">The type an <c>is</c> test established, or null for a test that only removes null.</param>
/// <param name="Test">The test that established it.</param>
/// <param name="Excluded">Function bodies inside the region the fact does not reach: a closure that may run after
/// the variable is assigned again.</param>
public sealed record FletNarrowingFact(
    string Path,
    TextSpan Region,
    string? TypeName,
    TextSpan Test,
    IReadOnlyList<TextSpan> Excluded);

/// <summary>
/// A narrowing a test would have made and did not: inside <see cref="Region"/>, <see cref="Path"/> keeps its
/// declared type, for <see cref="Reason"/> (<c>line 12 assigns it</c>), which an error there quotes.
/// </summary>
public sealed record FletLostNarrowing(string Path, TextSpan Region, TextSpan Test, string Reason);

/// <summary>
/// Smart casts and flow narrowing, decided from the syntax alone, before the async lowering rewrites bodies into
/// continuations, so that a program narrows the same with or without <c>await</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Where a test narrows.</b> <c>x is T</c> and <c>x != null</c> narrow <c>x</c> in the then-branch of an
/// <c>if</c> statement or expression, in the body of a <c>while</c>, in the body of <c>for (item in x?)</c> (for
/// <c>x</c>, the optional iteration source of the spec's ?9.2), and in the right operand of <c>&amp;&amp;</c>;
/// their negations (<c>!(x is T)</c>, <c>x == null</c>) do the same in an <c>else</c> branch and in the right
/// operand of <c>||</c>. A branch that certainly leaves — <c>return</c>, <c>throw</c>, <c>break</c>,
/// <c>continue</c>, through <c>try</c>/<c>finally</c> and <c>using</c> — narrows the variable for the rest of the
/// block by the other branch's condition (<c>if (!(x is T)) { return; }</c>); so does a <c>match</c> statement
/// whose arms all leave but one type pattern.
/// </para>
/// <para>
/// <b>What narrows.</b> A local or a parameter of the function, and <c>this.field</c> (the compiler keeps the fact
/// only for a <c>const</c> field). Never a global, a variable of an enclosing function, a <c>ref</c> parameter, a
/// variable passed by <c>ref</c>, one a closure assigns, an element, a call or another member: those can change
/// behind the compiler's back, and the fact is recorded as lost, with the reason.
/// </para>
/// <para>
/// <b>What ends it.</b> Any assignment to the variable, or a declaration that shadows it: a region stops before
/// the statement that does it, and a branch that does it is not narrowed at all. A closure inside a region sees the
/// fact only if the function never assigns the variable, since the closure may run later. An <c>await</c> ends
/// nothing: everything that narrows can only be assigned by code this analysis sees.
/// </para>
/// </remarks>
public sealed class FletNarrowingAnalysis
{
    private readonly List<FletNarrowingFact> _facts = [];
    private readonly List<FletLostNarrowing> _lost = [];
    private readonly SourceText? _text;

    private FletNarrowingAnalysis(SourceText? text) => _text = text;

    public IReadOnlyList<FletNarrowingFact> Facts => _facts;

    public IReadOnlyList<FletLostNarrowing> Lost => _lost;

    /// <summary>Analyzes every function, method, constructor, lambda and event handler of a tree.</summary>
    public static FletNarrowingAnalysis Analyze(SyntaxTree tree) => Analyze(tree.Root, tree.Text);

    public static FletNarrowingAnalysis Analyze(SyntaxNode root, SourceText? text = null)
    {
        FletNarrowingAnalysis analysis = new(text);
        foreach (SyntaxNode node in root.DescendantsAndSelf())
        {
            if (FunctionShape.TryGet(node, out FunctionShape? function))
                new FunctionWalker(analysis, function!).Run();
        }
        // Top-level code narrows nothing — its variables are globals, which any function or event handler can
        // assign — but its tests are recorded, so that an error there can say why.
        if (root is CompilationUnitSyntax unit)
            new FunctionWalker(analysis, new FunctionShape(unit, [], unit), topLevel: true).Run();
        return analysis;
    }

    /// <summary>
    /// Every fact about <paramref name="path"/> that holds at <paramref name="position"/>, outermost first and, in one
    /// region, in the order the tests run: applied in turn, <c>thing is Enemy &amp;&amp; thing is Boss</c> ends at Boss, and an
    /// inner test refines an outer one. A fact cut by a lost narrowing inside it no longer holds there.
    /// </summary>
    public IReadOnlyList<FletNarrowingFact> FindFacts(string path, int position)
    {
        FletLostNarrowing? lost = FindLostInside(path, position, null);
        return _facts
            .Select((fact, order) => (fact, order))
            .Where(item => item.fact.Path == path && Contains(item.fact.Region, position) &&
                !item.fact.Excluded.Any(excluded => Contains(excluded, position)) &&
                !(lost is not null && Encloses(item.fact.Region, lost.Region)))
            .OrderByDescending(item => item.fact.Region.Length)
            .ThenBy(item => item.order)
            .Select(item => item.fact)
            .ToArray();
    }

    /// <summary>The innermost fact about <paramref name="path"/> at <paramref name="position"/>, if one holds.</summary>
    public FletNarrowingFact? FindFact(string path, int position)
    {
        IReadOnlyList<FletNarrowingFact> facts = FindFacts(path, position);
        return facts.Count == 0 ? null : facts[^1];
    }

    private static bool Encloses(TextSpan outer, TextSpan inner) =>
        inner.Start >= outer.Start && inner.End <= outer.End && inner.Length < outer.Length;

    /// <summary>Why <paramref name="path"/> is not narrowed at <paramref name="position"/>, when a test was there.</summary>
    public FletLostNarrowing? FindLost(string path, int position)
    {
        FletLostNarrowing? lost = FindLostInside(path, position, null);
        if (lost is null)
            return null;
        FletNarrowingFact? fact = _facts
            .Where(candidate => candidate.Path == path && Contains(candidate.Region, position) &&
                !candidate.Excluded.Any(excluded => Contains(excluded, position)))
            .OrderBy(candidate => candidate.Region.Length)
            .FirstOrDefault();
        return fact is null || lost.Region.Length <= fact.Region.Length ? lost : null;
    }

    private FletLostNarrowing? FindLostInside(string path, int position, TextSpan? within)
    {
        FletLostNarrowing? best = null;
        foreach (FletLostNarrowing lost in _lost)
        {
            if (lost.Path != path || !Contains(lost.Region, position))
                continue;
            if (within is { } outer && !(lost.Region.Start >= outer.Start && lost.Region.End <= outer.End &&
                                         lost.Region.Length < outer.Length))
                continue;
            if (best is null || lost.Region.Length < best.Region.Length)
                best = lost;
        }
        return best;
    }

    private static bool Contains(TextSpan span, int position) => position >= span.Start && position < span.End;

    private int LineOf(int position) => _text is null ? 0 : _text.GetPosition(position).Line;

    /// <summary>The path a test narrows: a name, <c>this.field</c>; null for anything else.</summary>
    public static string? PathOf(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
            expression = parenthesized.Expression;
        return expression switch
        {
            NameExpressionSyntax { IdentifierToken.Text: not ("this" or "super") } name => name.IdentifierToken.Text,
            MemberAccessExpressionSyntax { IsSafe: false, Receiver: NameExpressionSyntax { IdentifierToken.Text: "this" } } member =>
                "this." + member.NameToken.Text,
            _ => null
        };
    }

    /// <summary>The key a lost narrowing of any expression is found by: its text without spaces.</summary>
    public static string KeyOf(ExpressionSyntax expression, SourceText text)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
            expression = parenthesized.Expression;
        return PathOf(expression) ?? new string(text.GetText(expression.Span).Where(c => !char.IsWhiteSpace(c)).ToArray());
    }

    // ------------------------------------------------------------------------------------------------ tests

    private readonly record struct Narrowing(ExpressionSyntax Target, string? TypeName, TextSpan Test);

    /// <summary>What a condition establishes when it is true.</summary>
    private static List<Narrowing> WhenTrue(ExpressionSyntax condition)
    {
        List<Narrowing> result = [];
        switch (condition)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                result.AddRange(WhenTrue(parenthesized.Expression));
                break;
            case IsExpressionSyntax test:
                result.Add(new Narrowing(test.Expression, test.Type.Name, test.Span));
                break;
            case BinaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.BangEqualsToken } binary
                when NullOperand(binary) is { } target:
                result.Add(new Narrowing(target, null, binary.Span));
                break;
            case BinaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.AmpersandAmpersandToken } both:
                result.AddRange(WhenTrue(both.Left));
                result.AddRange(WhenTrue(both.Right));
                break;
            case UnaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.BangToken } not:
                result.AddRange(WhenFalse(not.Operand));
                break;
        }
        return result;
    }

    /// <summary>What a condition establishes when it is false.</summary>
    private static List<Narrowing> WhenFalse(ExpressionSyntax condition)
    {
        List<Narrowing> result = [];
        switch (condition)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                result.AddRange(WhenFalse(parenthesized.Expression));
                break;
            case BinaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.EqualsEqualsToken } binary
                when NullOperand(binary) is { } target:
                result.Add(new Narrowing(target, null, binary.Span));
                break;
            case BinaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.PipePipeToken } either:
                result.AddRange(WhenFalse(either.Left));
                result.AddRange(WhenFalse(either.Right));
                break;
            case UnaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.BangToken } not:
                result.AddRange(WhenTrue(not.Operand));
                break;
        }
        return result;
    }

    private static ExpressionSyntax? NullOperand(BinaryExpressionSyntax binary) =>
        IsNull(binary.Right) ? binary.Left : IsNull(binary.Left) ? binary.Right : null;

    private static bool IsNull(ExpressionSyntax expression) => expression is LiteralExpressionSyntax { Value: null } literal &&
        literal.LiteralToken.Kind == SyntaxKind.NullKeyword;

    /// <summary>
    /// Whether every path through a statement certainly leaves it: <c>return</c>, <c>throw</c>, <c>break</c> or
    /// <c>continue</c>, through blocks, both branches of an <c>if</c>, every arm of a <c>match</c> with <c>_</c>,
    /// a <c>try</c> whose body and every catch leave (or whose finally leaves), and a <c>using</c> body. The
    /// return/throw half is ControlFlowAnalyzer.DefinitelyTerminates; break and continue leave a loop's body.
    /// </summary>
    internal static bool Leaves(StatementSyntax? statement) => statement switch
    {
        null => false,
        ReturnStatementSyntax or ThrowStatementSyntax or BreakStatementSyntax or ContinueStatementSyntax => true,
        ExpressionStatementSyntax { Expression: ThrowExpressionSyntax } => true,
        BlockStatementSyntax block => block.Statements.Any(Leaves),
        IfStatementSyntax { ElseStatement: not null } conditional =>
            Leaves(conditional.ThenStatement) && Leaves(conditional.ElseStatement),
        MatchStatementSyntax match when match.Arms.Any(arm => arm.Wildcard is not null) =>
            match.Arms.All(ArmLeaves),
        TryStatementSyntax attempt =>
            attempt.FinallyClause is { } finallyClause && Leaves(finallyClause.Body) ||
            Leaves(attempt.TryBody) && attempt.CatchClauses.All(clause => Leaves(clause.Body)),
        UsingStatementSyntax usingStatement => Leaves(usingStatement.Body),
        _ => false
    };

    private static bool ArmLeaves(MatchArmSyntax arm) =>
        arm.Body is not null ? Leaves(arm.Body) : arm.Value is ThrowExpressionSyntax;

    /// <summary>
    /// What holds after a statement through which only some paths continue: the other branch's condition after
    /// an <c>if</c> whose one branch leaves, and the one type pattern of a <c>match</c> whose other arms leave.
    /// </summary>
    private static List<Narrowing> AfterStatement(StatementSyntax statement)
    {
        switch (statement)
        {
            case IfStatementSyntax { ElseStatement: null } conditional when Leaves(conditional.ThenStatement):
                return WhenFalse(conditional.Condition);
            case IfStatementSyntax { ElseStatement: { } elseStatement } conditional:
                bool thenLeaves = Leaves(conditional.ThenStatement);
                bool elseLeaves = Leaves(elseStatement);
                if (thenLeaves && !elseLeaves)
                    return WhenFalse(conditional.Condition);
                if (elseLeaves && !thenLeaves)
                    return WhenTrue(conditional.Condition);
                return [];
            case MatchStatementSyntax match when match.Arms.Any(arm => arm.Wildcard is not null):
            {
                MatchArmSyntax[] staying = match.Arms.Where(arm => !ArmLeaves(arm)).ToArray();
                if (staying.Length == 1 && staying[0].VariantPattern is TypePatternSyntax pattern)
                    return [new Narrowing(match.Subject, pattern.Type.Name, pattern.Span)];
                if (staying.Length == 1 && staying[0].Wildcard is not null &&
                    match.Arms.Any(arm => arm.Pattern is LiteralExpressionSyntax { Value: null } && ArmLeaves(arm)))
                    return [new Narrowing(match.Subject, null, match.Subject.Span)];
                return [];
            }
            default:
                return [];
        }
    }

    // ------------------------------------------------------------------------------------------------ functions

    /// <summary>A function-like node: its parameters and its body.</summary>
    private sealed record FunctionShape(SyntaxNode Node, IReadOnlyList<ParameterSyntax> Parameters, SyntaxNode? Body)
    {
        public static bool TryGet(SyntaxNode node, out FunctionShape? shape)
        {
            shape = node switch
            {
                FunctionDeclarationSyntax function => new FunctionShape(function, function.Parameters, function.Body),
                ConstructorDeclarationSyntax constructor => new FunctionShape(constructor, constructor.Parameters,
                    constructor.Body),
                AnonymousFunctionExpressionSyntax lambda => new FunctionShape(lambda, lambda.Parameters,
                    (SyntaxNode?)lambda.Body ?? lambda.ExpressionBody),
                EventDeclarationSyntax handler => new FunctionShape(handler, handler.Parameters, handler.Body),
                _ => null
            };
            return shape?.Body is not null;
        }
    }

    private static bool IsFunction(SyntaxNode node) =>
        node is FunctionDeclarationSyntax or ConstructorDeclarationSyntax or AnonymousFunctionExpressionSyntax or
            EventDeclarationSyntax;

    /// <summary>The nodes of <paramref name="node"/>, without descending into the functions it contains.</summary>
    private static IEnumerable<SyntaxNode> OwnNodes(SyntaxNode node)
    {
        yield return node;
        foreach (SyntaxNode child in node.GetChildren())
        {
            if (IsFunction(child))
                continue;
            foreach (SyntaxNode descendant in OwnNodes(child))
                yield return descendant;
        }
    }

    /// <summary>The functions <paramref name="node"/> contains, outermost only.</summary>
    private static IEnumerable<SyntaxNode> NestedFunctions(SyntaxNode node)
    {
        foreach (SyntaxNode child in node.GetChildren())
        {
            if (IsFunction(child))
            {
                yield return child;
                continue;
            }
            foreach (SyntaxNode nested in NestedFunctions(child))
                yield return nested;
        }
    }

    private sealed class FunctionWalker(FletNarrowingAnalysis analysis, FunctionShape function, bool topLevel = false)
    {
        private readonly List<HashSet<string>> _scopes = [];
        private readonly HashSet<string> _refParameters = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _passedByRef = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _closureAssigned = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _assigned = new(StringComparer.Ordinal);
        private readonly List<SyntaxNode> _nestedFunctions = [];

        public void Run()
        {
            HashSet<string> parameters = new(StringComparer.Ordinal);
            foreach (ParameterSyntax parameter in function.Parameters)
            {
                parameters.Add(parameter.Identifier.Text);
                if (parameter.IsReference)
                    _refParameters.Add(parameter.Identifier.Text);
            }
            _scopes.Add(parameters);

            foreach (SyntaxNode node in OwnNodes(function.Body!))
            {
                switch (node)
                {
                    case AssignmentExpressionSyntax assignment:
                        _assigned.TryAdd(assignment.IdentifierToken.Text, assignment.Span.Start);
                        break;
                    case ReferenceExpressionSyntax { Target: var target } when PathOf(target) is { } path:
                        _passedByRef.TryAdd(path, target.Span.Start);
                        break;
                }
            }
            foreach (SyntaxNode nested in NestedFunctions(function.Body!))
            {
                _nestedFunctions.Add(nested);
                foreach (AssignmentExpressionSyntax assignment in nested.DescendantsAndSelf()
                             .OfType<AssignmentExpressionSyntax>())
                    _closureAssigned.TryAdd(assignment.IdentifierToken.Text, assignment.Span.Start);
            }

            if (function.Body is CompilationUnitSyntax unit)
                Statements(unit.Statements, unit.Span.End);
            else if (function.Body is StatementSyntax statement)
                Statement(statement);
            else if (function.Body is ExpressionSyntax expression)
                Expression(expression);
        }

        // ------------------------------------------------------------------------ regions

        /// <summary>Records what <paramref name="narrowings"/> establish over <paramref name="region"/>.</summary>
        private void Narrow(IEnumerable<Narrowing> narrowings, SyntaxNode region)
        {
            foreach (Narrowing narrowing in narrowings)
            {
                string? path = PathOf(narrowing.Target);
                if (FirstInterference(region, path ?? string.Empty) is { } interference && path is not null)
                {
                    Lose(narrowing, path, region.Span, Assignment(interference));
                    continue;
                }
                Add(narrowing, path, region.Span);
            }
        }

        private void Add(Narrowing narrowing, string? path, TextSpan region)
        {
            if (region.Length == 0)
                return;
            if (path is null)
            {
                Lose(narrowing, null, region,
                    "it is " + narrowing.Target switch
                    {
                        IndexExpressionSyntax => "an element, which can change behind the compiler's back",
                        CallExpressionSyntax => "a call, which gives a new value each time",
                        _ => "a member, which can change behind the compiler's back"
                    } + Advice(narrowing));
                return;
            }
            if (Refusal(path) is { } reason)
            {
                Lose(narrowing, path, region, reason + Advice(narrowing));
                return;
            }
            // A closure inside the region may run after the function assigns the variable again.
            List<TextSpan> excluded = [];
            if (!path.StartsWith("this.", StringComparison.Ordinal) && _assigned.ContainsKey(path))
            {
                excluded.AddRange(_nestedFunctions.Select(nested => nested.Span)
                    .Where(span => span.Start >= region.Start && span.End <= region.End));
            }
            analysis._facts.Add(new FletNarrowingFact(path, region, narrowing.TypeName, narrowing.Test, excluded));
            foreach (TextSpan span in excluded)
            {
                analysis._lost.Add(new FletLostNarrowing(path, span, narrowing.Test,
                    $"a closure can run after line {analysis.LineOf(_assigned[path])} assigns it"));
            }
        }

        private void Lose(Narrowing narrowing, string? path, TextSpan region, string reason)
        {
            if (region.Length == 0)
                return;
            string key = path ?? KeyOf(narrowing.Target);
            analysis._lost.Add(new FletLostNarrowing(key, region, narrowing.Test, reason));
        }

        private string KeyOf(ExpressionSyntax target) =>
            analysis._text is null ? target.Kind.ToString() : FletNarrowingAnalysis.KeyOf(target, analysis._text);

        /// <summary>Why a path cannot narrow in this function at all, or null when it can.</summary>
        private string? Refusal(string path)
        {
            if (topLevel)
                return "it is a top-level variable, which any function or event handler can assign";
            if (path.StartsWith("this.", StringComparison.Ordinal))
            {
                return _passedByRef.TryGetValue(path, out int byRef)
                    ? $"line {analysis.LineOf(byRef)} passes it by ref"
                    : null;
            }
            if (!_scopes.Any(scope => scope.Contains(path)))
            {
                return function.Node is AnonymousFunctionExpressionSyntax
                    ? "it belongs to an enclosing function, which can assign it"
                    : "it is not a local or a parameter: another function or an event handler can assign it";
            }
            if (_refParameters.Contains(path))
                return "it is a ref parameter, which another reference can assign";
            if (_passedByRef.TryGetValue(path, out int passed))
                return $"line {analysis.LineOf(passed)} passes it by ref";
            if (_closureAssigned.TryGetValue(path, out int closure))
                return $"the closure at line {analysis.LineOf(closure)} assigns it";
            return null;
        }

        private static string Advice(Narrowing narrowing) =>
            narrowing.TypeName is { } type
                ? $"; bind a name: if ({ExpressionText(narrowing.Target)} is {Bare(type)} {Suggested(type)})"
                : string.Empty;

        private static string ExpressionText(ExpressionSyntax expression) => expression switch
        {
            NameExpressionSyntax name => name.IdentifierToken.Text,
            MemberAccessExpressionSyntax member when PathOf(member) is { } path => path,
            _ => "value"
        };

        private static string Bare(string type) => type.EndsWith('?') ? type[..^1] : type;

        private static string Suggested(string type)
        {
            string bare = Bare(type);
            string last = bare[(bare.LastIndexOf('.') + 1)..];
            int generic = last.IndexOf('<');
            if (generic > 0)
                last = last[..generic];
            return last.Length == 0 ? "it" : char.ToLowerInvariant(last[0]) + last[1..];
        }

        private string Assignment(SyntaxNode interference) =>
            interference switch
            {
                ReferenceExpressionSyntax reference => $"line {analysis.LineOf(reference.Span.Start)} passes it by ref",
                AssignmentExpressionSyntax or MemberAssignmentExpressionSyntax =>
                    $"line {analysis.LineOf(interference.Span.Start)} assigns it",
                _ => $"line {analysis.LineOf(interference.Span.Start)} declares another variable of that name"
            };

        /// <summary>
        /// The first node in <paramref name="region"/> that assigns <paramref name="path"/>, passes it by ref, or
        /// declares a name that shadows it; null when there is none.
        /// </summary>
        private static SyntaxNode? FirstInterference(SyntaxNode region, string path)
        {
            if (path.Length == 0)
                return null;
            bool member = path.StartsWith("this.", StringComparison.Ordinal);
            string field = member ? path["this.".Length..] : path;
            foreach (SyntaxNode node in region.DescendantsAndSelf())
            {
                bool interferes = node switch
                {
                    AssignmentExpressionSyntax assignment => !member && assignment.IdentifierToken.Text == field,
                    MemberAssignmentExpressionSyntax assignment => member && PathOf(assignment.Target) == path,
                    ReferenceExpressionSyntax reference => PathOf(reference.Target) == path,
                    VariableDeclarationSyntax declaration => !member && declaration.Identifier.Text == field,
                    ParameterSyntax parameter => !member && parameter.Identifier.Text == field,
                    ForStatementSyntax loop => !member &&
                        (loop.Identifier.Text == field || loop.GetValueIdentifier()?.Text == field),
                    MatchBindingPatternSyntax binding => !member && binding.Identifier.Text == field,
                    TypePatternSyntax pattern => !member && pattern.Identifier.Text == field,
                    IsExpressionSyntax { BindingIdentifier: { } binding } => !member && binding.Text == field,
                    _ => false
                };
                if (interferes)
                    return node;
            }
            return null;
        }

        // ------------------------------------------------------------------------ walk

        private void Statement(StatementSyntax statement)
        {
            switch (statement)
            {
                case BlockStatementSyntax block:
                    Statements(block.Statements, block.Span.End);
                    break;
                case IfStatementSyntax conditional:
                    Expression(conditional.Condition);
                    Narrow(WhenTrue(conditional.Condition), conditional.ThenStatement);
                    Statement(conditional.ThenStatement);
                    if (conditional.ElseStatement is { } elseStatement)
                    {
                        Narrow(WhenFalse(conditional.Condition), elseStatement);
                        Statement(elseStatement);
                    }
                    break;
                case WhileStatementSyntax loop:
                    Expression(loop.Condition);
                    // The condition is tested again after the body, so the body must leave the variable alone.
                    Narrow(WhenTrue(loop.Condition), loop.Body);
                    Statement(loop.Body);
                    break;
                case ForStatementSyntax loop:
                    Expression(loop.Collection);
                    // for (item in x?): x is not null in the body, as in `if (x != null)`. Over a Result operand the
                    // fact removes nothing, so the compiler's choice between the two readings of `?` does not matter here.
                    if (loop.AwaitKeyword is null && loop.Collection is ResultPropagationExpressionSyntax
                        { Expression: var source } && PathOf(source) is { } sourcePath &&
                        sourcePath != loop.Identifier.Text && sourcePath != loop.GetValueIdentifier()?.Text)
                    {
                        Narrow([new Narrowing(source, null, loop.Collection.Span)], loop.Body);
                    }
                    _scopes.Add(loop.GetValueIdentifier() is { } value
                        ? new HashSet<string>(StringComparer.Ordinal) { loop.Identifier.Text, value.Text }
                        : new HashSet<string>(StringComparer.Ordinal) { loop.Identifier.Text });
                    Statement(loop.Body);
                    _scopes.RemoveAt(_scopes.Count - 1);
                    break;
                case VariableDeclarationSyntax declaration:
                    if (declaration.Initializer is not null)
                        Expression(declaration.Initializer);
                    _scopes[^1].Add(declaration.Identifier.Text);
                    break;
                case UsingStatementSyntax usingStatement:
                    Statement(usingStatement.Declaration);
                    Statement(usingStatement.Body);
                    break;
                case TryStatementSyntax attempt:
                    Statement(attempt.TryBody);
                    foreach (CatchClauseSyntax clause in attempt.CatchClauses)
                    {
                        _scopes.Add(new HashSet<string>(StringComparer.Ordinal) { clause.ErrorParameter.Identifier.Text });
                        Statement(clause.Body);
                        _scopes.RemoveAt(_scopes.Count - 1);
                    }
                    if (attempt.FinallyClause is { } finallyClause)
                        Statement(finallyClause.Body);
                    break;
                case MatchStatementSyntax match:
                    Expression(match.Subject);
                    foreach (MatchArmSyntax arm in match.Arms)
                        Arm(arm);
                    break;
                case FunctionDeclarationSyntax local:
                    _scopes[^1].Add(local.Identifier.Text);
                    break;
                default:
                    Children(statement);
                    break;
            }
        }

        private void Statements(IReadOnlyList<StatementSyntax> statements, int blockEnd)
        {
            _scopes.Add(new HashSet<string>(StringComparer.Ordinal));
            for (int index = 0; index < statements.Count; index++)
            {
                Statement(statements[index]);
                foreach (Narrowing narrowing in AfterStatement(statements[index]))
                {
                    string? path = PathOf(narrowing.Target);
                    int start = statements[index].Span.End;
                    int end = blockEnd;
                    SyntaxNode? cut = null;
                    for (int next = index + 1; next < statements.Count && path is not null; next++)
                    {
                        if (FirstInterference(statements[next], path) is { } interference)
                        {
                            end = statements[next].Span.Start;
                            cut = interference;
                            break;
                        }
                    }
                    Add(narrowing, path, TextSpan.FromBounds(start, Math.Max(start, end)));
                    if (cut is not null)
                        Lose(narrowing, path, TextSpan.FromBounds(end, blockEnd), Assignment(cut));
                }
            }
            _scopes.RemoveAt(_scopes.Count - 1);
        }

        private void Arm(MatchArmSyntax arm)
        {
            HashSet<string> bindings = new(StringComparer.Ordinal);
            if (arm.VariantPattern is { } pattern)
            {
                foreach (SyntaxNode node in pattern.DescendantsAndSelf())
                {
                    if (node is MatchBindingPatternSyntax binding)
                        bindings.Add(binding.Identifier.Text);
                    else if (node is TypePatternSyntax { Discards: false } typed)
                        bindings.Add(typed.Identifier.Text);
                    else if (node is RecordFieldPatternSyntax { Pattern: null } field)
                        bindings.Add(field.FieldName.Text);
                }
            }
            _scopes.Add(bindings);
            if (arm.Body is not null)
                Statement(arm.Body);
            if (arm.Value is not null)
                Expression(arm.Value);
            _scopes.RemoveAt(_scopes.Count - 1);
        }

        private void Expression(ExpressionSyntax expression)
        {
            switch (expression)
            {
                case AnonymousFunctionExpressionSyntax:
                    // Analyzed as a function of its own.
                    break;
                case BinaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.AmpersandAmpersandToken } both:
                    Expression(both.Left);
                    Narrow(WhenTrue(both.Left), both.Right);
                    Expression(both.Right);
                    break;
                case BinaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.PipePipeToken } either:
                    Expression(either.Left);
                    Narrow(WhenFalse(either.Left), either.Right);
                    Expression(either.Right);
                    break;
                case IfExpressionSyntax conditional:
                    Expression(conditional.Condition);
                    Narrow(WhenTrue(conditional.Condition), conditional.ThenExpression);
                    Expression(conditional.ThenExpression);
                    Narrow(WhenFalse(conditional.Condition), conditional.ElseExpression);
                    Expression(conditional.ElseExpression);
                    break;
                case MatchExpressionSyntax match:
                    Expression(match.Subject);
                    foreach (MatchArmSyntax arm in match.Arms)
                        Arm(arm);
                    break;
                default:
                    Children(expression);
                    break;
            }
        }

        private void Children(SyntaxNode node)
        {
            foreach (SyntaxNode child in node.GetChildren())
            {
                if (IsFunction(child))
                    continue;
                if (child is StatementSyntax statement)
                    Statement(statement);
                else if (child is ExpressionSyntax expression)
                    Expression(expression);
                else
                    Children(child);
            }
        }
    }
}
