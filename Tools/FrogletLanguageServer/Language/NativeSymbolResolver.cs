using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Language;

/// <summary>What a declaration of a host's native surface declares.</summary>
public enum NativeTargetKind
{
    Module,
    Function,
    Type,
    Member,
    Constructor,
    Event,
}

/// <summary>
/// One declaration of a host's native surface, named the way its <c>.fleti</c> contract names it.
/// </summary>
/// <param name="ModuleName">The native module that declares it, such as <c>std</c> or <c>http</c>.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Name">
/// Its own name: <c>print</c>, <c>List</c>, <c>add</c>, <c>game.update</c>; <c>init</c> for a constructor;
/// the module name for a module.
/// </param>
/// <param name="TypeName">The declaring type of a member or constructor, otherwise <see langword="null"/>.</param>
public sealed record NativeTarget(string ModuleName, NativeTargetKind Kind, string Name, string? TypeName = null)
{
    /// <summary>The constructor's name in a contract: <c>native init(…)</c>.</summary>
    public const string ConstructorName = "init";

    /// <summary>
    /// The key the contract reader files the declaration under: <c>print()</c>, <c>List</c>, <c>List.add</c>,
    /// <c>HttpServer.init</c>, <c>game.update</c>; empty for the module itself.
    /// </summary>
    /// <remarks>
    /// A function's key carries its parentheses because std declares both a conversion function
    /// <c>String(value)</c> and a type <c>String</c>: under one key, opening the type opened the function.
    /// </remarks>
    public string Key => KeyOf(Kind, Name, TypeName);

    /// <summary>The key of a declaration, as <see cref="Key"/> spells it.</summary>
    public static string KeyOf(NativeTargetKind kind, string name, string? typeName) => kind switch
    {
        NativeTargetKind.Module => string.Empty,
        NativeTargetKind.Member or NativeTargetKind.Constructor => $"{typeName}.{name}",
        NativeTargetKind.Function => $"{name}()",
        _ => name,
    };

    /// <summary>
    /// Whether a use that resolves to <paramref name="use"/> is a use of this declaration: the same
    /// declaration, or — for a type — a call of its constructor.
    /// </summary>
    public bool IsUsedBy(NativeTarget use)
    {
        if (!string.Equals(ModuleName, use.ModuleName, StringComparison.Ordinal))
            return false;

        if (Kind == use.Kind && string.Equals(Key, use.Key, StringComparison.Ordinal))
            return true;

        return Kind == NativeTargetKind.Type && use.Kind == NativeTargetKind.Constructor &&
            string.Equals(Name, use.TypeName, StringComparison.Ordinal);
    }

    /// <summary>The name a use of this declaration is written with in source.</summary>
    public string SourceName => Kind switch
    {
        NativeTargetKind.Constructor => TypeName ?? Name,
        NativeTargetKind.Event or NativeTargetKind.Module => Name[(Name.LastIndexOf('.') + 1)..],
        _ => Name,
    };
}

/// <summary>
/// What the name at a position denotes in the native surface.
/// </summary>
/// <param name="Targets">The declarations it may denote; one when <paramref name="IsExact"/>.</param>
/// <param name="IsExact">
/// False when the name is a member whose receiver's type the syntax does not tell: every native type
/// declaring a member of that name is then a candidate, and an editor shows the list.
/// </param>
/// <param name="Span">The name in the source.</param>
public sealed record NativeResolution(IReadOnlyList<NativeTarget> Targets, bool IsExact, TextSpan Span);

/// <summary>
/// Resolves a name in a Froglet file to the native declaration it denotes, from the syntax tree and the
/// host's native surface alone.
/// </summary>
/// <remarks>
/// <para>
/// One resolver serves go-to-definition, go-to-type-definition and find-references, in both directions:
/// a reference is a name this resolver maps to the declaration, so the editor can never jump from a use
/// to a declaration that the same declaration's reference list would not contain.
/// </para>
/// <para>
/// A name the file declares itself is never native: shadowing is the user's intent. A member is resolved
/// through the type of its receiver when the syntax states it — an annotation, a literal, a constructor
/// call, a native function's or member's declared return type — and otherwise left open to every native
/// type that declares a member of that name. There is no type checker for partial trees to ask, and a
/// guess presented as certain would be worse than a short list.
/// </para>
/// </remarks>
public static class NativeSymbolResolver
{
    /// <summary>How far an inference may follow variables and member chains before giving up.</summary>
    private const int MaximumInferenceDepth = 8;

