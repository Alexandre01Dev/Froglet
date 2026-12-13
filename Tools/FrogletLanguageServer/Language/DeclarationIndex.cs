using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Language;

/// <summary>What kind of thing a declaration declares.</summary>
public enum DeclarationKind
{
    Variable,
    Constant,
    Function,
    Method,
    Constructor,
    Class,
    Struct,
    Interface,
    Parameter,
    Event,
    Field,
    Import,
    Record,
    Enum,
    EnumMember,
}

/// <summary>One named thing declared in a source file.</summary>
public sealed record Declaration(
    string Name,
    DeclarationKind Kind,
    TextSpan NameSpan,
    TextSpan FullSpan,
    string? Detail,
    IReadOnlyList<Declaration> Children)
{
    /// <summary>Declarations visible from within this one's body, e.g. a function's parameters.</summary>
    public IReadOnlyList<Declaration> Scoped { get; init; } = [];

    /// <summary>
    /// The only span this declaration is visible in, or null when it follows the ordinary rules: a binding of a match
    /// arm's type pattern lives in its arm, and an <c>is</c> binding in the branch its condition guards.
    /// </summary>
    public TextSpan? VisibleWithin { get; init; }

    /// <summary>Whether this declaration is preceded by <c>export</c>.</summary>
    public bool IsExported { get; init; }
}

/// <summary>
/// Walks a syntax tree and collects everything it declares.
/// </summary>
/// <remarks>
/// One walk answers three questions the editor asks separately — the document outline, what to
/// offer in completion, and where a name is defined. Deriving them from a single index keeps
/// the three answers consistent; computing them independently is how an outline and a
/// "go to definition" end up disagreeing about the same file.
/// </remarks>
public static class DeclarationIndex
{
    /// <summary>Collects the top-level declarations of a compilation unit, nested ones included.</summary>
    public static IReadOnlyList<Declaration> Build(SyntaxNode root) => Collect(root);

    /// <summary>Every declaration in the file, flattened, outermost first.</summary>
    public static IEnumerable<Declaration> Flatten(IEnumerable<Declaration> declarations)
    {
        foreach (Declaration declaration in declarations)
        {
            yield return declaration;

            foreach (Declaration nested in Flatten(declaration.Children))
                yield return nested;

            foreach (Declaration scoped in declaration.Scoped)
                yield return scoped;
        }
    }

    /// <summary>
    /// Declarations in scope at an offset: the file's own, plus the parameters and locals of
    /// every declaration whose body encloses that offset.
    /// </summary>
    public static IEnumerable<Declaration> InScopeAt(IReadOnlyList<Declaration> declarations, int offset)
    {
        foreach (Declaration declaration in declarations)
        {
            if (declaration.VisibleWithin is { } within && !SyntaxNavigator.Contains(within, offset))
                continue;

            yield return declaration;

            if (!SyntaxNavigator.Contains(declaration.FullSpan, offset))
                continue;

            foreach (Declaration scoped in declaration.Scoped)
                yield return scoped;

            foreach (Declaration nested in InScopeAt(declaration.Children, offset))
                yield return nested;
        }
    }

    private static List<Declaration> Collect(SyntaxNode node)
    {
        List<Declaration> declarations = [];

        foreach (SyntaxNode child in node.GetChildren())
        {
            if (child is ExportDeclarationSyntax exportDeclaration)
            {
                Declaration? exported = Describe(exportDeclaration.Declaration);
                if (exported is not null)
                {
                    declarations.Add(exported with { IsExported = true });
                }
                else
                {
                    foreach (Declaration inner in Collect(exportDeclaration.Declaration))
                        declarations.Add(inner with { IsExported = true });
                }
                continue;
            }

            // Bindings a pattern, type test, or for-in loop introduces, visible only in their body/scope.
            declarations.AddRange(DescribeNarrowingBindings(child));
            declarations.AddRange(DescribeLoopBindings(child));
            Declaration? declaration = Describe(child);

            if (declaration is not null)
                declarations.Add(declaration);
            else
                declarations.AddRange(Collect(child));
        }

        return declarations;
    }

    private static IEnumerable<Declaration> DescribeLoopBindings(SyntaxNode node)
    {
        if (node is not ForStatementSyntax loop)
            yield break;

        if (loop.Identifier.Text.Length > 0)
        {
            yield return new Declaration(
                loop.Identifier.Text,
                DeclarationKind.Variable,
                loop.Identifier.Span,
                loop.Span,
                null,
                []);
        }

        foreach (SyntaxToken extra in loop.AdditionalIdentifiers)
        {
            if (extra.Text.Length > 0)
            {
                yield return new Declaration(
                    extra.Text,
                    DeclarationKind.Variable,
                    extra.Span,
                    loop.Span,
                    null,
                    []);
            }
        }
    }

