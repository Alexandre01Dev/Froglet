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

    /// <summary>
    /// <c>s.card</c>, <c>s</c> a style module (a .moss file) and <c>card</c> a style that needs no argument: the
    /// style itself, as <c>s.card()</c> is (LILYFRAME_FLETX_MOSS_PLAN.md §3.1). A style with variants read this way
    /// takes each variant's default.
    /// </summary>
    /// <summary>
    /// The Int, Float or Bool of a constant declared without a type (<c>const n = 3;</c>, kept as the symbol's
    /// <c>MarkupType</c>), which an ordinary variable does not keep: markup shows a value by its type, and a constant
    /// cannot change it. Read only while a value of markup is typed, so that nothing else in the language changes.
    /// </summary>
    private int _typingMarkup;

    private static string? MarkupConstantTypeOf(bool isReadOnly, string? knownType, string valueType) =>
        isReadOnly && knownType is null && valueType is FletTypeFacts.Int or FletTypeFacts.Float or FletTypeFacts.Bool
            ? valueType
            : null;

    private string? MarkupConstantType(VariableSymbol? symbol) => _typingMarkup > 0 ? symbol?.MarkupType : null;

    /// <summary>The type of a value markup shows.</summary>
    private string InferMarkupValueType(ExpressionSyntax value)
    {
        _typingMarkup++;
        try
        {
            return InferExpressionType(value);
        }
        finally
        {
            _typingMarkup--;
        }
    }

    /// <summary>The member accesses being compiled or typed as a call's callee: none of them is a style's value.</summary>
    private readonly HashSet<MemberAccessExpressionSyntax> _calledMembers = new(ReferenceEqualityComparer.Instance);

    private bool IsStyleRead(MemberAccessExpressionSyntax memberAccess, FunctionBuilder function) =>
        !_calledMembers.Contains(memberAccess) &&
        memberAccess.Receiver is NameExpressionSyntax receiver &&
        _currentModule.Source.StyleAliases.Contains(receiver.IdentifierToken.Text) &&
        function.Parameters.All(parameter => parameter.HasDefault);

    private static CallExpressionSyntax StyleReadCall(MemberAccessExpressionSyntax memberAccess)
    {
        int at = memberAccess.NameToken.Position;
        return new CallExpressionSyntax(
            memberAccess,
            new SyntaxToken(SyntaxKind.OpenParenthesisToken, at, string.Empty),
            [],
            new SyntaxToken(SyntaxKind.CloseParenthesisToken, at, string.Empty));
    }

    /// <summary>Each dispatched function: the argument whose type picks it, and the types it takes.</summary>
    private static readonly Dictionary<string, (int Argument, string Accepts, string What)> UiDispatch = new(StringComparer.Ordinal)
    {
        ["fx_c"] = (3, "S I F N L E OS OI OF ON", "a child"),
        ["fx_a"] = (3, "S I F B Y OS", "an attribute"),
        ["fx_k"] = (1, "S I F N L E OS OI OF ON", "a child"),
        ["fx_push"] = (2, "S E N", "an item of a for"),
        ["fx_opt"] = (0, "S I F N OS OI OF ON", "what an if shows"),
        ["fx_nil"] = (0, "S I F N OS OI OF ON", "what an if shows"),
        ["fx_node"] = (0, "S I F N", "an item of a for"),
        ["sg_on"] = (1, "N E", "what a component returns")
    };

    /// <summary>
    /// The functions whose value follows the states it reads, when it reads any: child holes, attributes, and holes
    /// among a component's children (the list the component receives keeps their place).
    /// </summary>
    private static readonly Dictionary<string, string> UiReactive = new(StringComparer.Ordinal)
    {
        ["fx_c"] = "fx_r",
        ["fx_a"] = "fx_b",
        ["fx_k"] = "fx_q"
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
            "Element" => function is "fx_push" or "sg_on" ? "E" : "N",
            "Node" or "Text" or "DocumentFragment" => "N",
            "List<Node>" => "L",
            "List<Element>" => function == "fx_push" ? null : "E",
            _ => null
        };
        // std.ui's Style, under its own name or the name a module that does not import it knows it by.
        if (letter is null && (bare is "Style" or UiAlias + ".Style" || bare.StartsWith("Style.in.", StringComparison.Ordinal)))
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
        valueType = InferMarkupValueType(value);
        string? letters = UiTypeLetters(valueType, name);
        if (letters is null || Array.IndexOf(accepts.Split(' '), letters) < 0)
            return null;

        MemberAccessExpressionSyntax target = (MemberAccessExpressionSyntax)call.Target;
        string function = name == "fx_nil"
            // An absent value of the type the if shows: the letters without their O, and no argument evaluated.
            ? name + letters.TrimStart('O')
            : name + letters;
        IReadOnlyList<ExpressionSyntax> arguments = name == "fx_nil" ? Array.Empty<ExpressionSyntax>() : call.Arguments;
        if (UiReactive.TryGetValue(name, out string? reactive) && UiMayReadState(value))
        {
            // The value read again each time a state it read changes: a function, run by an effect of its own.
            // (A Style is given as its class names, a String: no type of std.ui is then named in a function type
            // written in another module.)
            ExpressionSyntax[] replaced = call.Arguments.ToArray();
            if (name == "fx_k")
            {
                // One std.ui function for every type: it is given the fx_kX that adds the value to a list.
                function = reactive;
                replaced[argumentIndex] = UiFillerOf(value, name + letters);
            }
            else if (letters == "Y")
            {
                function = reactive + "S";
                replaced[argumentIndex] = UiFunctionOf(new CallExpressionSyntax(
                    new MemberAccessExpressionSyntax(
                        target.Receiver,
                        target.DotToken,
                        new SyntaxToken(SyntaxKind.IdentifierToken, target.NameToken.Position, "className")),
                    call.OpenParenthesisToken,
                    [value],
                    call.CloseParenthesisToken), "S");
            }
            else
            {
                function = reactive + letters;
                replaced[argumentIndex] = UiFunctionOf(value, letters);
            }
            arguments = replaced;
        }
        MemberAccessExpressionSyntax typed = new(
            target.Receiver,
            target.DotToken,
            new SyntaxToken(SyntaxKind.IdentifierToken, target.NameToken.Position, function));
        return new CallExpressionSyntax(typed, call.OpenParenthesisToken, arguments, call.CloseParenthesisToken);
    }

    /// <summary>
    /// <c>fun(): T =&gt; value</c>, T the type the letters name; for a list, <c>fun(out: List&lt;Node&gt;): Void =&gt;
    /// __ui.fx_fillL(out, value)</c>: what a function value returns has no type the C backend could read a list as, so
    /// the list is filled instead.
    /// </summary>
    private static AnonymousFunctionExpressionSyntax UiFunctionOf(ExpressionSyntax value, string letters)
    {
        int at = value.Span.Start;
        SyntaxToken Token(SyntaxKind kind, string text) => new(kind, at, text);
        if (letters is "L" or "E")
        {
            TypeReferenceSyntax nodes = new(
                Token(SyntaxKind.IdentifierToken, "List"),
                Token(SyntaxKind.LessToken, "<"),
                [new TypeReferenceSyntax(Token(SyntaxKind.IdentifierToken, "Node"))],
                [],
                Token(SyntaxKind.GreaterToken, ">"));
            SyntaxToken output = Token(SyntaxKind.IdentifierToken, "__fx_out");
            CallExpressionSyntax fill = new(
                new MemberAccessExpressionSyntax(
                    new NameExpressionSyntax(Token(SyntaxKind.IdentifierToken, UiAlias)),
                    Token(SyntaxKind.DotToken, "."),
                    Token(SyntaxKind.IdentifierToken, letters == "L" ? "fx_fillL" : "fx_fillE")),
                Token(SyntaxKind.OpenParenthesisToken, "("),
                [new NameExpressionSyntax(output), value],
                Token(SyntaxKind.CloseParenthesisToken, ")"));
            return new AnonymousFunctionExpressionSyntax(
                Token(SyntaxKind.FunKeyword, "fun"),
                Token(SyntaxKind.OpenParenthesisToken, "("),
                [new ParameterSyntax(output, Token(SyntaxKind.ColonToken, ":"), nodes)],
                Token(SyntaxKind.CloseParenthesisToken, ")"),
                Token(SyntaxKind.ColonToken, ":"),
                new TypeReferenceSyntax(Token(SyntaxKind.IdentifierToken, "Void")),
                null,
                Token(SyntaxKind.ArrowToken, "=>"),
                fill);
        }
        bool optional = letters[0] == 'O';
        string letter = optional ? letters[1..] : letters;
        SyntaxToken? question = optional ? Token(SyntaxKind.QuestionToken, "?") : null;
        TypeReferenceSyntax Simple(string type) =>
            new(Token(SyntaxKind.IdentifierToken, type), questionToken: question);
        TypeReferenceSyntax ListOf(string element) => new(
            Token(SyntaxKind.IdentifierToken, "List"),
            Token(SyntaxKind.LessToken, "<"),
            [new TypeReferenceSyntax(Token(SyntaxKind.IdentifierToken, element))],
            [],
            Token(SyntaxKind.GreaterToken, ">"));
        TypeReferenceSyntax type = letter switch
        {
            "S" => Simple("String"),
            "I" => Simple("Int"),
            "F" => Simple("Float"),
            "B" => Simple("Bool"),
            "L" => ListOf("Node"),
            "E" => ListOf("Element"),
            _ => Simple("Node")
        };
        return new AnonymousFunctionExpressionSyntax(
            Token(SyntaxKind.FunKeyword, "fun"),
            Token(SyntaxKind.OpenParenthesisToken, "("),
            [],
            Token(SyntaxKind.CloseParenthesisToken, ")"),
            Token(SyntaxKind.ColonToken, ":"),
            type,
            null,
            Token(SyntaxKind.ArrowToken, "=>"),
            value);
    }

    /// <summary><c>fun(__fx_out: List&lt;Node&gt;): Void { __ui.add(__fx_out, value); }</c>, <c>add</c> one of std.ui's fx_kX.</summary>
    private static AnonymousFunctionExpressionSyntax UiFillerOf(ExpressionSyntax value, string add)
    {
        int at = value.Span.Start;
        SyntaxToken Token(SyntaxKind kind, string text) => new(kind, at, text);
        SyntaxToken output = Token(SyntaxKind.IdentifierToken, "__fx_out");
        CallExpressionSyntax fill = new(
            new MemberAccessExpressionSyntax(
                new NameExpressionSyntax(Token(SyntaxKind.IdentifierToken, UiAlias)),
                Token(SyntaxKind.DotToken, "."),
                Token(SyntaxKind.IdentifierToken, add)),
            Token(SyntaxKind.OpenParenthesisToken, "("),
            [new NameExpressionSyntax(output), value],
            Token(SyntaxKind.CloseParenthesisToken, ")"));
        TypeReferenceSyntax nodes = new(
            Token(SyntaxKind.IdentifierToken, "List"),
            Token(SyntaxKind.LessToken, "<"),
            [new TypeReferenceSyntax(Token(SyntaxKind.IdentifierToken, "Node"))],
            [],
            Token(SyntaxKind.GreaterToken, ">"));
        return new AnonymousFunctionExpressionSyntax(
            Token(SyntaxKind.FunKeyword, "fun"),
            Token(SyntaxKind.OpenParenthesisToken, "("),
            [new ParameterSyntax(output, Token(SyntaxKind.ColonToken, ":"), nodes)],
            Token(SyntaxKind.CloseParenthesisToken, ")"),
            Token(SyntaxKind.ColonToken, ":"),
            new TypeReferenceSyntax(Token(SyntaxKind.IdentifierToken, "Void")),
            new BlockStatementSyntax(
                Token(SyntaxKind.OpenBraceToken, "{"),
                [new ExpressionStatementSyntax(fill)],
                Token(SyntaxKind.CloseBraceToken, "}")),
            null,
            null);
    }

    // ───────────────────────────── which values follow a state ─────────────────────────────

    private HashSet<string>? _uiReactiveFunctions;

    /// <summary>
    /// The names of the functions that may read a state when called: those whose body reads one
    /// (<c>__ui.sg_t</c>, <c>__ui.sg_d</c>: a store's fields, a state read) or calls such a function, in any module.
    /// By name: two functions of one name count together, which only ever makes a hole follow more.
    /// A component (an upper-case name in a .fletx file) is not one: its body runs with no observer.
    /// </summary>
    private HashSet<string> UiReactiveFunctions()
    {
        if (_uiReactiveFunctions is not null)
            return _uiReactiveFunctions;
        List<(string Name, HashSet<string> Calls, bool Reads)> functions = [];
        foreach (SourceModule module in _sourceGraph.Modules)
        {
            bool markup = Lexing.Lexer.IsMarkupFile(module.SyntaxTree.Text.FilePath);
            foreach (StatementSyntax statement in module.SyntaxTree.Root.Statements)
            {
                if (UnwrapExport(statement) is not FunctionDeclarationSyntax { Body: { } body } function)
                    continue;
                string name = function.Identifier.Text;
                if (markup && name.Length > 0 && char.IsAsciiLetterUpper(name[0]))
                    continue;
                HashSet<string> calls = new(StringComparer.Ordinal);
                bool reads = false;
                foreach (CallExpressionSyntax call in body.DescendantsAndSelf().OfType<CallExpressionSyntax>())
                {
                    string? callee = call.Target switch
                    {
                        NameExpressionSyntax bare => bare.IdentifierToken.Text,
                        MemberAccessExpressionSyntax member => member.NameToken.Text,
                        _ => null
                    };
                    if (callee is "sg_t" or "sg_d")
                        reads = true;
                    else if (callee is not null)
                        calls.Add(callee);
                }
                functions.Add((name, calls, reads));
            }
        }
        HashSet<string> reactive = new(functions.Where(function => function.Reads).Select(function => function.Name),
            StringComparer.Ordinal);
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach ((string name, HashSet<string> calls, bool _) in functions)
            {
                if (!reactive.Contains(name) && calls.Overlaps(reactive))
                    grew |= reactive.Add(name);
            }
        }
        // std.ui's own reads are not a page's functions.
        reactive.Remove("sg_d");
        return _uiReactiveFunctions = reactive;
    }

    /// <summary>
    /// True when evaluating <paramref name="node"/> may read a state: it reads one, calls a function that may, or
    /// calls a function held in a variable (which nothing is known of). Not looked into: a function written there
    /// and not called at once (it runs later), and an element nested in the value (its holes follow for themselves).
    /// </summary>
    private bool UiMayReadState(SyntaxNode? node)
    {
        if (node is null)
            return false;
        Stack<SyntaxNode> pending = new();
        pending.Push(node);
        HashSet<string> reactive = UiReactiveFunctions();
        while (pending.Count > 0)
        {
            SyntaxNode current = pending.Pop();
            if (current is AnonymousFunctionExpressionSyntax)
                continue;
            if (current is CallExpressionSyntax call)
            {
                // A function called where it is written runs now: its body counts.
                if (call.Target is ParenthesizedExpressionSyntax { Expression: AnonymousFunctionExpressionSyntax called })
                {
                    if (called.Body is not null)
                        pending.Push(called.Body);
                    if (called.ExpressionBody is not null)
                        pending.Push(called.ExpressionBody);
                }
                else if (call.Target is MemberAccessExpressionSyntax
                         {
                             Receiver: NameExpressionSyntax { IdentifierToken.Text: UiAlias }
                         } ui)
                {
                    string function = ui.NameToken.Text;
                    if (function is "sg_t" or "sg_d")
                        return true;
                    if (function is "fx_root" or "fx_nil")
                        continue;
                    // An element built by statements: its function runs now.
                    if (function == "fx_build" && call.Arguments is [AnonymousFunctionExpressionSyntax { Body: { } building }])
                    {
                        pending.Push(building);
                        continue;
                    }
                    // A for among a component's children: its items are listed now (the functions that render
                    // them, written inside, are not looked into: each is a function, skipped above).
                    if (function == "fx_list" && call.Arguments is [AnonymousFunctionExpressionSyntax { Body: { } listed }])
                    {
                        foreach (StatementSyntax statement in listed.Statements)
                            pending.Push(statement);
                    }
                }
                else if (call.Target is NameExpressionSyntax bare)
                {
                    string name = bare.IdentifierToken.Text;
                    if (reactive.Contains(name) ||
                        TryLookupVariable(name, out VariableSymbol? symbol) && symbol is not null)
                    {
                        return true;
                    }
                }
                else if (call.Target is MemberAccessExpressionSyntax member &&
                         reactive.Contains(member.NameToken.Text) &&
                         member.Receiver is NameExpressionSyntax receiver &&
                         _currentModule.Source.ModuleAliases.Contains(receiver.IdentifierToken.Text))
                {
                    return true;
                }
            }
            foreach (SyntaxNode child in current.GetChildren())
                pending.Push(child);
        }
        return false;
    }

    /// <summary>
    /// A for among an element's children: <c>__ui.fx_each(holes, index, sole, items)</c> shows the items once, and
    /// <c>fx_eachR</c> follows the states read to list them (the items, their keys), keeping each item's nodes by key.
    /// </summary>
    private bool TryCompileUiEach(CallExpressionSyntax call, string? expectedType)
    {
        if (call.Target is not MemberAccessExpressionSyntax
            {
                IsSafe: false,
                Receiver: NameExpressionSyntax { IdentifierToken.Text: UiAlias },
                NameToken.Text: "fx_each"
            } target ||
            call.Arguments.Count != 4 ||
            call.Arguments[3] is not AnonymousFunctionExpressionSyntax { Body: { } body })
        {
            return false;
        }
        // The functions that render the items run later; the list is what is read now.
        bool follows = false;
        foreach (StatementSyntax statement in body.Statements)
        {
            if (statement is ForStatementSyntax loop)
                follows |= UiMayReadState(loop.Collection) || loop.Body.Statements.Any(UiMayReadState);
        }
        if (!follows)
            return false;
        CompileCallExpression(new CallExpressionSyntax(
            new MemberAccessExpressionSyntax(
                target.Receiver,
                target.DotToken,
                new SyntaxToken(SyntaxKind.IdentifierToken, target.NameToken.Position, "fx_eachR")),
            call.OpenParenthesisToken,
            call.Arguments,
            call.CloseParenthesisToken), expectedType);
        return true;
    }

    private bool TryCompileUiCall(CallExpressionSyntax call, string? expectedType)
    {
        if (TryCompileUiEach(call, expectedType))
            return true;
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
            "fx_node" => "a for shows a node, a String, an Int or a Float",
            "sg_on" => "a component returns a Node or an Element",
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
