using System.Globalization;
using Froglet.Bytecode;
using Froglet.Parsing;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Debugging;

/// <summary>
/// Evaluates watch, hover and breakpoint-condition expressions against a stopped frame, without side effects.
/// </summary>
/// <remarks>
/// The expression is parsed by Froglet's own parser and walked here, reading frame state only. Anything that could
/// run code or write state is refused before it starts: calls (a function, a method, a constructor, an object's
/// <c>toString</c>), assignments, lambdas and object creation. Objects compare by identity for the same reason:
/// structural equality would call a user's <c>equals</c>.
/// </remarks>
internal static class FletDebugExpressionEvaluator
{
    private const int MaxLength = 4096;

    /// <summary>
    /// Checks what can be checked without a frame: that the text is one Froglet expression the debugger may evaluate.
    /// Returns why not, or null. Names and types are only known at a stop.
    /// </summary>
    public static string? Check(string expression) => Parse(expression, out _, out _);

    public static FletDebugEvaluation Evaluate(FletDebugFrame frame, string expression)
    {
        if (Parse(expression, out ExpressionSyntax? syntax, out int at) is { } problem)
            return Failure(expression, problem, at);

        try
        {
            (FletValue value, string? type) = Eval(frame, syntax!);
            return FletDebugEvaluation.Success(expression.Trim(), value, type);
        }
        catch (EvaluationException exception)
        {
            return Failure(expression, exception.Message, exception.At);
        }
    }

    // The failure with its line and column (from 1) inside the expression as given: `at` counts in the trimmed text.
    private static FletDebugEvaluation Failure(string expression, string message, int at)
    {
        int offset = Math.Clamp(Math.Max(at, 0) + (expression.Length - expression.TrimStart().Length), 0, expression.Length);
        int line = 1;
        int lineStart = 0;
        for (int index = 0; index < offset; index++)
        {
            if (expression[index] == '\n')
            {
                line++;
                lineStart = index + 1;
            }
        }
        return FletDebugEvaluation.Failure(message, line, offset - lineStart + 1);
    }

    private static string? Parse(string expression, out ExpressionSyntax? syntax, out int at)
    {
        syntax = null;
        at = 0;
        string text = expression.Trim();
        if (text.Length == 0)
            return "The expression is empty.";
        if (text.Length > MaxLength)
            return "The expression is too long.";

        Parser parser = new(SourceText.From(text, "<watch>"));
        CompilationUnitSyntax unit = parser.ParseCompilationUnit();
        if (parser.Diagnostics.Count > 0 || unit.Statements.Count != 1 ||
            unit.Statements[0] is not ExpressionStatementSyntax { Expression: var parsed })
        {
            if (unit.Statements is [ExpressionStatementSyntax { Expression: var partial }] &&
                Refusal(partial, out at) is { } refused)
                return refused;
            at = parser.Diagnostics.Count > 0 ? parser.Diagnostics.First().Span.Start : 0;
            return "This is not a valid Froglet expression.";
        }

        if (Refusal(parsed, out at) is { } refusal)
            return refusal;

        syntax = parsed;
        return null;
    }

    // Checked over the whole tree before evaluating anything, so a refused part is never half-evaluated.
    private static string? Refusal(SyntaxNode syntax, out int at)
    {
        foreach (SyntaxNode node in syntax.DescendantsAndSelf())
        {
            at = node.Span.Start;
            switch (node)
            {
                case CallExpressionSyntax or GenericConstructionExpressionSyntax:
                    return "Calls are not allowed in an expression the debugger evaluates: " +
                        "they could change the program.";
                case AssignmentExpressionSyntax or MemberAssignmentExpressionSyntax or IndexAssignmentExpressionSyntax:
                    return "Assignments are not allowed in an expression the debugger evaluates.";
                case AnonymousFunctionExpressionSyntax:
                    return "Anonymous functions are not allowed in an expression the debugger evaluates.";
                case ThrowExpressionSyntax:
                    return "'throw' is not allowed in an expression the debugger evaluates.";
            }
        }

        at = 0;
        return null;
    }

    // An error is placed at the innermost expression that raised it.
    private static (FletValue Value, string? Type) Eval(FletDebugFrame frame, ExpressionSyntax syntax)
    {
        try
        {
            return EvalNode(frame, syntax);
        }
        catch (EvaluationException exception) when (exception.At < 0)
        {
            throw new EvaluationException(exception.Message, syntax.Span.Start);
        }
    }