    /// <summary>What the name at <paramref name="offset"/> denotes natively, or <see langword="null"/>.</summary>
    public static NativeResolution? Resolve(SyntaxTree tree, int offset, StandardLibraryIndex library) =>
        Resolve(tree, offset, library, DeclarationIndex.Build(tree.Root));

    /// <summary>The same, with the file's declarations already built.</summary>
    public static NativeResolution? Resolve(
        SyntaxTree tree, int offset, StandardLibraryIndex library, IReadOnlyList<Declaration> declarations)
    {
        Inference inference = new(tree, library, declarations);
        HashSet<string> activeModules = LanguageFeatures.ActiveModules(tree, library);

        foreach ((SyntaxNode node, SyntaxNode? parent) in Walk(tree.Root, null))
        {
            switch (node)
            {
                case MemberAccessExpressionSyntax access when Covers(access.NameToken, offset):
                    return ResolveMember(access, library, inference, activeModules);

                case NameExpressionSyntax name when Covers(name.IdentifierToken, offset):
                    return ResolveGlobal(
                        name.IdentifierToken,
                        library,
                        declarations,
                        activeModules,
                        isCall: parent is CallExpressionSyntax call && ReferenceEquals(call.Target, name),
                        isType: false);

                case TypeReferenceSyntax type when type.PathSegments.Count > 0 && type.PathSegments.Any(segment => Covers(segment, offset)):
                    return ResolveGlobal(type.PathSegments[^1], library, declarations, activeModules, isCall: false, isType: true);

                case EventDeclarationSyntax @event when @event.PathSegments.Any(segment => Covers(segment, offset)):
                    return ResolveEvent(@event, library, activeModules);

                case ImportDeclarationSyntax import when import.PathSegments.Any(segment => Covers(segment, offset)):
                    return ResolveModule(import.PathSegments, offset, library);

                case IncludeDeclarationSyntax include when include.PathSegments.Any(segment => Covers(segment, offset)):
                    return ResolveModule(include.PathSegments, offset, library);
            }
        }

        return null;
    }

    /// <summary>
    /// The native type of an expression, when the syntax states it: the type name without type arguments or
    /// nullable suffix (<c>List</c> for <c>List&lt;Int&gt;?</c>), or <see langword="null"/>.
    /// </summary>
    public static string? InferType(
        SyntaxTree tree, ExpressionSyntax expression, StandardLibraryIndex library, IReadOnlyList<Declaration> declarations) =>
        new Inference(tree, library, declarations).TypeOf(expression, 0);

    /// <summary>
    /// The full type text of an expression when the syntax states it, including type arguments and
    /// nullable suffix (<c>List&lt;Int&gt;?</c>), or <see langword="null"/>.
    /// </summary>
    internal static string? InferFullType(
        SyntaxTree tree, ExpressionSyntax expression, StandardLibraryIndex library, IReadOnlyList<Declaration> declarations) =>
        new Inference(tree, library, declarations).FullTypeOf(expression, 0);

    /// <summary>
    /// The type the name at <paramref name="offset"/> has or produces, as a type name: a variable's or
    /// parameter's type, a call's or member's result, a type reference's own type.
    /// </summary>
    public static string? TypeAt(SyntaxTree tree, int offset, StandardLibraryIndex library)
    {
        IReadOnlyList<Declaration> declarations = DeclarationIndex.Build(tree.Root);
        Inference inference = new(tree, library, declarations);

        foreach ((SyntaxNode node, SyntaxNode? parent) in Walk(tree.Root, null))
        {
            switch (node)
            {
                case MemberAccessExpressionSyntax access when Covers(access.NameToken, offset):
                    return inference.MemberResult(access, 0);

                case NameExpressionSyntax name when Covers(name.IdentifierToken, offset):
                    return parent is CallExpressionSyntax call && ReferenceEquals(call.Target, name)
                        ? inference.TypeOf(call, 0)
                        : inference.TypeOf(name, 0);

                case TypeReferenceSyntax type when type.PathSegments.Count > 0 && type.PathSegments.Any(segment => Covers(segment, offset)):
                    return BaseTypeName(type.PathSegments[^1].Text);

                case VariableDeclarationSyntax variable when Covers(variable.Identifier, offset):
                    return variable.Type is not null
                        ? BaseTypeName(variable.Type.Name)
                        : variable.Initializer is null ? null : inference.TypeOf(variable.Initializer, 0);

                case ParameterSyntax parameter when Covers(parameter.Identifier, offset):
                    return parameter.Type is null ? null : BaseTypeName(parameter.Type.Name);
            }
        }

        return null;
    }

