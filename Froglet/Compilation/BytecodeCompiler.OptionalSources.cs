using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// An optional iteration source, <c>for (item in x?)</c> (spec ?9, "Optional iteration source"): when <c>x</c> is
/// <c>T?</c> the loop runs over <c>x</c> if it is not null and does not run when it is. The postfix <c>?</c> keeps its
/// meaning for a Result; the operand's static type decides which reading a for source has.
/// </summary>
/// <remarks>
/// It is a lowering onto the iteration the compiler already emits: <c>{ tmp = x; if (tmp != null) { for (item in tmp)
/// ? } }</c>, with no instruction of its own, so the virtual machines, the IL tier and the C backend run it as they run
/// any loop. The narrowing of <c>x</c> inside the body is the narrowing analysis's (FletNarrowingAnalysis).
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private enum OptionalSourceReading
    {
        /// <summary>The source is not written with a postfix <c>?</c>.</summary>
        None,

        /// <summary>A nullable operand: skip the loop when it is null.</summary>
        Optional,

        /// <summary>A Result (or dynamic) operand: the postfix <c>?</c> propagates an error, as anywhere else.</summary>
        Propagation,

        /// <summary>An operand that is never null: FLET1474.</summary>
        NeverNull
    }

    /// <summary>The operand of a for source written <c>x?</c>, before or after the async lowering; null otherwise.</summary>
    private static ExpressionSyntax? GetOptionalSourceOperand(ExpressionSyntax collection) => collection switch
    {
        ResultPropagationExpressionSyntax propagation => propagation.Expression,
        LoweredPropagationExpressionSyntax lowered => lowered.Operand,
        _ => null
    };

    /// <summary>
    /// Which reading the postfix <c>?</c> of a for source has, from the operand's static type: a nullable type is
    /// the optional source, a Result or a dynamic (<c>Any</c>) operand propagates as it always did, anything else is
    /// never null.
    /// </summary>
    private OptionalSourceReading ReadOptionalSource(ExpressionSyntax operand, out string operandType)
    {
        operandType = InferExpressionType(operand);
        if (operandType == FletTypeFacts.Null)
            return OptionalSourceReading.NeverNull;
        if (FletTypeFacts.IsNullableType(operandType))
            return OptionalSourceReading.Optional;
        if (operandType == FletTypeFacts.Any || FletTypeFacts.TryGetResultTypes(operandType, out _, out _))
            return OptionalSourceReading.Propagation;
        return OptionalSourceReading.NeverNull;
    }

    /// <summary>
    /// What the body of an optional for reads under the source's own name: the variable not null, as in the then-branch
    /// of <c>if (x != null)</c> (the compiler's non-null refinement, GetNonNullConditionBinding). Where the narrowing
    /// analysis also holds it not null over the whole body ? a local or a parameter nothing assigns, no closure that
    /// could ? the body reads the loop's own copy of the collection, which no one can change either: a T where the
    /// variable declares a T?, which is what the typed tiers need to emit the map's index and methods.
    /// </summary>
    private void BindOptionalSourceInBody(
        ForStatementSyntax forStatement,
        ExpressionSyntax source,
        VariableSymbol collection,
        Dictionary<string, VariableSymbol> loopScope)
    {
        if (source is not NameExpressionSyntax identifier)
            return;
        string name = identifier.IdentifierToken.Text;
        if (loopScope.ContainsKey(name) || !TryLookupVariable(name, out VariableSymbol? symbol) || symbol is null)
            return;

        if (HoldsNarrowedSource(forStatement, name, symbol))
        {
            loopScope.Add(name, collection);
            return;
        }
        string declared = symbol.TypeName ?? symbol.InferredTypeName ?? FletTypeFacts.Any;
        string refined = FletTypeFacts.GetNonNullableTypeName(declared);
        loopScope.Add(name, symbol with { TypeName = refined, InferredTypeName = refined });
    }

    private bool HoldsNarrowedSource(ForStatementSyntax forStatement, string name, VariableSymbol symbol)
    {
        if (_narrowingSuspended > 0 || symbol.Storage == VariableStorage.Global || symbol.IsReference)
            return false;
        // A closure would capture the loop's copy as a cell of no declared type, which the typed tiers hold as Any.
        if (forStatement.Body.DescendantsAndSelf().Any(node =>
                node is AnonymousFunctionExpressionSyntax or FunctionDeclarationSyntax))
        {
            return false;
        }
        return CurrentNarrowing.FindFacts(name, forStatement.Body.Span.Start).Any(fact =>
            fact.Test == forStatement.Collection.Span && fact.Excluded.Count == 0);
    }

    private void ReportNeverNullSource(ExpressionSyntax operand, string operandType)
    {
        string subject = operand is NameExpressionSyntax identifier ? $"'{identifier.IdentifierToken.Text}'" : "This value";
        Report(
            "FLET1474",
            operandType == FletTypeFacts.Null
                ? "A for source written 'null?' never runs: null is always null. Iterate a collection, or remove " +
                  "the loop."
                : $"{subject} is never null here ('{operandType}'): remove the '?'. In a for source, 'x?' skips " +
                  "the loop when a nullable x is null.",
            operand.Span);
    }

    /// <summary>
    /// The source of a for loop that awaits, in its async lowering: the operand when it is nullable (a null value
    /// then makes the loop's version and count zero, see <see cref="CompileLoweredIteration"/>), the propagated Result
    /// otherwise.
    /// </summary>
    private void CompileLoweredOptionalSource(LoweredOptionalSourceExpressionSyntax node)
    {
        ExpressionSyntax operand = node.Propagation.Operand;
        switch (ReadOptionalSource(operand, out string operandType))
        {
            case OptionalSourceReading.Optional:
                _optionalSourceNames.Add(node.CollectionName);
                CompileExpression(operand);
                break;
            case OptionalSourceReading.NeverNull:
                ReportNeverNullSource(operand, operandType);
                CompileExpression(operand);
                break;
            default:
                CompileLoweredPropagation(node.Propagation);
                break;
        }
    }

    private string InferLoweredOptionalSourceType(LoweredOptionalSourceExpressionSyntax node)
    {
        ExpressionSyntax operand = node.Propagation.Operand;
        string operandType = InferExpressionType(operand);
        return ReadOptionalSource(operand, out _) == OptionalSourceReading.Propagation
            ? InferResultPropagationType(operand)
            : operandType;
    }

    /// <summary>The names of the lowered collections that hold an optional source, which may be null.</summary>
    private readonly HashSet<string> _optionalSourceNames = new(StringComparer.Ordinal);

    /// <summary>The type a lowered iteration reads its items from: the collection's, without the null it may hold.</summary>
    private string GetLoweredCollectionType(string collectionName)
    {
        string type = GetLoweredSymbolType(collectionName);
        return _optionalSourceNames.Contains(collectionName) ? FletTypeFacts.GetNonNullableTypeName(type) : type;
    }

    /// <summary>
    /// Starts a lowered iteration step over an optional source: tests the collection and jumps, when it is null, to
    /// the Int 0 that <see cref="EmitZeroWhenNullEnd"/> pushes. What the caller emits between them runs for a collection.
    /// </summary>
    private int EmitZeroWhenNullStart(VariableSymbol collection, TextSpan span)
    {
        EmitLoad(collection, span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
        Emit(OpCode.NotEqual, span);
        return EmitJump(OpCode.JumpIfFalse, span);
    }

    private void EmitZeroWhenNullEnd(int toZero, TextSpan span)
    {
        int toEnd = EmitJump(OpCode.Jump, span);
        PatchJump(toZero, _instructions.Count);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(0)), span);
        PatchJump(toEnd, _instructions.Count);
    }
}