    private static (FletValue Value, string? Type) EvalNode(FletDebugFrame frame, ExpressionSyntax syntax)
    {
        switch (syntax)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return Eval(frame, parenthesized.Expression);
            case LiteralExpressionSyntax literal:
                return Literal(literal);
            case NameExpressionSyntax name:
            {
                string identifier = name.IdentifierToken.Text;
                if (frame.TryResolveName(identifier, out FletValue value, out string? type))
                {
                    // A `ref` parameter or local holds a reference: the source reads through it, so does the debugger.
                    if (value.Kind == FletValueKind.Reference && !frame.TryDereference(value, out value))
                        throw new EvaluationException($"The debugger cannot read through the ref '{identifier}'.");
                    return (value, type);
                }
                throw new EvaluationException($"'{identifier}' does not exist at this point of the program.");
            }
            case MemberAccessExpressionSyntax member:
                return Member(frame, member);
            case IndexExpressionSyntax index:
                return Index(frame, index);
            case UnaryExpressionSyntax unary:
                return Unary(frame, unary);
            case BinaryExpressionSyntax binary:
                return Binary(frame, binary);
            case InterpolatedStringExpressionSyntax interpolated:
            {
                System.Text.StringBuilder text = new();
                foreach (InterpolatedStringPartSyntax part in interpolated.Parts)
                {
                    if (part is InterpolatedStringTextPartSyntax textPart)
                    {
                        text.Append(textPart.Value);
                    }
                    else if (part is InterpolatedStringExpressionPartSyntax expressionPart)
                    {
                        FletValue value = Eval(frame, expressionPart.Expression).Value;
                        text.Append(value.Kind == FletValueKind.String
                            ? value.AsString()
                            : FletDebugValueFormatter.Format(value, 256));
                    }
                }
                return (FletValue.FromString(text.ToString()), FletTypeFacts.String);
            }
            case ListExpressionSyntax:
            case MapExpressionSyntax:
                throw new EvaluationException(
                    "Creating a list or a map is not allowed in an expression the debugger evaluates.");
            default:
                throw new EvaluationException("The debugger does not evaluate this kind of expression.");
        }
    }

    private static (FletValue, string?) Literal(LiteralExpressionSyntax literal) => literal.Value switch
    {
        null => (FletValue.Null, FletTypeFacts.Null),
        bool value => (FletValue.FromBoolean(value), FletTypeFacts.Bool),
        long value => (FletValue.FromInteger(value), FletTypeFacts.Int),
        int value => (FletValue.FromInteger(value), FletTypeFacts.Int),
        double value => (FletValue.FromFloat(value), FletTypeFacts.Float),
        float value => (FletValue.FromFloat(value), FletTypeFacts.Float),
        string value => (FletValue.FromString(value), FletTypeFacts.String),
        _ => throw new EvaluationException("The debugger does not evaluate this kind of literal.")
    };

    private static (FletValue, string?) Member(FletDebugFrame frame, MemberAccessExpressionSyntax member)
    {
        (FletValue receiver, _) = Eval(frame, member.Receiver);
        string name = member.NameToken.Text;
        if (receiver.Kind == FletValueKind.Null)
        {
            if (member.IsSafe)
                return (FletValue.Null, null);
            throw new EvaluationException($"Cannot read '{name}' on null.");
        }

        switch (receiver.Kind)
        {
            case FletValueKind.Object:
            {
                FletObject target = receiver.AsObject();
                IReadOnlyList<FletField> fields = target.ClassDefinition.Fields;
                for (int index = 0; index < fields.Count; index++)
                {
                    if (string.Equals(fields[index].Name, name, StringComparison.Ordinal))
                        return (target.GetField(index), fields[index].TypeName);
                }
                if (target.ClassDefinition.FindMethod(name) is not null)
                {
                    throw new EvaluationException(
                        $"'{name}' is a method: calling it is not allowed in an expression the debugger evaluates.");
                }
                throw new EvaluationException($"'{target.ClassDefinition.Name}' has no field '{name}'.");
            }
            case FletValueKind.Record:
            {
                FletRecordValue record = receiver.AsRecord();
                IReadOnlyList<FletRecordFieldDefinition> fields = record.Definition.Fields;
                for (int index = 0; index < fields.Count; index++)
                {
                    if (string.Equals(fields[index].Name, name, StringComparison.Ordinal))
                        return (record.GetField(index), fields[index].TypeName);
                }
                throw new EvaluationException($"'{record.RecordName}' has no field '{name}'.");
            }
        }

        if (name is "length" or "isEmpty" && TryCount(receiver, out int count))
        {
            return name == "length"
                ? (FletValue.FromInteger(count), FletTypeFacts.Int)
                : (FletValue.FromBoolean(count == 0), FletTypeFacts.Bool);
        }

        if (receiver.Kind == FletValueKind.Error)
        {
            FletRuntimeError error = receiver.AsError();
            switch (name)
            {
                case "code":
                    return (FletValue.FromString(error.Code), FletTypeFacts.String);
                case "message":
                    return (FletValue.FromString(error.Message), FletTypeFacts.String);
            }
        }

        throw new EvaluationException(
            $"The debugger cannot read '{name}' on a {FletDebugValueFormatter.RuntimeTypeName(receiver)} " +
            "value.");
    }

    private static bool TryCount(FletValue value, out int count)
    {
        count = value.Kind switch
        {
            FletValueKind.String => value.AsString().Length,
            FletValueKind.List => value.AsList().Count,
            FletValueKind.Map => value.AsMap().Count,
            FletValueKind.Set => value.AsSet().Count,
            FletValueKind.Deque => value.AsDeque().Count,
            FletValueKind.PriorityQueue => value.AsPriorityQueue().Count,
            _ => -1
        };
        return count >= 0;
    }

    private static (FletValue, string?) Index(FletDebugFrame frame, IndexExpressionSyntax syntax)
    {
        (FletValue receiver, string? receiverType) = Eval(frame, syntax.Receiver);
        if (syntax.IsSafe && receiver.Kind == FletValueKind.Null)
            return (FletValue.Null, null);
        (FletValue index, _) = Eval(frame, syntax.Index);
        switch (receiver.Kind)
        {
            case FletValueKind.List:
            {
                FletList list = receiver.AsList();
                if (index.Kind != FletValueKind.Integer)
                    throw new EvaluationException("A list index must be an integer.");
                long position = index.AsInteger();
                if (position < 0)
                    position += list.Count;
                if (position < 0 || position >= list.Count)
                    throw new EvaluationException($"Index {index.AsInteger()} is outside the list (length {list.Count}).");
                return (list[(int)position], ElementType(receiverType));
            }
            case FletValueKind.String:
            {
                string text = receiver.AsString();
                if (index.Kind != FletValueKind.Integer)
                    throw new EvaluationException("A string index must be an integer.");
                long position = index.AsInteger();
                if (position < 0)
                    position += text.Length;
                if (position < 0 || position >= text.Length)
                    throw new EvaluationException($"Index {index.AsInteger()} is outside the string (length {text.Length}).");
                return (FletValue.FromString(text[(int)position].ToString()), FletTypeFacts.String);
            }
            case FletValueKind.Map:
            {
                // Map keys hash and compare structurally; a key that is an object would call its hooks.
                if (index.Kind is FletValueKind.Object)
                    throw new EvaluationException("An object key is not allowed: comparing it would run its code.");
                if (receiver.AsMap().TryGetValue(index, out FletValue value))
                    return (value, null);
                throw new EvaluationException($"The map has no key {FletDebugValueFormatter.Format(index, 64)}.");
            }
            default:
                throw new EvaluationException(
                    $"A {FletDebugValueFormatter.RuntimeTypeName(receiver)} value cannot be indexed.");
        }
    }

    private static string? ElementType(string? listType) =>
        listType is not null && listType.StartsWith("List<", StringComparison.Ordinal) && listType.EndsWith('>')
            ? listType[5..^1]
            : null;

    private static (FletValue, string?) Unary(FletDebugFrame frame, UnaryExpressionSyntax unary)
    {
        (FletValue operand, string? type) = Eval(frame, unary.Operand);
        switch (unary.OperatorToken.Kind)
        {
            case SyntaxKind.BangToken:
                return (FletValue.FromBoolean(!operand.IsTruthy()), FletTypeFacts.Bool);
            case SyntaxKind.MinusToken when operand.Kind == FletValueKind.Integer:
                try
                {
                    return (FletValue.FromInteger(checked(-operand.AsInteger())), type);
                }
                catch (OverflowException)
                {
                    throw new EvaluationException("Integer arithmetic overflow.");
                }
            case SyntaxKind.MinusToken when operand.Kind == FletValueKind.Float:
                return (FletValue.FromFloat(-operand.AsFloat()), type);
            case SyntaxKind.PlusToken when operand.Kind is FletValueKind.Integer or FletValueKind.Float:
                return (operand, type);
            default:
                throw new EvaluationException($"Operator '{unary.OperatorToken.Text}' does not apply here.");
        }
    }

    private static (FletValue, string?) Binary(FletDebugFrame frame, BinaryExpressionSyntax binary)
    {
        SyntaxKind operation = binary.OperatorToken.Kind;
        if (operation is SyntaxKind.AmpersandAmpersandToken)
        {
            FletValue left = Eval(frame, binary.Left).Value;
            return (FletValue.FromBoolean(left.IsTruthy() && Eval(frame, binary.Right).Value.IsTruthy()), FletTypeFacts.Bool);
        }
        if (operation is SyntaxKind.PipePipeToken)
        {
            FletValue left = Eval(frame, binary.Left).Value;
            return (FletValue.FromBoolean(left.IsTruthy() || Eval(frame, binary.Right).Value.IsTruthy()), FletTypeFacts.Bool);
        }
        if (operation is SyntaxKind.QuestionQuestionToken)
        {
            (FletValue left, string? leftType) = Eval(frame, binary.Left);
            return left.Kind != FletValueKind.Null ? (left, leftType) : Eval(frame, binary.Right);
        }

        (FletValue l, string? lType) = Eval(frame, binary.Left);
        (FletValue r, _) = Eval(frame, binary.Right);
        switch (operation)
        {
            case SyntaxKind.EqualsEqualsToken:
                return (FletValue.FromBoolean(AreEqual(l, r)), FletTypeFacts.Bool);
            case SyntaxKind.BangEqualsToken:
                return (FletValue.FromBoolean(!AreEqual(l, r)), FletTypeFacts.Bool);
            case SyntaxKind.LessToken or SyntaxKind.LessOrEqualsToken or SyntaxKind.GreaterToken or SyntaxKind.GreaterOrEqualsToken:
                return (FletValue.FromBoolean(Compare(l, r, operation, binary.OperatorToken.Text)), FletTypeFacts.Bool);
            case SyntaxKind.PlusToken when l.Kind == FletValueKind.String && r.Kind == FletValueKind.String:
                return (FletValue.FromString(l.AsString() + r.AsString()), FletTypeFacts.String);
            case SyntaxKind.PlusToken or SyntaxKind.MinusToken or SyntaxKind.StarToken or SyntaxKind.SlashToken or
                SyntaxKind.PercentToken:
                return Arithmetic(l, r, operation, binary.OperatorToken.Text, lType);
            default:
                throw new EvaluationException(
                    $"The debugger does not evaluate operator '{binary.OperatorToken.Text}'.");
        }
    }

    private static (FletValue, string?) Arithmetic(FletValue left, FletValue right, SyntaxKind operation, string text,
        string? leftType)
    {
        if (left.Kind is not (FletValueKind.Integer or FletValueKind.Float) ||
            right.Kind is not (FletValueKind.Integer or FletValueKind.Float))
        {
            throw new EvaluationException(
                $"Operator '{text}' requires numbers, not {FletDebugValueFormatter.RuntimeTypeName(left)} and " +
                $"{FletDebugValueFormatter.RuntimeTypeName(right)}.");
        }

        if (operation is SyntaxKind.SlashToken or SyntaxKind.PercentToken && right.AsFloat() == 0)
            throw new EvaluationException("Division by zero.");

        if (left.Kind == FletValueKind.Integer && right.Kind == FletValueKind.Integer)
        {
            long a = left.AsInteger();
            long b = right.AsInteger();
            try
            {
                long result = operation switch
                {
                    SyntaxKind.PlusToken => checked(a + b),
                    SyntaxKind.MinusToken => checked(a - b),
                    SyntaxKind.StarToken => checked(a * b),
                    SyntaxKind.SlashToken => checked(a / b),
                    _ => a % b
                };
                return (FletValue.FromInteger(result), leftType ?? FletTypeFacts.Int);
            }
            catch (OverflowException)
            {
                throw new EvaluationException("Integer arithmetic overflow.");
            }
        }

        double x = left.AsFloat();
        double y = right.AsFloat();
        double value = operation switch
        {
            SyntaxKind.PlusToken => x + y,
            SyntaxKind.MinusToken => x - y,
            SyntaxKind.StarToken => x * y,
            SyntaxKind.SlashToken => x / y,
            _ => x % y
        };
        return (FletValue.FromFloat(value), FletTypeFacts.Float);
    }

    private static bool Compare(FletValue left, FletValue right, SyntaxKind operation, string text)
    {
        int order;
        if (left.Kind is FletValueKind.Integer && right.Kind is FletValueKind.Integer)
            order = left.AsInteger().CompareTo(right.AsInteger());
        else if (left.Kind is FletValueKind.Integer or FletValueKind.Float && right.Kind is FletValueKind.Integer or FletValueKind.Float)
            order = left.AsFloat().CompareTo(right.AsFloat());
        else if (left.Kind == FletValueKind.String && right.Kind == FletValueKind.String)
            order = string.CompareOrdinal(left.AsString(), right.AsString());
        else
            throw new EvaluationException($"Operator '{text}' cannot compare these values.");

        return operation switch
        {
            SyntaxKind.LessToken => order < 0,
            SyntaxKind.LessOrEqualsToken => order <= 0,
            SyntaxKind.GreaterToken => order > 0,
            _ => order >= 0
        };
    }

    // Structural like Froglet's ==, except that objects compare by identity: their `equals` is user code.
    private static bool AreEqual(FletValue left, FletValue right)
    {
        if (left.Kind is FletValueKind.Integer or FletValueKind.Float && right.Kind is FletValueKind.Integer or FletValueKind.Float)
        {
            return left.Kind == FletValueKind.Integer && right.Kind == FletValueKind.Integer
                ? left.AsInteger() == right.AsInteger()
                : left.AsFloat() == right.AsFloat(); // NOSONAR: the debugger evaluates the language's exact ==, no tolerance
        }

        if (left.Kind != right.Kind)
            return false;

        switch (left.Kind)
        {
            case FletValueKind.Object:
                return ReferenceEquals(left.AsObject(), right.AsObject());
            case FletValueKind.List:
            {
                FletList a = left.AsList();
                FletList b = right.AsList();
                if (ReferenceEquals(a, b))
                    return true;
                if (a.Count != b.Count)
                    return false;
                for (int index = 0; index < a.Count; index++)
                {
                    if (!AreEqual(a[index], b[index]))
                        return false;
                }
                return true;
            }
            case FletValueKind.Record:
            {
                FletRecordValue a = left.AsRecord();
                FletRecordValue b = right.AsRecord();
                if (!ReferenceEquals(a.Definition, b.Definition) || a.Count != b.Count)
                    return false;
                for (int index = 0; index < a.Count; index++)
                {
                    if (!AreEqual(a.GetField(index), b.GetField(index)))
                        return false;
                }
                return true;
            }
            case FletValueKind.Enum:
            {
                FletEnumValue a = left.AsEnum();
                FletEnumValue b = right.AsEnum();
                if (a.EnumName != b.EnumName || a.VariantName != b.VariantName || a.Payload.Count != b.Payload.Count)
                    return false;
                for (int index = 0; index < a.Payload.Count; index++)
                {
                    if (!AreEqual(a.Payload[index], b.Payload[index]))
                        return false;
                }
                return true;
            }
            case FletValueKind.Map or FletValueKind.Set or FletValueKind.Deque or FletValueKind.PriorityQueue:
                return ReferenceEquals(left.AsReferenceIdentity(), right.AsReferenceIdentity());
            default:
                return left.Equals(right);
        }
    }

    private static object? AsReferenceIdentity(this FletValue value) => value.Kind switch
    {
        FletValueKind.Map => value.AsMap(),
        FletValueKind.Set => value.AsSet(),
        FletValueKind.Deque => value.AsDeque(),
        FletValueKind.PriorityQueue => value.AsPriorityQueue(),
        _ => null
    };

    private sealed class EvaluationException(string message, int at = -1) : Exception(message)
    {
        public int At { get; } = at;
    }
}