    /// <summary>
    /// Every place in a file that uses <paramref name="target"/>, as this resolver understands uses: a name
    /// the resolver maps to it, exactly or as one of a member's candidates.
    /// </summary>
    public static IReadOnlyList<TextSpan> FindUses(SyntaxTree tree, NativeTarget target, StandardLibraryIndex library)
    {
        string name = target.SourceName;
        if (name.Length == 0)
            return [];

        IReadOnlyList<Declaration> declarations = DeclarationIndex.Build(tree.Root);
        List<TextSpan> spans = [];

        foreach ((SyntaxNode node, _) in Walk(tree.Root, null))
        {
            foreach (SyntaxToken token in CandidateTokens(node, target.Kind))
            {
                if (!string.Equals(token.Text, name, StringComparison.Ordinal))
                    continue;

                NativeResolution? resolution = Resolve(tree, token.Span.Start, library, declarations);
                if (resolution is not null && resolution.Targets.Any(target.IsUsedBy))
                    spans.Add(token.Span);
            }
        }

        return spans.DistinctBy(span => span.Start).OrderBy(span => span.Start).ToArray();
    }

    /// <summary>
    /// A written type reduced to the name of the type it denotes: <c>List</c> for <c>List&lt;Int&gt;?</c>,
    /// <see langword="null"/> for a function type or for a type no value can be a member of.
    /// </summary>
    public static string? BaseTypeName(string? written)
    {
        if (string.IsNullOrWhiteSpace(written))
            return null;

        string text = written.Trim();
        if (text.StartsWith("fun", StringComparison.Ordinal) && (text.Length == 3 || !char.IsLetterOrDigit(text[3])))
            return null;

        int generic = text.IndexOf('<');
        if (generic >= 0)
            text = text[..generic];

        text = text.TrimEnd('?', ' ');
        int dot = text.LastIndexOf('.');
        if (dot >= 0)
            text = text[(dot + 1)..];

        if (text.Length == 0 || !(char.IsLetter(text[0]) || text[0] == '_'))
            return null;

        // Nothing is a member of these: a receiver typed with one tells nothing about which member it calls.
        return text is "Any" or "Number" or "Void" or "Never" or "Null" ? null : text;
    }

    private static NativeResolution? ResolveGlobal(
        SyntaxToken token,
        StandardLibraryIndex library,
        IReadOnlyList<Declaration> declarations,
        IReadOnlySet<string> activeModules,
        bool isCall,
        bool isType)
    {
        string name = token.Text;

        // A name the file declares — anywhere in scope at this point — is the file's, not the host's.
        if (DeclarationIndex.InScopeAt(declarations, token.Span.Start)
            .Any(declaration => string.Equals(declaration.Name, name, StringComparison.Ordinal)))
        {
            return null;
        }

        LibraryEntry? function = null;
        LibraryEntry? type = null;
        LibraryEntry? @event = null;

        foreach (LibraryEntry entry in library.Globals)
        {
            if (!string.Equals(entry.Name, name, StringComparison.Ordinal) ||
                !activeModules.Contains(entry.ModuleName))
                continue;

            switch (entry.Kind)
            {
                case LibraryEntryKind.Function:
                    function ??= entry;
                    break;
                case LibraryEntryKind.Type:
                    type ??= entry;
                    break;
                case LibraryEntryKind.Event:
                    @event ??= entry;
                    break;
            }
        }

        NativeTarget? target;
        if (isType)
        {
            target = type is null ? null : new NativeTarget(type.ModuleName, NativeTargetKind.Type, type.Name);
        }
        else if (isCall)
        {
            // `String(x)` is a conversion function even though String is also a type; `HttpServer()`, with no
            // function of that name, constructs the type.
            target = function is not null
                ? function.DeclaringTypeName is { } constructed
                    ? new NativeTarget(function.ModuleName, NativeTargetKind.Constructor, NativeTarget.ConstructorName, constructed)
                    : new NativeTarget(function.ModuleName, NativeTargetKind.Function, function.Name)
                : type is not null
                    ? new NativeTarget(type.ModuleName, NativeTargetKind.Constructor, NativeTarget.ConstructorName, type.Name)
                    : null;
        }
        else
        {
            target = function is not null ? new NativeTarget(function.ModuleName, NativeTargetKind.Function, function.Name)
                : type is not null ? new NativeTarget(type.ModuleName, NativeTargetKind.Type, type.Name)
                : @event is not null ? new NativeTarget(@event.ModuleName, NativeTargetKind.Event, @event.Name)
                : null;
        }

        return target is null ? null : new NativeResolution([target], true, token.Span);
    }

