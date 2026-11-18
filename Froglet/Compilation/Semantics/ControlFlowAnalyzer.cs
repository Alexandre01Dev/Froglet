using Froglet.Syntax;

namespace Froglet.Compilation.Semantics;

/// <summary>
/// The set of constructor exit states produced by definite-assignment analysis. Each state is the
/// set of required field names initialized on that path; <see cref="Continuing"/> states fall out
/// of the analyzed statements normally while <see cref="Returning"/> states exit through `return`.
/// </summary>
internal sealed record ConstructorFlow(
    IReadOnlyList<HashSet<string>> Continuing,
    IReadOnlyList<HashSet<string>> Returning);

/// <summary>
/// Backend-neutral control-flow analysis over the syntax tree, extracted from the bytecode
/// compiler. The analyzer owns constructor definite-assignment flow and statement-termination
/// facts; it reports no diagnostics and keeps no compiler state, so the bytecode compiler and
/// future consumers observe identical results for identical syntax.
/// </summary>
internal static class ControlFlowAnalyzer
{
    public static ConstructorFlow AnalyzeConstructorStatements(
        IReadOnlyList<StatementSyntax> statements,
        IReadOnlyList<HashSet<string>> inputStates,
        IReadOnlySet<string> requiredFields)
    {
        List<HashSet<string>> continuing = inputStates
            .Select(CloneInitializedFields)
            .ToList();
        List<HashSet<string>> returning = [];
        foreach (StatementSyntax statement in statements)
        {
            List<HashSet<string>> next = [];
            foreach (HashSet<string> state in continuing)
            {
                ConstructorFlow statementFlow = AnalyzeConstructorStatement(statement, state, requiredFields);
                next.AddRange(statementFlow.Continuing);
                returning.AddRange(statementFlow.Returning);
            }
            continuing = next;
            if (continuing.Count == 0)
                break;
        }

        return new ConstructorFlow(continuing, returning);
    }

    private static ConstructorFlow AnalyzeConstructorStatement(
        StatementSyntax statement,
        HashSet<string> inputState,
        IReadOnlySet<string> requiredFields)
    {
        switch (statement)
        {
            case BlockStatementSyntax block:
                return AnalyzeConstructorStatements(block.Statements, [inputState], requiredFields);
            case IfStatementSyntax ifStatement:
            {
                ConstructorFlow thenFlow = AnalyzeConstructorStatement(
                    ifStatement.ThenStatement,
                    inputState,
                    requiredFields);
                ConstructorFlow elseFlow = ifStatement.ElseStatement is null
                    ? new ConstructorFlow([CloneInitializedFields(inputState)], [])
                    : AnalyzeConstructorStatement(ifStatement.ElseStatement, inputState, requiredFields);
                return new ConstructorFlow(
                    [.. thenFlow.Continuing, .. elseFlow.Continuing],
                    [.. thenFlow.Returning, .. elseFlow.Returning]);
            }
            case MatchStatementSyntax match:
            {
                List<HashSet<string>> continuing = [];
                List<HashSet<string>> returning = [];
                foreach (MatchArmSyntax arm in match.Arms)
                {
                    StatementSyntax body = arm.Body is not null
                        ? arm.Body : new ExpressionStatementSyntax(arm.Value!);
                    ConstructorFlow flow = AnalyzeConstructorStatement(body, inputState, requiredFields);
                    continuing.AddRange(flow.Continuing);
                    returning.AddRange(flow.Returning);
                }
                // The analyzer has no type context to prove Bool exhaustiveness.
                if (!match.Arms.Any(arm => arm.Wildcard is not null))
                    continuing.Add(CloneInitializedFields(inputState));
                return new ConstructorFlow(continuing, returning);
            }
            case ReturnStatementSyntax:
                return new ConstructorFlow([], [CloneInitializedFields(inputState)]);
            case ThrowStatementSyntax:
                return new ConstructorFlow([], []);
            case TryStatementSyntax tryStatement:
                return AnalyzeConstructorTryStatement(tryStatement, inputState, requiredFields);
            case WhileStatementSyntax whileStatement:
            {
                ConstructorFlow bodyFlow = AnalyzeConstructorStatement(
                    whileStatement.Body,
                    inputState,
                    requiredFields);
                return new ConstructorFlow([CloneInitializedFields(inputState)], bodyFlow.Returning);
            }
            case ForStatementSyntax forStatement:
            {
                ConstructorFlow bodyFlow = AnalyzeConstructorStatement(
                    forStatement.Body,
                    inputState,
                    requiredFields);
                return new ConstructorFlow([CloneInitializedFields(inputState)], bodyFlow.Returning);
            }
            case ExpressionStatementSyntax { Expression: MemberAssignmentExpressionSyntax assignment }
                when assignment.OperatorToken.Kind == SyntaxKind.EqualsToken &&
                     IsRequiredThisField(assignment.Target, requiredFields, out string? fieldName):
            {
                HashSet<string> initialized = CloneInitializedFields(inputState);
                initialized.Add(fieldName!);
                return new ConstructorFlow([initialized], []);
            }
            default:
                return new ConstructorFlow([CloneInitializedFields(inputState)], []);
        }
    }

