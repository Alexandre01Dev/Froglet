using System.Collections.Immutable;
using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// Reference safety without lifetimes (LILYFRAME_PLAN.md, Part F1): a <c>ref</c> never outlives the call or the
/// function that lent it, and no call receives two references that may alias.
/// </summary>
/// <remarks>
/// <para>
/// A <c>ref</c> is only ever created at a call argument or at a <c>ref var</c> alias, and every ordinary read of a
/// ref yields its value, so a reference cannot reach a field, a record, a collection, a global or a return through a
/// value. What is left to check is done here, by the semantic checker alone; the VM, the IL tier and the C backend
/// keep their representations:
/// </para>
/// <list type="bullet">
/// <item><c>FLET1211</c> — <c>ref</c> written where the reference would be stored or returned
/// (<c>return ref x</c>, <c>var y = ref x</c>, <c>this.f = ref x</c>, <c>[ref x]</c>). A closure capture is
/// <c>FLET1287</c>, a ref alias outside a function <c>FLET1228</c>.</item>
/// <item><c>FLET1232</c> — one call receives two references to the same storage, or to two elements of one
/// collection whose indices are not distinct constants.</item>
/// <item><c>FLET1239</c> — one call receives a reference into a container together with the container itself
/// (by ref, by value through an element, or as the receiver), so the callee could resize or replace what the
/// reference points into.</item>
/// <item><c>FLET1241</c> — a function resizes or replaces a container while a <c>ref var</c> alias into it is
/// still used afterwards.</item>
/// </list>
/// <para>
/// Calls to C# host bindings are exempt from the aliasing rules: the generated bridge copies each distinct target
/// into one cell and writes it back once, which defines aliasing for them. What the checker cannot see — a callee
/// reaching the same storage through a global, a closure, or a second variable holding the same object — is left to
/// the backends, which keep a collection-element reference as a (collection, index) handle checked on each access
/// and keep an object alive while a reference to one of its fields exists.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    // Built on first use: the static initializers of two partial files run in no guaranteed order.
    private static HashSet<string>? _structuralCollectionMembers;

    /// <summary>
    /// The members that resize a collection. A ref alias to an element must not be used after one of them runs on
    /// its collection. Built from the read-only view rule (one list of what mutates), plus the Deque and
    /// PriorityQueue members that have no view yet.
    /// </summary>
    private static HashSet<string> StructuralCollectionMembers => _structuralCollectionMembers ??= new(
        MutatingListMembers.Concat(MutatingMapMembers).Concat(["pushBack", "pushFront", "popBack", "popFront", "push"]),
        StringComparer.Ordinal);

    private readonly Dictionary<VariableSymbol, RefPath?> _referenceAliasTargets = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SourceModule> _modulesWithReferenceAliases = [];
    private readonly HashSet<(string Code, string File, int Start, int Length, string Message)>
        _reportedReferenceDiagnostics = [];
    private readonly Dictionary<SourceModule, Dictionary<ReferenceExpressionSyntax, RefEscapeSite>> _referenceEscapeSites = [];

    // ---------------------------------------------------------------------------------------------------------------
    // Access paths shared by the call-site rule (resolved against compiler symbols) and the alias-lifetime rule
    // (resolved against the syntax pass's own bindings).
    // ---------------------------------------------------------------------------------------------------------------

    private abstract record RefSelector;

    private sealed record RefFieldSelector(string Name) : RefSelector;

    /// <summary>An index; <paramref name="Constant"/> is a long or a string literal, or null when unknown.</summary>
    private sealed record RefIndexSelector(object? Constant, string Text) : RefSelector;

    /// <summary>A storage location: a root variable followed by fields and indices.</summary>
    private sealed record RefPath(object Root, ImmutableArray<RefSelector> Selectors, string Display)
    {
        public RefPath Append(RefSelector selector, string display) => new(Root, Selectors.Add(selector), display);
    }

    /// <summary>A compiler variable, identified the same way however often it is looked up.</summary>
    private readonly record struct RefSymbolRoot(VariableStorage Storage, int Slot, FunctionBuilder? Owner);

    /// <summary>A name the compiler does not hold as a variable: a field reached implicitly, a type, a module.</summary>
    private readonly record struct RefNamedRoot(string Name);

    private enum RefOverlap
    {
        Disjoint,
        Same,
        FirstContainsSecond,
        SecondContainsFirst
    }

    private static RefOverlap CompareReferencePaths(RefPath first, RefPath second, out bool certain)
    {
        certain = true;
        if (!Equals(first.Root, second.Root))
            return RefOverlap.Disjoint;
        int common = Math.Min(first.Selectors.Length, second.Selectors.Length);
        for (int index = 0; index < common; index++)
        {
            RefSelector left = first.Selectors[index];
            RefSelector right = second.Selectors[index];
            switch (left, right)
            {
                case (RefFieldSelector leftField, RefFieldSelector rightField):
                    if (leftField.Name != rightField.Name)
                        return RefOverlap.Disjoint;
                    break;
                case (RefIndexSelector leftIndex, RefIndexSelector rightIndex):
                    if (leftIndex.Constant is not null && rightIndex.Constant is not null)
                    {
                        if (AreDistinctIndexConstants(leftIndex.Constant, rightIndex.Constant))
                            return RefOverlap.Disjoint;
                        if (!Equals(leftIndex.Constant, rightIndex.Constant))
                            certain = false;
                    }
                    else if (leftIndex.Text != rightIndex.Text)
                    {
                        certain = false;
                    }
                    break;
                default:
                    certain = false;
                    break;
            }
        }
        if (first.Selectors.Length == second.Selectors.Length)
            return RefOverlap.Same;
        return first.Selectors.Length < second.Selectors.Length
            ? RefOverlap.FirstContainsSecond
            : RefOverlap.SecondContainsFirst;
    }

    /// <summary>
    /// Two constant indices are distinct when they differ and, for integers, have the same sign: a negative index
    /// counts from the end, so <c>list[-1]</c> and <c>list[2]</c> may name the same element.
    /// </summary>
    private static bool AreDistinctIndexConstants(object left, object right) => (left, right) switch
    {
        (long a, long b) => a != b && a < 0 == b < 0,
        (string a, string b) => !string.Equals(a, b, StringComparison.Ordinal),
        _ => true
    };

    private static object? GetConstantIndex(ExpressionSyntax index) => index switch
    {
        ParenthesizedExpressionSyntax parenthesized => GetConstantIndex(parenthesized.Expression),
        LiteralExpressionSyntax { Value: long or string } literal => literal.Value,
        UnaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.MinusToken, Operand: LiteralExpressionSyntax { Value: long value } } =>
            -value,
        _ => null
    };

    private static ExpressionSyntax UnwrapParentheses(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
            expression = parenthesized.Expression;
        return expression;
    }

    private string SourceTextOf(SyntaxNode node) => _currentModule.Source.SyntaxTree.Text.GetText(node.Span);

    /// <summary>The access path of an expression, given how its root name resolves; null when it is not a path.</summary>
    private RefPath? ResolveReferencePath(ExpressionSyntax expression, Func<NameExpressionSyntax, RefPath> resolveName)
    {
        expression = UnwrapParentheses(expression);
        switch (expression)
        {
            case NameExpressionSyntax name:
                return resolveName(name);
            case MemberAccessExpressionSyntax { IsSafe: false } member:
                return ResolveReferencePath(member.Receiver, resolveName)?.Append(
                    new RefFieldSelector(member.NameToken.Text),
                    SourceTextOf(member));
            case IndexExpressionSyntax { IsSafe: false } index:
                return ResolveReferencePath(index.Receiver, resolveName)?.Append(
                    new RefIndexSelector(GetConstantIndex(index.Index), SourceTextOf(index.Index)),
                    SourceTextOf(index));
            default:
                return null;
        }
    }

    private void ReportReferenceSafety(
        string code,
        string message,
        TextSpan span,
        string? help = null,
        IReadOnlyList<string>? notes = null,
        IReadOnlyList<FletDiagnosticFix>? fixes = null)
    {
        SourceText text = _currentModule.Source.SyntaxTree.Text;
        if (!_reportedReferenceDiagnostics.Add((code, text.FilePath, span.Start, span.Length, message)))
            return;
        TextPosition position = text.GetPosition(Math.Clamp(span.Start, 0, text.Length));
        _diagnostics.AddRange([
            new Diagnostic(code, message, text.FilePath, span, position)
            {
                Help = help,
                Notes = notes ?? Array.Empty<string>(),
                Fixes = fixes ?? Array.Empty<FletDiagnosticFix>()
            }
        ]);
    }

    private int LineOf(SyntaxNode node) =>
        _currentModule.Source.SyntaxTree.Text.GetPosition(Math.Clamp(node.Span.Start, 0,
            _currentModule.Source.SyntaxTree.Text.Length)).Line;

    // ---------------------------------------------------------------------------------------------------------------
    // Compile-time hooks: ref aliases and the call-site aliasing rule (FLET1232, FLET1239).
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Looks a name up without capturing it into a closure, unlike <c>TryLookupVariable</c>.</summary>
    private bool TryPeekVariable(string name, out VariableSymbol? symbol)
    {
        for (int index = _scopes.Count - 1; index >= 0; index--)
        {
            if (_scopes[index].TryGetValue(name, out symbol))
                return true;
        }
        symbol = null;
        return false;
    }

    private RefPath ResolveCompilerName(NameExpressionSyntax name)
    {
        string text = name.IdentifierToken.Text;
        if (!TryPeekVariable(text, out VariableSymbol? symbol) || symbol is null)
            return new RefPath(new RefNamedRoot(text), [], text);
        if (_referenceAliasTargets.TryGetValue(symbol, out RefPath? target) && target is not null)
            return target;
        return new RefPath(new RefSymbolRoot(symbol.Storage, symbol.Slot, symbol.Owner), [], text);
    }

    /// <summary>The storage a <c>ref var</c> initializer names, resolved before the alias itself is in scope.</summary>
    private RefPath? ResolveReferenceAliasTarget(ExpressionSyntax initializer) =>
        ResolveReferencePath(initializer, ResolveCompilerName);

    /// <summary>Remembers what a ref alias names, so a call that passes it is compared with what it points to.</summary>
    private void RegisterReferenceAlias(VariableSymbol alias, RefPath? target)
    {
        _referenceAliasTargets[alias] = target;
        _modulesWithReferenceAliases.Add(_currentModule.Source);
    }

    private sealed record RefArgument(ExpressionSyntax Syntax, RefPath Path, bool IsReference, bool IsReceiver);

    /// <summary>
    /// Refuses a call to a Froglet function, method, constructor or function value that would receive two references
    /// that may alias (<c>FLET1232</c>), or a reference into a container together with that container
    /// (<c>FLET1239</c>).
    /// </summary>
    private void ValidateReferenceArgumentAliasing(CallExpressionSyntax call)
    {
        if (!call.Arguments.Any(argument => UnwrapNamedArgument(argument) is ReferenceExpressionSyntax))
            return;

        List<RefArgument> arguments = [];
        if (call.Target is MemberAccessExpressionSyntax member &&
            ResolveReferencePath(member.Receiver, ResolveCompilerName) is { } receiverPath)
        {
            arguments.Add(new RefArgument(member.Receiver, receiverPath, IsReference: false, IsReceiver: true));
        }
        foreach (ExpressionSyntax argument in call.Arguments)
        {
            ExpressionSyntax value = UnwrapNamedArgument(argument);
            bool isReference = value is ReferenceExpressionSyntax;
            ExpressionSyntax target = value is ReferenceExpressionSyntax reference ? reference.Target : value;
            if (ResolveReferencePath(target, ResolveCompilerName) is { } path)
                arguments.Add(new RefArgument(value, path, isReference, IsReceiver: false));
        }

        for (int second = 1; second < arguments.Count; second++)
        {
            for (int first = 0; first < second; first++)
            {
                if (ReportAliasingArguments(arguments[first], arguments[second]))
                    break;
            }
        }
    }

    private static ExpressionSyntax UnwrapNamedArgument(ExpressionSyntax argument) =>
        argument is NamedArgumentSyntax named ? named.Expression : argument;

    private bool ReportAliasingArguments(RefArgument first, RefArgument second)
    {
        if (!first.IsReference && !second.IsReference)
            return false;
        RefOverlap overlap = CompareReferencePaths(first.Path, second.Path, out bool certain);
        if (overlap == RefOverlap.Disjoint)
            return false;

        string firstText = SourceTextOf(first.Syntax);
        string secondText = SourceTextOf(second.Syntax);
        const string aliasingHelp =
            "A call cannot receive two references that may alias: pass one of them by value, or copy one into a " +
            "local, make the call, and write the local back.";
        const string containerHelp =
            "Pass the index or the key instead of a reference to the element, or copy the element into a local, " +
            "make the call, and write the local back.";

        if (first.IsReference && second.IsReference)
        {
            if (overlap == RefOverlap.Same)
            {
                string message = certain
                    ? firstText == secondText
                        ? $"'{secondText}' is passed twice: a call cannot receive two references to the same storage."
                        : $"'{firstText}' and '{secondText}' both refer to '{first.Path.Display}': a call cannot " +
                          "receive two references to the same storage."
                    : $"'{firstText}' and '{secondText}' may refer to the same element: their indices are not " +
                      "distinct constants, and a call cannot receive two references that may alias.";
                ReportReferenceSafety("FLET1232", message, second.Syntax.Span, aliasingHelp);
                return true;
            }

            (RefArgument container, RefArgument element) = overlap == RefOverlap.FirstContainsSecond
                ? (first, second)
                : (second, first);
            ReportReferenceSafety(
                "FLET1239",
                $"'{SourceTextOf(element.Syntax)}' points into '{container.Path.Display}', which this call also " +
                "receives by ref: the callee could replace it and leave the reference pointing at stale storage.",
                second.Syntax.Span,
                containerHelp);
            return true;
        }

        // One by-value argument (or the receiver) and one reference. The callee holds the value's object, so a
        // reference to one of its own fields stays valid; anything deeper or through an index can be resized or
        // replaced from the value it was given.
        RefArgument byValue = first.IsReference ? second : first;
        RefArgument byReference = first.IsReference ? first : second;
        RefOverlap fromValue = CompareReferencePaths(byValue.Path, byReference.Path, out _);
        if (fromValue != RefOverlap.FirstContainsSecond)
            return false;
        int depth = byReference.Path.Selectors.Length - byValue.Path.Selectors.Length;
        if (depth == 1 && byReference.Path.Selectors[^1] is RefFieldSelector)
            return false;

        string holder = byValue.IsReceiver
            ? $"'{byValue.Path.Display}', the receiver of this call"
            : $"'{byValue.Path.Display}', which this call also receives";
        ReportReferenceSafety(
            "FLET1239",
            $"'{SourceTextOf(byReference.Syntax)}' points into {holder}: the callee could resize or replace what " +
            "the reference points into and leave it pointing at stale storage.",
            byReference.Syntax.Span,
            containerHelp);
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // FLET1211: a ref written where the reference would be stored or returned.
    // ---------------------------------------------------------------------------------------------------------------

    private enum RefEscapeKind
    {
        Return,
        LocalVariable,
        GlobalVariable,
        Field,
        Assignment,
        Collection
    }

    /// <summary>Where a <c>ref</c> would escape to; <paramref name="Target"/> names the assigned storage.</summary>
    private sealed record RefEscapeSite(
        RefEscapeKind Kind,
        string? Name,
        VariableDeclarationSyntax? Declaration,
        SyntaxNode? Target = null);

    /// <summary>
    /// Reports a <c>ref</c> expression met outside a ref argument or a ref alias initializer: <c>FLET1211</c> where
    /// the reference would be stored or returned, the general <c>FLET1233</c> anywhere else.
    /// </summary>
    private void ReportMisplacedReference(ReferenceExpressionSyntax reference)
    {
        if (!GetReferenceEscapeSites().TryGetValue(reference, out RefEscapeSite? site))
        {
            Report("FLET1233", "The 'ref' modifier is only valid for a ref function argument.", reference.RefKeyword.Span);
            return;
        }

        string target = SourceTextOf(reference.Target);
        string? name = site.Target is { } assigned ? SourceTextOf(assigned) : site.Name;
        FletDiagnosticFix copy = new(
            site.Kind == RefEscapeKind.Return ? "Return the value" : "Copy the value",
            [new FletDiagnosticEdit(
                _currentModule.Source.SyntaxTree.Text.FilePath,
                TextSpan.FromBounds(reference.RefKeyword.Span.Start, reference.Target.Span.Start),
                string.Empty)]);
        List<FletDiagnosticFix> fixes = [copy];
        (string message, string help) = site.Kind switch
        {
            RefEscapeKind.Return => (
                "A ref cannot be returned: the reference would outlive the call that lent it.",
                $"Return the value of '{target}' instead; a caller that passed it by ref already sees every write."),
            RefEscapeKind.LocalVariable => (
                $"A ref cannot be stored in variable '{name}': a variable holds a value, not a reference.",
                $"Declare a ref alias ('ref var {name} = {target}') to name the same storage inside this " +
                "function, or drop 'ref' to copy the value."),
            RefEscapeKind.GlobalVariable => (
                $"A ref cannot be stored in global '{name}': a global outlives every call.",
                "Drop 'ref' to copy the value, or pass the storage by ref to each function that writes it."),
            RefEscapeKind.Field => (
                $"A ref cannot be stored in field '{name}': an object outlives the call that lent the reference.",
                "Drop 'ref' to copy the value, or keep the object that owns the storage instead."),
            RefEscapeKind.Assignment => (
                $"A ref cannot be stored by assignment: '{name}' holds a value, and the reference would outlive " +
                "the call that lent it.",
                "Drop 'ref' to copy the value; a ref alias ('ref var name = target') names storage without storing it."),
            _ => (
                "A ref cannot be stored in a collection: an element outlives the call that lent the reference.",
                "Drop 'ref' to store the value, or store the index or the key that locates the storage.")
        };

        if (site is { Kind: RefEscapeKind.LocalVariable, Declaration: { } declaration } &&
            declaration.Keyword?.Kind != SyntaxKind.ConstKeyword)
        {
            int start = declaration.Keyword?.Span.Start ?? declaration.Type?.Span.Start ?? declaration.Identifier.Span.Start;
            string filePath = _currentModule.Source.SyntaxTree.Text.FilePath;
            fixes.Insert(0, new FletDiagnosticFix(
                "Declare a ref alias",
                [
                    new FletDiagnosticEdit(filePath, new TextSpan(start, 0), "ref "),
                    copy.Edits[0]
                ]));
        }

        ReportReferenceSafety("FLET1211", message, reference.Span, help, fixes: fixes);
    }

    private Dictionary<ReferenceExpressionSyntax, RefEscapeSite> GetReferenceEscapeSites()
    {
        SourceModule module = _currentModule.Source;
        if (_referenceEscapeSites.TryGetValue(module, out Dictionary<ReferenceExpressionSyntax, RefEscapeSite>? sites))
            return sites;
        sites = new Dictionary<ReferenceExpressionSyntax, RefEscapeSite>(ReferenceEqualityComparer.Instance);
        CollectReferenceEscapeSites(module.SyntaxTree.Root, parent: null, insideFunction: false, sites);
        _referenceEscapeSites.Add(module, sites);
        return sites;
    }

    private static void CollectReferenceEscapeSites(
        SyntaxNode node,
        SyntaxNode? parent,
        bool insideFunction,
        Dictionary<ReferenceExpressionSyntax, RefEscapeSite> sites)
    {
        bool childInsideFunction = insideFunction || node is FunctionDeclarationSyntax or ConstructorDeclarationSyntax
            or EventDeclarationSyntax or AnonymousFunctionExpressionSyntax;
        foreach (SyntaxNode child in node.GetChildren())
        {
            if (child is ReferenceExpressionSyntax reference &&
                ClassifyReferenceEscape(reference, node, parent, childInsideFunction) is { } site)
            {
                sites[reference] = site;
            }
            CollectReferenceEscapeSites(child, node, childInsideFunction, sites);
        }
    }

    /// <summary>Where a value written at <paramref name="parent"/> would go; transparent wrappers are not handled.</summary>
    private static RefEscapeSite? ClassifyReferenceEscape(
        ReferenceExpressionSyntax reference,
        SyntaxNode parent,
        SyntaxNode? grandparent,
        bool insideFunction) => parent switch
    {
        ReturnStatementSyntax => new RefEscapeSite(RefEscapeKind.Return, null, null),
        AnonymousFunctionExpressionSyntax function when ReferenceEquals(function.ExpressionBody, reference) =>
            new RefEscapeSite(RefEscapeKind.Return, null, null),
        VariableDeclarationSyntax { IsReference: false } variable when ReferenceEquals(variable.Initializer, reference) =>
            new RefEscapeSite(
                grandparent is ClassDeclarationSyntax
                    ? RefEscapeKind.Field
                    : insideFunction ? RefEscapeKind.LocalVariable : RefEscapeKind.GlobalVariable,
                variable.Identifier.Text,
                variable),
        AssignmentExpressionSyntax assignment when ReferenceEquals(assignment.Expression, reference) =>
            new RefEscapeSite(RefEscapeKind.Assignment, assignment.IdentifierToken.Text, null),
        MemberAssignmentExpressionSyntax member when ReferenceEquals(member.Expression, reference) =>
            new RefEscapeSite(RefEscapeKind.Assignment, null, null, member.Target),
        IndexAssignmentExpressionSyntax index when ReferenceEquals(index.Expression, reference) =>
            new RefEscapeSite(RefEscapeKind.Assignment, null, null, index.Target),
        ListExpressionSyntax or MapEntrySyntax => new RefEscapeSite(RefEscapeKind.Collection, null, null),
        _ => null
    };
}
