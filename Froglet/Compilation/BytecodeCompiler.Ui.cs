using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation;

// std.ui's functions chosen by the type of a value (LILYFRAME_FLETX_MOSS_PLAN.md §2.1): a .fletx file's markup
// calls __ui.fx_c(holes, index, sole, value) and the like (Lexer.Markup), and the call compiled is the function for
// that value's type: fx_cS for a String, fx_cN for a node, fx_cOS for a String?. Froglet has no overloads that could
// tell Int from Float or String from String?, and the C backend takes no generic function.
internal sealed partial class BytecodeCompiler
{
    private const string UiAlias = "__ui";

    /// <summary>Each dispatched function: the argument whose type picks it, and the types it takes.</summary>
    private static readonly Dictionary<string, (int Argument, string Accepts, string What)> UiDispatch = new(StringComparer.Ordinal)
    {
        ["fx_c"] = (3, "S I F N L E OS OI OF ON", "a child"),
        ["fx_a"] = (3, "S I F B Y OS", "an attribute"),
        ["fx_k"] = (1, "S I F N L E OS OI OF ON", "a child"),
        ["fx_push"] = (2, "S E N", "an item of a for"),
        ["fx_opt"] = (0, "S I F N OS OI OF ON", "what an if shows"),
        ["fx_nil"] = (0, "S I F N OS OI OF ON", "what an if shows")
    };

    private static bool IsUiDispatchCall(CallExpressionSyntax call, out string name)
    {
        if (call.Target is MemberAccessExpressionSyntax
            {
                IsSafe: false,
                Receiver: NameExpressionSyntax { IdentifierToken.Text: UiAlias }
            } member && UiDispatch.ContainsKey(member.NameToken.Text))
        {
            name = member.NameToken.Text;
            return true;
        }
        name = string.Empty;
        return false;
    }

    /// <summary>The letters of the std.ui function that takes a value of <paramref name="type"/>, or null.</summary>
    private string? UiTypeLetters(string type, string function)
    {
        bool optional = type.EndsWith('?');
        string bare = optional ? type[..^1] : type;
        string? letter = bare switch
        {
            "String" => "S",
            "Int" => "I",
            "Float" => "F",
            "Bool" => "B",
            "Element" => function == "fx_push" ? "E" : "N",
            "Node" or "Text" or "DocumentFragment" => "N",
            "List<Node>" => "L",
            "List<Element>" => function == "fx_push" ? null : "E",
            _ => null
        };
        // std.ui's Style, under its own name or the name a module that does not import it knows it by.
        if (letter is null && (bare == "Style" || bare.StartsWith("Style.in.", StringComparison.Ordinal)))
            letter = "Y";
        if (letter is null)
            return null;
        if (optional && letter is "L" or "E" or "B" or "Y")
            return null;
        return optional ? "O" + letter : letter;
    }

    /// <summary>
    /// The call to the typed function for a dispatched std.ui call, or null (with the type found) when no function
    /// takes the value.
    /// </summary>
    private CallExpressionSyntax? RewriteUiCall(CallExpressionSyntax call, string name, out string valueType,
        out ExpressionSyntax? value)
    {
        (int argumentIndex, string accepts, _) = UiDispatch[name];
        valueType = FletTypeFacts.Any;
        value = null;
        if (call.Arguments.Count <= argumentIndex)
            return null;
        value = call.Arguments[argumentIndex];
        valueType = InferExpressionType(value);
        string? letters = UiTypeLetters(valueType, name);
        if (letters is null || Array.IndexOf(accepts.Split(' '), letters) < 0)
            return null;

        MemberAccessExpressionSyntax target = (MemberAccessExpressionSyntax)call.Target;
        string function = name == "fx_nil"
            // An absent value of the type the if shows: the letters without their O, and no argument evaluated.
            ? name + letters.TrimStart('O')
            : name + letters;
        MemberAccessExpressionSyntax typed = new(
            target.Receiver,
            target.DotToken,
            new SyntaxToken(SyntaxKind.IdentifierToken, target.NameToken.Position, function));
        return new CallExpressionSyntax(
            typed,
            call.OpenParenthesisToken,
            name == "fx_nil" ? [] : call.Arguments,
            call.CloseParenthesisToken);
    }

    private bool TryCompileUiCall(CallExpressionSyntax call, string? expectedType)
    {
        if (!IsUiDispatchCall(call, out string name))
            return false;
        CallExpressionSyntax? typed = RewriteUiCall(call, name, out string valueType, out ExpressionSyntax? value);
        if (typed is not null)
        {
            CompileCallExpression(typed, expectedType);
            return true;
        }

        string what = UiDispatch[name].What;
        string help = name switch
        {
            "fx_a" => "an attribute takes a String, an Int, a Float, a Bool, a Style or a String?",
            "fx_push" => "a for shows an element, a node or a String",
            _ => "markup shows a String, an Int, a Float, a node, a List<Node>, a List<Element>, or one of these or null"
        };
        Report(
            "FLET1922",
            valueType == FletTypeFacts.Any
                ? $"The type of {what} is not known here: {help}. Give the value a type."
                : $"A '{valueType}' cannot be {what}: {help}.",
            (value ?? call).Span);
        foreach (ExpressionSyntax argument in call.Arguments)
        {
            CompileExpression(argument);
            Emit(OpCode.Pop, argument.Span);
        }
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
        return true;
    }

    private bool TryInferUiCallType(CallExpressionSyntax call, out string type)
    {
        type = FletTypeFacts.Any;
        if (!IsUiDispatchCall(call, out string name))
            return false;
        CallExpressionSyntax? typed = RewriteUiCall(call, name, out _, out _);
        if (typed is not null)
        {
            type = InferExpressionType(typed);
            return true;
        }
        type = name switch
        {
            "fx_c" or "fx_a" => "List<Element>",
            "fx_k" or "fx_push" => "List<Node>",
            _ => FletTypeFacts.Any
        };
        return true;
    }
}