    private static ConstructorFlow AnalyzeConstructorTryStatement(
        TryStatementSyntax tryStatement,
        HashSet<string> inputState,
        IReadOnlySet<string> requiredFields)
    {
        ConstructorFlow tryFlow = AnalyzeConstructorStatement(
            tryStatement.TryBody,
            inputState,
            requiredFields);
        List<HashSet<string>> continuing = [.. tryFlow.Continuing];
        List<HashSet<string>> returning = [.. tryFlow.Returning];

        foreach (CatchClauseSyntax catchClause in tryStatement.CatchClauses)
        {
            // A throw can occur before any assignment in the try body.
            ConstructorFlow catchFlow = AnalyzeConstructorStatement(
                catchClause.Body,
                inputState,
                requiredFields);
            continuing.AddRange(catchFlow.Continuing);
            returning.AddRange(catchFlow.Returning);
        }

        ConstructorFlow combined = new(continuing, returning);
        return tryStatement.FinallyClause is null
            ? combined
            : ApplyConstructorFinally(combined, tryStatement.FinallyClause.Body, requiredFields);
    }

    private static ConstructorFlow ApplyConstructorFinally(
        ConstructorFlow input,
        BlockStatementSyntax finallyBody,
        IReadOnlySet<string> requiredFields)
    {
        List<HashSet<string>> continuing = [];
        List<HashSet<string>> returning = [];
        foreach (HashSet<string> state in input.Continuing)
        {
            ConstructorFlow finallyFlow = AnalyzeConstructorStatement(finallyBody, state, requiredFields);
            continuing.AddRange(finallyFlow.Continuing);
            returning.AddRange(finallyFlow.Returning);
        }
        foreach (HashSet<string> state in input.Returning)
        {
            ConstructorFlow finallyFlow = AnalyzeConstructorStatement(finallyBody, state, requiredFields);
            returning.AddRange(finallyFlow.Continuing);
            returning.AddRange(finallyFlow.Returning);
        }
        return new ConstructorFlow(continuing, returning);
    }

    private static bool IsRequiredThisField(
        MemberAccessExpressionSyntax target,
        IReadOnlySet<string> requiredFields,
        out string? fieldName)
    {
        if (target.Receiver is NameExpressionSyntax { IdentifierToken.Kind: SyntaxKind.ThisKeyword } &&
            requiredFields.Contains(target.NameToken.Text))
        {
            fieldName = target.NameToken.Text;
            return true;
        }

        fieldName = null;
        return false;
    }

    private static HashSet<string> CloneInitializedFields(HashSet<string> source) =>
        new(source, StringComparer.Ordinal);

    /// <summary>
    /// True when every path through the statement definitely exits with `return` or `throw`.
    /// Used by try-declaration promotion and shared with constructor flow consumers.
    /// </summary>
    public static bool DefinitelyTerminates(StatementSyntax statement) => statement switch
    {
        ReturnStatementSyntax or ThrowStatementSyntax => true,
        BlockStatementSyntax block => block.Statements.Any(DefinitelyTerminates),
        IfStatementSyntax { ElseStatement: not null } conditional =>
            DefinitelyTerminates(conditional.ThenStatement) && DefinitelyTerminates(conditional.ElseStatement!),
        MatchStatementSyntax match when match.Arms.Any(arm => arm.Wildcard is not null) =>
            match.Arms.All(arm => arm.Body is not null && DefinitelyTerminates(arm.Body)),
        TryStatementSyntax tryStatement when tryStatement.FinallyClause is not null &&
                                              DefinitelyTerminates(tryStatement.FinallyClause.Body) => true,
        TryStatementSyntax tryStatement when tryStatement.CatchClauses.Count > 0 =>
            DefinitelyTerminates(tryStatement.TryBody) &&
            tryStatement.CatchClauses.All(clause => DefinitelyTerminates(clause.Body)),
        _ => false
    };
}