    private static NativeResolution? ResolveMember(
        MemberAccessExpressionSyntax access,
        StandardLibraryIndex library,
        Inference inference,
        IReadOnlySet<string> activeModules)
    {
        string name = access.NameToken.Text;
        List<NativeTarget> candidates = [];

        foreach ((string typeName, IReadOnlyList<LibraryEntry> members) in
                 library.MembersByType.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            LibraryEntry? member = members.FirstOrDefault(entry =>
                activeModules.Contains(entry.ModuleName) && string.Equals(entry.Name, name, StringComparison.Ordinal));
            if (member is not null)
                candidates.Add(new NativeTarget(member.ModuleName, NativeTargetKind.Member, member.Name, typeName));
        }

        if (candidates.Count == 0)
            return null;

        string? receiver = inference.TypeOf(access.Receiver, 0);
        if (receiver is not null)
        {
            // A stated receiver type decides: its own member, or — a native type lacking it, a class of the
            // project, a type parameter — not a native one at all.
            NativeTarget? exact = candidates.FirstOrDefault(
                candidate => string.Equals(candidate.TypeName, receiver, StringComparison.Ordinal));
            return exact is null ? null : new NativeResolution([exact], true, access.NameToken.Span);
        }

        // Nothing states the receiver's type: every native type declaring the member is a candidate, never a
        // certainty — not even a single one, which a project class with a member of that name would contradict.
        return new NativeResolution(candidates, false, access.NameToken.Span);
    }

    private static NativeResolution? ResolveEvent(
        EventDeclarationSyntax declaration,
        StandardLibraryIndex library,
        IReadOnlySet<string> activeModules)
    {
        string name = declaration.EventName;
        LibraryEntry? entry = library.Globals.FirstOrDefault(candidate =>
            candidate.Kind == LibraryEntryKind.Event &&
            activeModules.Contains(candidate.ModuleName) &&
            string.Equals(candidate.Name, name, StringComparison.Ordinal));

        if (entry is null)
            return null;

        TextSpan span = TextSpan.FromBounds(declaration.PathSegments[0].Span.Start, declaration.PathSegments[^1].Span.End);
        return new NativeResolution([new NativeTarget(entry.ModuleName, NativeTargetKind.Event, entry.Name)], true, span);
    }

    private static NativeResolution? ResolveModule(IReadOnlyList<SyntaxToken> segments, int offset, StandardLibraryIndex library)
    {
        // `include http`, `import core.{…}`: the module named by the path up to the segment pointed at.
        int index = 0;
        while (index < segments.Count - 1 && !Covers(segments[index], offset))
            index++;

        string name = string.Join('.', segments.Take(index + 1).Select(segment => segment.Text));
        LibraryEntry? module = library.Modules.FirstOrDefault(
            candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal));

