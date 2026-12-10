using Froglet.Compilation.Semantics;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation;

/// <summary>
/// Smart casts and flow narrowing (spec §9, "Narrowing"): a name the narrowing analysis proved to be a narrower type at
/// its position is typed as that type. The analysis runs on the original syntax, before the async lowering, and is
/// found again by position, which the lowering keeps.
/// </summary>
/// <remarks>
/// Narrowing only changes what the checker accepts. It emits no instruction and removes none: every typed boundary
/// still checks its value at run time — a field read checks the object's class (FLET2401), a parameter, a return, a
/// field store and a typed declaration their contract — so typed IL and native C never read an object as a class
/// it does not have, even where the static type came from a narrowing.
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private readonly Dictionary<ModuleState, FletNarrowingAnalysis> _narrowingAnalyses = new(ReferenceEqualityComparer.Instance);

    private FletNarrowingAnalysis CurrentNarrowing
    {
        get
        {
            if (!_narrowingAnalyses.TryGetValue(_currentModule, out FletNarrowingAnalysis? analysis))
            {
                analysis = FletNarrowingAnalysis.Analyze(_currentModule.Source.SyntaxTree);
                _narrowingAnalyses[_currentModule] = analysis;
            }
            return analysis;
        }
    }

    /// <summary>The static type of a reference to a variable: its declared type, narrowed where a test proved more.</summary>
    private string GetVariableReferenceType(NameExpressionSyntax name, VariableSymbol? symbol)
    {
        string declared = symbol?.TypeName ?? symbol?.InferredTypeName ?? MarkupConstantType(symbol) ?? FletTypeFacts.Any;
        if (symbol is null || symbol.Storage == VariableStorage.Global || symbol.IsReference || _narrowingSuspended > 0)
            return declared;
        return Narrow(declared, CurrentNarrowing.FindFacts(name.IdentifierToken.Text, name.IdentifierToken.Span.Start));
    }

    /// <summary>The declared type with every fact that holds applied in turn, outermost first.</summary>
    private string Narrow(string declared, IReadOnlyList<FletNarrowingFact> facts)
    {
        // A view stays a view: `e is Boss` through a Read<Entite> proves a Read<Boss>, not a writable Boss.
        bool view = facts.Count > 0 && IsReadType(declared);
        string type = view ? StripRead(declared) : declared;
        foreach (FletNarrowingFact fact in facts)
            type = ApplyNarrowing(type, fact.TypeName);
        return view ? ReadOf(type) : type;
    }

    /// <summary>
    /// The static type of <c>this.field</c>, narrowed when the field is fixed once the object is built — <c>readonly</c>, or
    /// <c>const</c> — and a test proved more.
    /// </summary>
    private string NarrowMemberAccessType(MemberAccessExpressionSyntax memberAccess, string declared)
    {
        if (_narrowingSuspended > 0 || FletNarrowingAnalysis.PathOf(memberAccess) is not { } path ||
            !path.StartsWith("this.", StringComparison.Ordinal) ||
            !IsConstFieldOfThis(memberAccess))
        {
            return declared;
        }
        return Narrow(declared, CurrentNarrowing.FindFacts(path, memberAccess.NameToken.Span.Start));
    }

    private bool IsConstFieldOfThis(MemberAccessExpressionSyntax memberAccess) =>
        TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) && classBuilder is not null &&
        classBuilder.Fields.TryGetValue(memberAccess.NameToken.Text, out FieldBuilder? field) &&
        (field.IsConst || field.IsReadOnly) && !field.IsStatic;

    /// <summary>
    /// What a test establishes about a value declared <paramref name="declared"/>: null (a non-null test) removes
    /// absence; a type narrows to it only when it is narrower than the declared type — `Base` tested `is Hittable`
    /// keeps `Base`, since Froglet has no intersection type to hold both.
    /// </summary>
    private string ApplyNarrowing(string declared, string? tested)
    {
        string value = FletTypeFacts.GetNonNullableTypeName(declared);
        if (tested is null)
            return value;
        bool testedNullable = FletTypeFacts.IsNullableType(tested);
        string target = FletTypeFacts.GetNonNullableTypeName(tested);
        bool keepsNull = testedNullable && FletTypeFacts.IsNullableType(declared);
        if (IsDynamicCastSource(declared))
            return keepsNull || testedNullable ? MakeNullableTypeName(target) : target;
        if (target != value && IsTypeAssignableTo(target, value))
            return keepsNull ? MakeNullableTypeName(target) : target;
        if (IsTypeAssignableTo(value, target))
            return keepsNull ? declared : value;
        return declared;
    }

    /// <summary>
    /// The left side of <c>??</c> as declared, ignoring any narrowing: a `??` written before Froglet narrowed
    /// (`if (value == null) { return; } … value ?? ""`) stays valid, and compiles to exactly the code it compiled
    /// to before, since that code depends on whether the left side is optional.
    /// </summary>
    private string InferCoalescingLeftType(ExpressionSyntax left)
    {
        string narrowed = InferExpressionType(left);
        if (FletTypeFacts.IsNullableType(narrowed))
            return narrowed;
        _narrowingSuspended++;
        try
        {
            // Optional before any narrowing: it stays what it was. Otherwise the narrowed type is the only one
            // there is (`thing.target ?? x`, where only the narrowing gives `thing` a `target`).
            string declared = InferExpressionType(left);
            return FletTypeFacts.IsNullableType(declared) ? declared : narrowed;
        }
        finally
        {
            _narrowingSuspended--;
        }
    }

    /// <summary>Above zero while a type is inferred as if nothing were narrowed: the left side of <c>??</c>.</summary>
    private int _narrowingSuspended;

    /// <summary>
    /// The sentence an error appends when <paramref name="receiver"/> was tested and is not narrowed where it is
    /// used: <c> (`thing` is not narrowed here: line 12 assigns it)</c>; empty otherwise.
    /// </summary>
    private string NarrowingNote(ExpressionSyntax receiver)
    {
        while (receiver is ParenthesizedExpressionSyntax parenthesized)
            receiver = parenthesized.Expression;
        string key = FletNarrowingAnalysis.KeyOf(receiver, _currentModule.Source.SyntaxTree.Text);
        int position = receiver.Span.Start;
        if (key.StartsWith("this.", StringComparison.Ordinal) && receiver is MemberAccessExpressionSyntax member &&
            !IsConstFieldOfThis(member) && CurrentNarrowing.FindFact(key, member.NameToken.Span.Start) is { } fact)
        {
            string advice = fact.TypeName is { } type
                ? $"; bind a name: if ({key} is {FletTypeFacts.GetNonNullableTypeName(type)} " +
                  $"{SuggestedBindingName(type)})"
                : string.Empty;
            return $" (`{key}` is not narrowed here: a var field can change behind the compiler's back, in another " +
                $"method or an event handler{advice})";
        }
        return CurrentNarrowing.FindLost(key, position) is { } lost
            ? $" (`{key}` is not narrowed here: {lost.Reason})"
            : string.Empty;
    }

    private static string SuggestedBindingName(string type)
    {
        string bare = FletTypeFacts.GetNonNullableTypeName(type);
        string last = bare[(bare.LastIndexOf('.') + 1)..];
        int generic = last.IndexOf('<');
        if (generic > 0)
            last = last[..generic];
        return last.Length == 0 ? "it" : char.ToLowerInvariant(last[0]) + last[1..];
    }
}