    private static Declaration? Describe(SyntaxNode node) => node switch
    {
        IncludeDeclarationSyntax { Alias: { Text.Length: > 0 } alias } include => new Declaration(
            alias.Text, DeclarationKind.Import, alias.Span, include.Span, include.ModuleQualifiedName, []),

        FunctionDeclarationSyntax function => new Declaration(
            function.Identifier.Text,
            function.IsStatic ? DeclarationKind.Function : DeclarationKind.Method,
            function.Identifier.Span,
            function.Span,
            FormatSignature(function),
            function.Body is null ? [] : Collect(function.Body))
        {
            Scoped = [.. function.Parameters.Select(DescribeParameter)],
        },

        ConstructorDeclarationSyntax constructor => new Declaration(
            constructor.NameToken?.Text ?? "init",
            DeclarationKind.Constructor,
            constructor.NameToken?.Span ?? constructor.InitKeyword.Span,
            constructor.Span,
            $"({string.Join(", ", constructor.Parameters.Select(parameter => parameter.Type is null
                ? parameter.Identifier.Text
                : $"{parameter.Identifier.Text}: {DescribeType(parameter.Type)}"))})",
            Collect(constructor.Body))
        {
            Scoped = [.. constructor.Parameters.Select(DescribeParameter)],
        },

        ClassDeclarationSyntax type => new Declaration(
            type.Identifier.Text,
            type.IsStruct ? DeclarationKind.Struct : DeclarationKind.Class,
            type.Identifier.Span,
            type.Span,
            type.BaseType is null ? null : $"extends {DescribeType(type.BaseType)}",
            CollectMembers(type)),

        InterfaceDeclarationSyntax contract => new Declaration(
            contract.Identifier.Text,
            DeclarationKind.Interface,
            contract.Identifier.Span,
            contract.Span,
            null,
            Collect(contract)),

        VariableDeclarationSyntax variable when variable.Identifier.Text.Length > 0 => new Declaration(
            variable.Identifier.Text,
            variable.Keyword?.Kind == SyntaxKind.ConstKeyword
                ? DeclarationKind.Constant
                : DeclarationKind.Variable,
            variable.Identifier.Span,
            variable.Span,
            variable.Type is not null ? DescribeType(variable.Type) : DescribeCastType(variable.Initializer),
            []),

        // An extern block's members reach module scope as declarations of their own (the parser flattens the block):
        // a handle is the Disposable class the compiler writes for it, a constant a typed literal.
        ExternHandleDeclarationSyntax handle when handle.Identifier.Text.Length > 0 => new Declaration(
            handle.Identifier.Text,
            DeclarationKind.Class,
            handle.Identifier.Span,
            handle.Span,
            $"handle of \"{handle.LibraryName}\", released by {handle.CloseSymbol.Text}",
            []),

        ExternConstantDeclarationSyntax constant when constant.Identifier.Text.Length > 0 => new Declaration(
            constant.Identifier.Text,
            DeclarationKind.Constant,
            constant.Identifier.Span,
            constant.Span,
            DescribeType(constant.Type),
            []),

        RecordDeclarationSyntax record when record.Identifier.Text.Length > 0 => new Declaration(
            record.Identifier.Text,
            DeclarationKind.Record,
            record.Identifier.Span,
            record.Span,
            $"({string.Join(", ", record.Fields.Select(field => $"{field.Identifier.Text}: {DescribeType(field.Type)}"))})",
            [.. record.Fields.Select(DescribeRecordField)]),

        EnumDeclarationSyntax @enum when @enum.Identifier.Text.Length > 0 => new Declaration(
            @enum.Identifier.Text,
            DeclarationKind.Enum,
            @enum.Identifier.Span,
            @enum.Span,
            null,
            [.. @enum.Variants.Where(variant => variant.Identifier.Text.Length > 0).Select(DescribeEnumVariant)]),

        EventDeclarationSyntax @event when @event.PathSegments.Count > 0 => new Declaration(
            string.Join(".", @event.PathSegments.Select(segment => segment.Text)),
            DeclarationKind.Event,
            @event.PathSegments[^1].Span,
            @event.Span,
            null,
            Collect(@event.Body))
        {
            Scoped = [.. @event.Parameters.Select(DescribeParameter)],
        },

        _ => null,
    };

    private static List<Declaration> CollectMembers(ClassDeclarationSyntax type)
    {
        List<Declaration> members = [];

        foreach (StatementSyntax member in type.Members)
        {
            Declaration? declaration = Describe(member);
            if (declaration is null)
                continue;

            // A variable declared directly in a class body is a field, not a local.
            members.Add(declaration.Kind == DeclarationKind.Variable
                ? declaration with { Kind = DeclarationKind.Field }
                : declaration);
        }

        return members;
    }

    private static Declaration DescribeParameter(ParameterSyntax parameter) => new(
        parameter.Identifier.Text,
        DeclarationKind.Parameter,
        parameter.Identifier.Span,
        parameter.Span,
        parameter.Type is null ? null : DescribeType(parameter.Type),
        []);

    private static Declaration DescribeRecordField(RecordFieldSyntax field) => new(
        field.Identifier.Text,
        DeclarationKind.Field,
        field.Identifier.Span,
        field.Span,
        DescribeType(field.Type),
        []);

    private static Declaration DescribeEnumVariant(EnumVariantSyntax variant) => new(
        variant.Identifier.Text,
        DeclarationKind.EnumMember,
        variant.Identifier.Span,
        variant.Span,
        variant.PayloadTypes.Count == 0 ? null : $"({string.Join(", ", variant.PayloadTypes.Select(DescribeType))})",
        []);

    private static string FormatSignature(FunctionDeclarationSyntax function)
    {
        string parameters = string.Join(", ", function.Parameters.Select(parameter =>
            parameter.Type is null
                ? parameter.Identifier.Text
                : $"{parameter.Identifier.Text}: {DescribeType(parameter.Type)}"));

        string returns = function.ReturnType is null ? string.Empty : $": {DescribeType(function.ReturnType)}";
        return $"({parameters}){returns}";
    }

    /// <summary>
    /// The type a cast gives an initializer: <c>var e = thing as Enemy</c> is an <c>Enemy</c>, and
    /// <c>var e = thing as? Enemy</c> an <c>Enemy?</c>.
    /// </summary>
    internal static string? DescribeCastType(ExpressionSyntax? initializer)
    {
        while (initializer is ParenthesizedExpressionSyntax parenthesized)
            initializer = parenthesized.Expression;
        if (initializer is not CastExpressionSyntax { Type.NameToken.Text.Length: > 0 } cast)
            return null;
        string target = DescribeType(cast.Type);
        return cast.IsSafe && !target.EndsWith('?') ? target + "?" : target;
    }

    /// <summary>
    /// The names a match arm's type patterns bind (<c>Enemy e =&gt;</c>), visible in that arm, and the name an
    /// <c>is</c> test binds in the <c>if</c> or <c>while</c> it guards, visible in its condition and body.
    /// </summary>
    private static IEnumerable<Declaration> DescribeNarrowingBindings(SyntaxNode node)
    {
        switch (node)
        {
            case MatchArmSyntax { VariantPattern: { } pattern } arm:
                foreach (TypePatternSyntax typed in pattern.DescendantsAndSelf().OfType<TypePatternSyntax>())
                {
                    if (typed.Discards || typed.Identifier.Text.Length == 0)
                        continue;
                    yield return new Declaration(typed.Identifier.Text, DeclarationKind.Variable, typed.Identifier.Span,
                        typed.Span, DescribeType(typed.Type), []) { VisibleWithin = arm.Span };
                }
                break;
            case IfStatementSyntax { Condition: IsExpressionSyntax { BindingIdentifier: { } binding } test } statement:
                yield return Binding(binding, test, TextSpan.FromBounds(test.Span.Start, statement.ThenStatement.Span.End));
                break;
            case WhileStatementSyntax { Condition: IsExpressionSyntax { BindingIdentifier: { } binding } test } loop:
                yield return Binding(binding, test, TextSpan.FromBounds(test.Span.Start, loop.Body.Span.End));
                break;
            case IfExpressionSyntax { Condition: IsExpressionSyntax { BindingIdentifier: { } binding } test } conditional:
                yield return Binding(binding, test,
                    TextSpan.FromBounds(test.Span.Start, conditional.ThenExpression.Span.End));
                break;
        }

        static Declaration Binding(SyntaxToken binding, IsExpressionSyntax test, TextSpan within) => new(
            binding.Text, DeclarationKind.Variable, binding.Span, test.Span, DescribeType(test.Type), [])
        {
            VisibleWithin = within,
        };
    }

    // The written form, type arguments and nullable suffix included: `List<Int>?` says more than `List`.
    private static string DescribeType(TypeReferenceSyntax type) =>
        type.NameToken.Text.Length > 0 ? type.Name : "?";
}
