using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Language;

/// <summary>
/// The declarations a call in this file can reach, and the one it most likely reaches, for signature help, hover
/// and go to definition on overloaded names (FROGLET_SPEC.md §10, "Named constructors and disjoint overloads").
/// </summary>
/// <remarks>
/// The server reads syntax, not the compiler's binding, because the code being typed rarely compiles. Argument
/// types are guessed from what the file states: literals, typed variables and parameters, constructions. A guess
/// that is unknown fits every parameter, so the pick degrades to the first overload whose arity and names fit,
/// never to a wrong one the arguments exclude. Overloads are disjoint, so once the arguments are typed the pick
/// is the compiler's choice.
/// </remarks>
public static class OverloadPicker
{
    /// <summary>One declaration a call can reach.</summary>
    /// <param name="Label">How it is shown: <c>describe(value: Int): String</c>.</param>
    /// <param name="Name">The name of the declaration: the function, method or constructor name.</param>
    /// <param name="NameSpan">Where its name is, for go to definition.</param>
    public sealed record Callable(
        string Label,
        string Name,
        IReadOnlyList<ParameterSyntax> Parameters,
        TextSpan NameSpan,
        DeclarationKind Kind);

    /// <summary>The declarations in this file that <paramref name="call"/> can reach, in declaration order.</summary>
    public static IReadOnlyList<Callable> CandidatesFor(SyntaxTree tree, CallExpressionSyntax call)
    {
        Dictionary<string, ClassDeclarationSyntax> classes = Classes(tree);
        List<Callable> found = [];
        switch (call.Target)
        {
            case NameExpressionSyntax name when classes.TryGetValue(name.IdentifierToken.Text, out ClassDeclarationSyntax? type):
                found.AddRange(type.Members.OfType<ConstructorDeclarationSyntax>()
                    .Where(constructor => constructor.NameToken is null)
                    .Select(constructor => Describe(type.Identifier.Text, constructor)));
                break;
            case NameExpressionSyntax name:
                found.AddRange(Functions(tree.Root, insideType: false)
                    .Where(function => function.Identifier.Text == name.IdentifierToken.Text)
                    .Select(function => Describe(function, DeclarationKind.Function)));
                break;
            case MemberAccessExpressionSyntax member when member.Receiver is NameExpressionSyntax receiver &&
                                                          classes.TryGetValue(receiver.IdentifierToken.Text, out ClassDeclarationSyntax? type):
                found.AddRange(type.Members.OfType<ConstructorDeclarationSyntax>()
                    .Where(constructor => constructor.NameToken?.Text == member.NameToken.Text)
                    .Select(constructor => Describe(type.Identifier.Text, constructor)));
                found.AddRange(type.Members.OfType<FunctionDeclarationSyntax>()
                    .Where(function => function.IsStatic && function.Identifier.Text == member.NameToken.Text)
                    .Select(function => Describe(function, DeclarationKind.Method)));
                break;
            case MemberAccessExpressionSyntax member:
                found.AddRange(Functions(tree.Root, insideType: true)
                    .Where(function => !function.IsStatic && function.Identifier.Text == member.NameToken.Text)
                    .Select(function => Describe(function, DeclarationKind.Method)));
                if (found.Count == 0)
                {
                    found.AddRange(Functions(tree.Root, insideType: false)
                        .Where(function => function.Identifier.Text == member.NameToken.Text)
                        .Select(function => Describe(function, DeclarationKind.Function)));
                }
                break;
        }
        return found;
    }

    /// <summary>
    /// The index of the candidate the call reaches: the first one its arguments do not exclude, preferring the one
    /// whose parameters the guessed argument types match best.
    /// </summary>
    public static int Pick(SyntaxTree tree, CallExpressionSyntax call, IReadOnlyList<Callable> candidates)
    {
        int best = -1;
        int bestScore = int.MinValue;
        Dictionary<string, ClassDeclarationSyntax> classes = Classes(tree);
        for (int index = 0; index < candidates.Count; index++)
        {
            int score = Score(tree, call, candidates[index], classes);
            if (score > bestScore)
            {
                best = index;
                bestScore = score;
            }
        }
        return Math.Max(best, 0);
    }

    // -1 for a candidate the arguments exclude; otherwise one point per argument whose guessed type is known
    // and fits, so the overload that explains the arguments wins over one that merely tolerates them.
    private static int Score(SyntaxTree tree, CallExpressionSyntax call, Callable candidate,
        Dictionary<string, ClassDeclarationSyntax> classes)
    {
        IReadOnlyList<ParameterSyntax> parameters = candidate.Parameters;
        int score = 0;
        int position = 0;
        foreach (ExpressionSyntax argument in call.Arguments)
        {
            ParameterSyntax? parameter;
            ExpressionSyntax value;
            if (argument is NamedArgumentSyntax named)
            {
                parameter = parameters.FirstOrDefault(candidateParameter => candidateParameter.Identifier.Text == named.Name);
                value = named.Expression;
            }
            else
            {
                parameter = position < parameters.Count ? parameters[position] : null;
                value = argument;
                position++;
            }
            if (parameter is null)
                return -1;
            if (value.Span.Length == 0)
                continue;
            string? guess = GuessType(tree, value, call.Span.Start);
            if (guess is null || parameter.Type is null)
                continue;
            if (!Fits(guess, parameter.Type.Name, classes))
                return -1;
            score++;
        }
        return score;
    }

