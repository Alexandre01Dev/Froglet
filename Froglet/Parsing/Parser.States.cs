using Froglet.Lexing;
using Froglet.Syntax;

namespace Froglet.Parsing;

/// <summary>
/// A component's state in a <c>.fletx</c> file (LILYFRAME_FLETX_MOSS_PLAN.md §2.3). The lexer writes
/// <c>state count = 0;</c> as <c>const count__s = __ui.sg_new(); var count = 0;</c> and marks the <c>var</c>
/// (<see cref="FletStateMarker"/>); the parser then knows the name in its block, and:
/// <list type="bullet">
/// <item>a read of it is <c>if (__ui.sg_t(count__s)) count else count</c>: the value, the read told to the observer
/// that runs (an expression of the variable's own type, with no generic function, which the C backend refuses);</item>
/// <item>a statement that assigns it is <c>{ count = …; __ui.sg_w(count__s); }</c>: what read it runs again.</item>
/// </list>
/// </summary>
internal sealed partial class Parser
{
    /// <summary>The states visible in each open block, innermost last; null in a file that is not a <c>.fletx</c>.</summary>
    private List<Dictionary<string, FletStateMarker>>? _stateScopes;

    /// <summary>Assignments to a state that no statement has wrapped yet.</summary>
    private readonly Dictionary<AssignmentExpressionSyntax, string> _stateAssignments = new(ReferenceEqualityComparer.Instance);

    private void InitializeStates()
    {
        if (Lexer.IsMarkupFile(_source.FilePath))
            _stateScopes = [new Dictionary<string, FletStateMarker>(StringComparer.Ordinal)];
    }

    private void EnterStateScope() => _stateScopes?.Add(new Dictionary<string, FletStateMarker>(StringComparer.Ordinal));

    private void LeaveStateScope()
    {
        if (_stateScopes is { Count: > 1 })
            _stateScopes.RemoveAt(_stateScopes.Count - 1);
    }

    private bool TryGetState(string name, out FletStateMarker marker)
    {
        marker = FletStateMarker.Raw;
        if (_stateScopes is null)
            return false;
        for (int index = _stateScopes.Count - 1; index >= 0; index--)
        {
            if (_stateScopes[index].TryGetValue(name, out marker))
                return true;
        }
        return false;
    }

    /// <summary>A variable was declared: a state is remembered, another name must not hide a state.</summary>
    private void DeclareInStateScope(SyntaxToken? keyword, SyntaxToken identifier)
    {
        if (_stateScopes is null || identifier.Text.Length == 0)
            return;
        if (keyword?.Value is FletStateMarker marker && marker != FletStateMarker.Raw)
        {
            _stateScopes[^1][identifier.Text] = marker;
            return;
        }
        ReportIfHidesState(identifier);
    }

    private void ReportIfHidesState(SyntaxToken identifier)
    {
        if (_stateScopes is not null && TryGetState(identifier.Text, out _))
        {
            Diagnostics.Report("FLET1931",
                $"'{identifier.Text}' is a state here: another variable or parameter cannot take its name.",
                _source, identifier.Span);
        }
    }

    /// <summary>A name read: a state's read is told to the observer that runs.</summary>
    private ExpressionSyntax ReadName(SyntaxToken token)
    {
        NameExpressionSyntax name = new(token);
        if (_stateScopes is null || token.Kind != SyntaxKind.IdentifierToken || token.Value is FletStateMarker ||
            !TryGetState(token.Text, out FletStateMarker marker) || IsAssignmentOperator(Current.Kind))
        {
            return name;
        }
        return new IfExpressionSyntax(
            Glue(token, SyntaxKind.IfKeyword, "if"),
            Glue(token, SyntaxKind.OpenParenthesisToken, "("),
            UiCall(token, marker == FletStateMarker.Derived ? "sg_d" : "sg_t"),
            Glue(token, SyntaxKind.CloseParenthesisToken, ")"),
            name,
            Glue(token, SyntaxKind.ElseKeyword, "else"),
            new NameExpressionSyntax(token));
    }

    /// <summary>An assignment was parsed: one to a state waits for its statement.</summary>
    private void NoteStateAssignment(AssignmentExpressionSyntax assignment)
    {
        SyntaxToken identifier = assignment.IdentifierToken;
        if (_stateScopes is null || identifier.Value is FletStateMarker || !TryGetState(identifier.Text, out FletStateMarker marker))
            return;
        if (marker == FletStateMarker.Derived)
        {
            Diagnostics.Report("FLET1932", $"'{identifier.Text}' is a derived value: it is computed, never assigned.",
                _source, identifier.Span);
            return;
        }
        _stateAssignments[assignment] = identifier.Text;
    }

    /// <summary>An expression statement: one that assigns a state also says the state changed.</summary>
    private StatementSyntax WrapStateAssignment(ExpressionStatementSyntax statement)
    {
        if (statement.Expression is not AssignmentExpressionSyntax assignment ||
            !_stateAssignments.Remove(assignment, out string? _))
        {
            return statement;
        }
        SyntaxToken at = assignment.IdentifierToken;
        return new BlockStatementSyntax(
            Glue(at, SyntaxKind.OpenBraceToken, "{"),
            [statement, new ExpressionStatementSyntax(UiCall(at, "sg_w"))],
            Glue(at, SyntaxKind.CloseBraceToken, "}"));
    }

    /// <summary>At the end of the file: a state assigned inside an expression was never told to its readers.</summary>
    private void ReportUnwrappedStateAssignments()
    {
        foreach ((AssignmentExpressionSyntax assignment, string name) in _stateAssignments)
        {
            Diagnostics.Report("FLET1933",
                $"The state '{name}' is assigned inside an expression: assign it in a statement of its own " +
                "(a function written with '=>' takes a block: fun(e: Event) { " + name + " = …; }).",
                _source, assignment.IdentifierToken.Span);
        }
        _stateAssignments.Clear();
    }

    /// <summary><c>__ui.function(name__s)</c> for the state named by <paramref name="state"/>.</summary>
    private CallExpressionSyntax UiCall(SyntaxToken state, string function) => new(
        new MemberAccessExpressionSyntax(
            new NameExpressionSyntax(Glue(state, SyntaxKind.IdentifierToken, "__ui")),
            Glue(state, SyntaxKind.DotToken, "."),
            Glue(state, SyntaxKind.IdentifierToken, function)),
        Glue(state, SyntaxKind.OpenParenthesisToken, "("),
        [new NameExpressionSyntax(Glue(state, SyntaxKind.IdentifierToken, state.Text + FletStateMarkers.IdSuffix))],
        Glue(state, SyntaxKind.CloseParenthesisToken, ")"));

    /// <summary>A token the parser adds, placed at <paramref name="at"/> and kept inside the file.</summary>
    private SyntaxToken Glue(SyntaxToken at, SyntaxKind kind, string text) =>
        new(kind, Math.Max(0, Math.Min(at.Position, _source.Length - text.Length)), text);
}