        return module is null
            ? null
            : new NativeResolution(
                [new NativeTarget(module.Name, NativeTargetKind.Module, module.Name)],
                true,
                TextSpan.FromBounds(segments[0].Span.Start, segments[index].Span.End));
    }

    private static IEnumerable<SyntaxToken> CandidateTokens(SyntaxNode node, NativeTargetKind kind)
    {
        switch (node)
        {
            case MemberAccessExpressionSyntax access when kind == NativeTargetKind.Member:
                yield return access.NameToken;
                break;
            case NameExpressionSyntax name when kind is NativeTargetKind.Function or NativeTargetKind.Type
                or NativeTargetKind.Constructor:
                yield return name.IdentifierToken;
                break;
            case TypeReferenceSyntax type when kind is NativeTargetKind.Type && type.PathSegments.Count > 0:
                yield return type.PathSegments[^1];
                break;
            case EventDeclarationSyntax @event when kind == NativeTargetKind.Event && @event.PathSegments.Count > 0:
                yield return @event.PathSegments[^1];
                break;
            case ImportDeclarationSyntax import when kind == NativeTargetKind.Module:
                foreach (SyntaxToken segment in import.PathSegments)
                    yield return segment;
                break;
            case IncludeDeclarationSyntax include when kind == NativeTargetKind.Module:
                foreach (SyntaxToken segment in include.PathSegments)
                    yield return segment;
                break;
        }
    }

    private static bool Covers(SyntaxToken token, int offset) =>
        token.Text.Length > 0 && offset >= token.Span.Start && offset <= token.Span.End;

    /// <summary>Every node with its parent, outermost first. The tree carries no parent links.</summary>
    private static IEnumerable<(SyntaxNode Node, SyntaxNode? Parent)> Walk(SyntaxNode node, SyntaxNode? parent)
    {
        Stack<(SyntaxNode Node, SyntaxNode? Parent)> pending = new();
        pending.Push((node, parent));

        while (pending.Count > 0)
        {
            (SyntaxNode current, SyntaxNode? currentParent) = pending.Pop();
            yield return (current, currentParent);

            List<SyntaxNode> children = current.GetChildren().ToList();
            for (int index = children.Count - 1; index >= 0; index--)
                pending.Push((children[index], current));
        }
    }

    /// <summary>Type inference from syntax, for one file.</summary>
    private sealed class Inference(SyntaxTree tree, StandardLibraryIndex library, IReadOnlyList<Declaration> declarations)
    {
        private Dictionary<int, VariableDeclarationSyntax>? _variablesByNameStart;
        private Froglet.Compilation.Semantics.FletNarrowingAnalysis? _narrowing;

        public bool IsNativeType(string name) =>
            library.MembersByType.ContainsKey(name) ||
            library.Globals.Any(entry => entry.Kind == LibraryEntryKind.Type && string.Equals(entry.Name, name, StringComparison.Ordinal));

        public string? TypeOf(ExpressionSyntax expression, int depth) =>
            BaseTypeName(FullTypeOf(expression, depth));

        public string? FullTypeOf(ExpressionSyntax expression, int depth)
        {
            if (depth > MaximumInferenceDepth)
                return null;

            return expression switch
            {
                ParenthesizedExpressionSyntax parenthesized => FullTypeOf(parenthesized.Expression, depth + 1),
                LiteralExpressionSyntax literal => literal.Value switch
                {
                    string => "String",
                    bool => "Bool",
                    double or float => "Float",
                    long or int => "Int",
                    null when literal.LiteralToken.Kind == SyntaxKind.NullKeyword => "Null",
                    _ => null,
                },
                InterpolatedStringExpressionSyntax => "String",
                ListExpressionSyntax => "List",
                MapExpressionSyntax => "Map",
                GenericConstructionExpressionSyntax { Type.BaseName: "typeOf" } when
                    !declarations.Any(d => d.Kind == DeclarationKind.Function && d.Name == "typeOf") => "TypeInfo",
                GenericConstructionExpressionSyntax construction => construction.Type.Name,
                CastExpressionSyntax cast => cast.IsSafe && !cast.Type.Name.EndsWith('?')
                    ? cast.Type.Name + "?"
                    : cast.Type.Name,
                CallExpressionSyntax call => CallFullResult(call, depth),
                MemberAccessExpressionSyntax access => MemberFullResult(access, depth),
                IndexExpressionSyntax index => IndexFullResult(index, depth),
                BinaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.QuestionQuestionToken } coalesce =>
                    CoalesceFullResult(coalesce, depth),
                MemberAssignmentExpressionSyntax memberAssign =>
                    memberAssign.OperatorToken.Kind == SyntaxKind.QuestionQuestionEqualsToken
                        ? MakeSafeIfNeeded(
                            CoalescedFullType(
                                MakeSafeIfNeeded(MemberFullResult(memberAssign.Target, depth + 1), true),
                                FullTypeOf(memberAssign.Expression, depth + 1)),
                            memberAssign.Target.IsSafe)
                        : FullTypeOf(memberAssign.Expression, depth + 1),
                IndexAssignmentExpressionSyntax indexAssign =>
                    indexAssign.OperatorToken.Kind == SyntaxKind.QuestionQuestionEqualsToken
                        ? MakeSafeIfNeeded(
                            CoalescedFullType(
                                MakeSafeIfNeeded(IndexFullResult(indexAssign.Target, depth + 1), true),
                                FullTypeOf(indexAssign.Expression, depth + 1)),
                            indexAssign.Target.IsSafe)
                        : FullTypeOf(indexAssign.Expression, depth + 1),
                NameExpressionSyntax name => NameFullType(name, depth),
                _ => null,
            };
        }

        public string? MemberResult(MemberAccessExpressionSyntax access, int depth) =>
            BaseTypeName(MemberFullResult(access, depth));

        private string? MemberFullResult(MemberAccessExpressionSyntax access, int depth)
        {
            string? receiver = BaseTypeName(FullTypeOf(access.Receiver, depth + 1));
            if (receiver is null)
                return null;

            Declaration? typeDecl = declarations.FirstOrDefault(declaration =>
                declaration.Kind is DeclarationKind.Class or DeclarationKind.Struct or DeclarationKind.Record or DeclarationKind.Interface &&
                string.Equals(declaration.Name, receiver, StringComparison.Ordinal));
            if (typeDecl is not null)
            {
                Declaration? memberDecl = typeDecl.Children.FirstOrDefault(child =>
                    string.Equals(child.Name, access.NameToken.Text, StringComparison.Ordinal));
                if (memberDecl is not null)
                {
                    string? memberType = memberDecl.Kind is DeclarationKind.Function or DeclarationKind.Method
                        ? FullReturnTypeOf(memberDecl.Detail)
                        : memberDecl.Detail;
                    return MakeSafeIfNeeded(memberType, access.IsSafe);
                }
            }

            if (!library.MembersByType.TryGetValue(receiver, out IReadOnlyList<LibraryEntry>? members))
                return null;

            LibraryEntry? member = members.FirstOrDefault(
                entry => string.Equals(entry.Name, access.NameToken.Text, StringComparison.Ordinal));
            return MakeSafeIfNeeded(member?.ReturnTypeName, access.IsSafe);
        }

        private string? IndexFullResult(IndexExpressionSyntax index, int depth)
        {
            string? receiver = FullTypeOf(index.Receiver, depth + 1);
            if (receiver is null)
                return null;

            string? elementType = null;
            if (Froglet.Runtime.FletTypeFacts.TryGetListElementType(receiver, out string listElement))
                elementType = listElement;
            else if (Froglet.Runtime.FletTypeFacts.TryGetMapTypes(receiver, out _, out string mapValue))
                elementType = mapValue;
            else if (Froglet.Runtime.FletTypeFacts.TryGetElementCollectionType(receiver, out _, out string collectionElement))
                elementType = collectionElement;
            else if (Froglet.Runtime.FletTypeFacts.TryGetKeyedCollectionType(receiver, out _, out _, out string keyedValue))
                elementType = keyedValue;

            return MakeSafeIfNeeded(elementType, index.IsSafe);
        }

        private string? CoalesceFullResult(BinaryExpressionSyntax coalesce, int depth) =>
            CoalescedFullType(FullTypeOf(coalesce.Left, depth + 1), FullTypeOf(coalesce.Right, depth + 1));

        private static string? CoalescedFullType(string? left, string? right)
        {
            if (left is null or "Null")
                return right;
            if (right is null)
                return left;
            if (right is "Any" || left is "Any")
                return "Any";
            string nonNullLeft = left.TrimEnd('?');
            return right == "Null" || right.EndsWith('?') ? nonNullLeft + "?" : nonNullLeft;
        }

        private static string? MakeSafeIfNeeded(string? typeName, bool isSafe)
        {
            if (typeName is null || !isSafe || typeName is "Any" or "Void" || typeName.EndsWith('?'))
                return typeName;
            return typeName + "?";
        }

        private string? CallFullResult(CallExpressionSyntax call, int depth)
        {
            switch (call.Target)
            {
                case MemberAccessExpressionSyntax access:
                    return MemberFullResult(access, depth);

                case NameExpressionSyntax name:
                {
                    string text = name.IdentifierToken.Text;
                    Declaration? declared = Innermost(text, name.Span.Start);
                    if (declared is not null)
                    {
                        return declared.Kind switch
                        {
                            DeclarationKind.Class or DeclarationKind.Struct or DeclarationKind.Record => declared.Name,
                            DeclarationKind.Function or DeclarationKind.Method => FullReturnTypeOf(declared.Detail),
                            _ => null,
                        };
                    }

                    LibraryEntry? function = library.Globals.FirstOrDefault(entry =>
                        entry.Kind == LibraryEntryKind.Function && string.Equals(entry.Name, text, StringComparison.Ordinal));
                    if (function is not null)
                        return function.DeclaringTypeName ?? function.ReturnTypeName;

                    return IsNativeType(text) ? text : null;
                }

                default:
                    return null;
            }
        }

        private string? NameFullType(NameExpressionSyntax name, int depth)
        {
            string text = name.IdentifierToken.Text;
            Declaration? declared = Innermost(text, name.Span.Start);

            if (declared is null)
                return IsNativeType(text) ? text : null;

            string? fullType = null;
            switch (declared.Kind)
            {
                case DeclarationKind.Variable or DeclarationKind.Constant or DeclarationKind.Parameter or DeclarationKind.Field:
                    if (declared.Detail is not null)
                        fullType = declared.Detail;
                    else if (Variables().TryGetValue(declared.NameSpan.Start, out VariableDeclarationSyntax? variable) &&
                             variable.Initializer is not null)
                        fullType = FullTypeOf(variable.Initializer, depth + 1);
                    break;

                case DeclarationKind.Class or DeclarationKind.Struct or DeclarationKind.Record or DeclarationKind.Enum:
                    return declared.Name;

                default:
                    return null;
            }

            if (declared.Kind is DeclarationKind.Variable or DeclarationKind.Constant or DeclarationKind.Parameter)
            {
                _narrowing ??= Froglet.Compilation.Semantics.FletNarrowingAnalysis.Analyze(tree);
                IReadOnlyList<Froglet.Compilation.Semantics.FletNarrowingFact> facts =
                    _narrowing.FindFacts(text, name.Span.Start);
                if (facts.Count > 0)
                {
                    string? tested = facts.LastOrDefault(fact => fact.TypeName is not null)?.TypeName;
                    fullType = tested is not null ? tested.TrimEnd('?') : fullType?.TrimEnd('?');
                }
            }

            return fullType;
        }

        private static string? FullReturnTypeOf(string? detail)
        {
            if (detail is null)
                return null;

            int close = detail.LastIndexOf(')');
            int colon = close < 0 ? -1 : detail.IndexOf(':', close);
            return colon < 0 ? null : detail[(colon + 1)..].Trim();
        }

        /// <summary>The innermost declaration of a name in scope at an offset: the last one scope yields.</summary>
        private Declaration? Innermost(string name, int offset) =>
            DeclarationIndex.InScopeAt(declarations, offset)
                .LastOrDefault(declaration => string.Equals(declaration.Name, name, StringComparison.Ordinal));

        private Dictionary<int, VariableDeclarationSyntax> Variables()
        {
            if (_variablesByNameStart is not null)
                return _variablesByNameStart;

            Dictionary<int, VariableDeclarationSyntax> variables = [];
            foreach (SyntaxNode node in tree.Root.DescendantsAndSelf())
            {
                if (node is VariableDeclarationSyntax variable)
                    variables.TryAdd(variable.Identifier.Span.Start, variable);
            }

            return _variablesByNameStart = variables;
        }

        /// <summary>The return type in a declaration detail such as <c>(a: Int): List&lt;Int&gt;</c>.</summary>
        private static string? ReturnTypeOf(string? detail)
        {
            if (detail is null)
                return null;

            int close = detail.LastIndexOf(')');
            int colon = close < 0 ? -1 : detail.IndexOf(':', close);
            return colon < 0 ? null : BaseTypeName(detail[(colon + 1)..]);
        }
    }
}