    /// <summary>What the file says about an expression's type, or null when it does not say.</summary>
    public static string? GuessType(SyntaxTree tree, ExpressionSyntax expression, int before) => expression switch
    {
        LiteralExpressionSyntax { Value: long } => "Int",
        LiteralExpressionSyntax { Value: double } => "Float",
        LiteralExpressionSyntax { Value: string } => "String",
        LiteralExpressionSyntax { Value: bool } => "Bool",
        InterpolatedStringExpressionSyntax => "String",
        ListExpressionSyntax => "List",
        MapExpressionSyntax => "Map",
        ParenthesizedExpressionSyntax parenthesized => GuessType(tree, parenthesized.Expression, before),
        CallExpressionSyntax { Target: NameExpressionSyntax constructed }
            when Classes(tree).ContainsKey(constructed.IdentifierToken.Text) => constructed.IdentifierToken.Text,
        CallExpressionSyntax { Target: MemberAccessExpressionSyntax { Receiver: NameExpressionSyntax constructed } member }
            when Classes(tree).TryGetValue(constructed.IdentifierToken.Text, out ClassDeclarationSyntax? type) &&
                 type.Members.OfType<ConstructorDeclarationSyntax>().Any(constructor =>
                     constructor.NameToken?.Text == member.NameToken.Text) => constructed.IdentifierToken.Text,
        NameExpressionSyntax name => GuessNameType(tree, name.IdentifierToken.Text, before),
        _ => null
    };

    private static string? GuessNameType(SyntaxTree tree, string name, int before)
    {
        string? found = null;
        foreach (SyntaxNode node in tree.Root.DescendantsAndSelf())
        {
            if (node.Span.Start >= before)
                continue;
            switch (node)
            {
                case VariableDeclarationSyntax variable when variable.Identifier.Text == name:
                    found = variable.Type?.Name ??
                        (variable.Initializer is { } initializer ? GuessType(tree, initializer, variable.Span.Start) : null);
                    break;
                case ParameterSyntax parameter when parameter.Identifier.Text == name:
                    found = parameter.Type?.Name;
                    break;
            }
        }
        return found is "Any" ? null : found;
    }

    private static readonly HashSet<string> Numbers = new(StringComparer.Ordinal)
    {
        "Int", "Float", "Number", "Int8", "Int16", "Int32", "Int64", "UInt8", "UInt16", "UInt32", "UInt64",
        "Float32", "Float64", "Duration", "Angle"
    };

    private static bool Fits(string argument, string parameter, Dictionary<string, ClassDeclarationSyntax> classes)
    {
        if (parameter is "Any")
            return true;
        string target = parameter.EndsWith('?') ? parameter[..^1] : parameter;
        if (argument == target)
            return true;
        if (Numbers.Contains(argument) && Numbers.Contains(target))
            return true;
        int generic = target.IndexOf('<');
        if (generic > 0 && target[..generic] == argument)
            return true;
        // A class may implement an interface the file does not show, so an interface parameter is not excluded.
        if (!classes.ContainsKey(target) && classes.ContainsKey(argument) && !Numbers.Contains(target) &&
            target is not ("String" or "Bool" or "List" or "Map"))
            return true;
        // A subclass reaches its base classes.
        for (string? current = argument;
             current is not null && classes.TryGetValue(current, out ClassDeclarationSyntax? type);
             current = type.BaseType?.Name)
        {
            if (current == target)
                return true;
        }
        return false;
    }

    private static Dictionary<string, ClassDeclarationSyntax> Classes(SyntaxTree tree)
    {
        Dictionary<string, ClassDeclarationSyntax> classes = new(StringComparer.Ordinal);
        foreach (ClassDeclarationSyntax type in tree.Root.DescendantsAndSelf().OfType<ClassDeclarationSyntax>())
            classes.TryAdd(type.Identifier.Text, type);
        return classes;
    }

    /// <summary>The functions of the file: the members of classes and interfaces, or every other one.</summary>
    private static IEnumerable<FunctionDeclarationSyntax> Functions(SyntaxNode root, bool insideType)
    {
        HashSet<FunctionDeclarationSyntax> members = [];
        foreach (SyntaxNode node in root.DescendantsAndSelf())
        {
            IEnumerable<StatementSyntax> body = node switch
            {
                ClassDeclarationSyntax type => type.Members,
                InterfaceDeclarationSyntax contract => contract.Members,
                _ => []
            };
            foreach (FunctionDeclarationSyntax member in body.OfType<FunctionDeclarationSyntax>())
                members.Add(member);
        }
        return root.DescendantsAndSelf().OfType<FunctionDeclarationSyntax>()
            .Where(function => members.Contains(function) == insideType);
    }

    private static Callable Describe(FunctionDeclarationSyntax function, DeclarationKind kind) => new(
        $"{function.Identifier.Text}({FormatParameters(function.Parameters)})" +
        (function.ReturnType is null ? string.Empty : $": {function.ReturnType.Name}"),
        function.Identifier.Text,
        function.Parameters,
        function.Identifier.Span,
        kind);

    private static Callable Describe(string typeName, ConstructorDeclarationSyntax constructor)
    {
        string name = constructor.NameToken is null ? typeName : $"{typeName}.{constructor.NameToken.Text}";
        return new Callable(
            $"{name}({FormatParameters(constructor.Parameters)})",
            constructor.NameToken?.Text ?? "init",
            constructor.Parameters,
            constructor.NameToken?.Span ?? constructor.InitKeyword.Span,
            DeclarationKind.Constructor);
    }

    /// <summary>The parameters as written: the name alone when untyped, <c>name: Type</c> otherwise.</summary>
    public static string FormatParameters(IReadOnlyList<ParameterSyntax> parameters) =>
        string.Join(", ", parameters.Select(FormatParameter));

    public static string FormatParameter(ParameterSyntax parameter) =>
        (parameter.IsReference ? "ref " : string.Empty) +
        (parameter.Type is null ? parameter.Identifier.Text : $"{parameter.Identifier.Text}: {parameter.Type.Name}");
}
