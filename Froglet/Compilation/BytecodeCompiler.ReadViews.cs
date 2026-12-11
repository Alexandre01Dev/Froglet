using Froglet.Compilation.Semantics;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// <c>Read&lt;T&gt;</c> and the <c>readonly</c> parameter modifier: a deep read-only view of an object, checked here
/// and erased from everything the backends see (Docs/froglet/copy-control.md §3).
/// </summary>
/// <remarks>
/// <para>
/// A <c>Read&lt;T&gt;</c> is the <c>T</c> itself seen through a type that only reads, as <c>ReadList</c> is the List
/// itself: no wrapper, no allocation, no indirection. Everything read through it is read-only in turn
/// (<see cref="ApplyReadView"/>), writes through it are refused (FLET1289), a method is called through it only when
/// it does not change its object (<see cref="IsReadingMethod"/>, FLET1621), and it never converts back to a writable
/// <c>T</c> (FLET1215, FLET1217). The runtime contract of a <c>Read&lt;T&gt;</c> is the contract of <c>T</c>
/// (<see cref="EraseReadViews"/>), so the bytecode of a function taking one is the bytecode of the same function
/// taking a <c>T</c>.
/// </para>
/// <para>
/// One spelling per type (<see cref="NormalizeRead"/>): <c>Read</c> of a value that cannot change (a scalar, a
/// String, a function, an enum, a record of such values) is the value's type; <c>Read&lt;List&lt;E&gt;&gt;</c> is
/// <c>ReadList&lt;Read&lt;E&gt;&gt;</c> and <c>Read&lt;Map&lt;K, V&gt;&gt;</c> is
/// <c>ReadMap&lt;K, Read&lt;V&gt;&gt;</c>, which is how the existing views and <c>Read</c> are one family.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private const string ReadTypeName = "Read";

    /// <summary>Whether the program names <c>Read</c> or a <c>readonly</c> parameter anywhere.</summary>
    private bool? _usesReadViews;

    /// <summary>Set while a display function (print, str) checks its arguments: a view may be shown.</summary>
    private bool _readMayBecomeAny;

    private readonly Dictionary<FunctionBuilder, bool> _readingMethods = [];

    private bool UsesReadViews
    {
        get
        {
            _usesReadViews ??= _sourceGraph.Modules.Any(module => module.SyntaxTree.Root.DescendantsAndSelf().Any(node =>
                node is ParameterSyntax { IsReadonly: true } ||
                node is TypeReferenceSyntax { BaseName: ReadTypeName }));
            return _usesReadViews.Value;
        }
    }

    /// <summary>Whether a type, nullable or not, is <c>Read&lt;X&gt;</c>.</summary>
    internal static bool IsReadType(string typeName)
    {
        string bare = FletTypeFacts.GetNonNullableTypeName(typeName);
        return bare.StartsWith("Read<", StringComparison.Ordinal) && bare.EndsWith('>');
    }

    /// <summary><c>X</c> for <c>Read&lt;X&gt;</c> (nullability kept), the type itself otherwise.</summary>
    internal static string StripRead(string typeName)
    {
        bool nullable = FletTypeFacts.IsNullableType(typeName);
        string bare = FletTypeFacts.GetNonNullableTypeName(typeName);
        if (!bare.StartsWith("Read<", StringComparison.Ordinal) || !bare.EndsWith('>'))
            return typeName;
        string inner = bare[5..^1];
        return nullable && !FletTypeFacts.IsNullableType(inner) ? inner + "?" : inner;
    }

    /// <summary>The read-only view of <paramref name="typeName"/>, in its one spelling.</summary>
    private string MakeRead(string typeName) => NormalizeRead($"Read<{typeName}>");

    /// <summary>Every <c>Read</c> inside <paramref name="typeName"/> in its one spelling.</summary>
    private string NormalizeRead(string typeName)
    {
        if (!typeName.Contains("Read<", StringComparison.Ordinal))
            return typeName;
        if (FletTypeFacts.TryGetFunctionType(typeName, out string[] parameterTypes, out string returnType))
            return FletTypeFacts.MakeFunctionType(parameterTypes.Select(NormalizeRead), NormalizeRead(returnType));

        bool nullable = FletTypeFacts.IsNullableType(typeName);
        string bare = FletTypeFacts.GetNonNullableTypeName(typeName);
        int open = bare.IndexOf('<');
        if (open <= 0 || !bare.EndsWith('>'))
            return typeName;
        string baseName = bare[..open];
        string[] arguments = TypeAnalysisFacts.SplitTypeArguments(bare[(open + 1)..^1])
            .Select(argument => NormalizeRead(argument.Trim()))
            .ToArray();
        string result = baseName == ReadTypeName && arguments.Length == 1
            ? ReadOf(arguments[0])
            : $"{baseName}<{string.Join(", ", arguments)}>";
        if (!nullable)
            return result;
        return FletTypeFacts.IsNullableType(result) ? result : result + "?";
    }

    /// <summary><c>Read</c> of an already normalised type.</summary>
    private string ReadOf(string inner)
    {
        if (FletTypeFacts.IsNullableType(inner))
        {
            string read = ReadOf(FletTypeFacts.GetNonNullableTypeName(inner));
            return FletTypeFacts.IsNullableType(read) ? read : read + "?";
        }
        if (IsReadType(inner) || IsReadInvariant(inner, []))
            return inner;
        if (FletTypeFacts.TryGetGenericArguments(inner, FletTypeFacts.List, 1, out string[] element) ||
            FletTypeFacts.TryGetGenericArguments(inner, FletTypeFacts.ReadList, 1, out element))
        {
            return $"{FletTypeFacts.ReadList}<{ReadOf(element[0])}>";
        }
        if (FletTypeFacts.TryGetGenericArguments(inner, FletTypeFacts.Map, 2, out string[] entry) ||
            FletTypeFacts.TryGetGenericArguments(inner, FletTypeFacts.ReadMap, 2, out entry))
        {
            return $"{FletTypeFacts.ReadMap}<{entry[0]}, {ReadOf(entry[1])}>";
        }
        return $"{ReadTypeName}<{inner}>";
    }

    /// <summary>Whether nothing can be changed through a value of this type, so that its view is itself.</summary>
    private bool IsReadInvariant(string typeName, HashSet<string> visiting)
    {
        if (FletTypeFacts.IsNullableType(typeName))
            return IsReadInvariant(FletTypeFacts.GetNonNullableTypeName(typeName), visiting);
        switch (typeName)
        {
            case FletTypeFacts.Int or FletTypeFacts.Float or FletTypeFacts.Bool or FletTypeFacts.String or
                FletTypeFacts.Null or FletTypeFacts.Never or FletTypeFacts.Void:
                return true;
        }
        if (FletTypeFacts.IsNumericType(typeName) || IsUnitOrScalarType(typeName) ||
            FletTypeFacts.IsFunctionType(typeName))
        {
            return true;
        }
        if (_currentModule.Enums.ContainsKey(typeName) || TryResolveNewtype(typeName, out _))
            return true;
        if (typeName.IndexOf('<') < 0 && TryResolveRecord(typeName, out RecordBuilder? record) && record is not null &&
            record.TypeParameters.Count == 0)
        {
            if (!visiting.Add(typeName))
                return true;
            ModuleState saved = _currentModule;
            SetCurrentModule(record.Module);
            try
            {
                return record.Fields.All(field => IsReadInvariant(field.TypeName, visiting));
            }
            finally
            {
                SetCurrentModule(saved);
            }
        }
        return false;
    }

    /// <summary>
    /// The type of <paramref name="expression"/> once read-only views are applied: what is read through a view is a
    /// view. Only a program that names <c>Read</c> pays for it.
    /// </summary>
    private string ApplyReadView(ExpressionSyntax expression, string type)
    {
        if (!UsesReadViews)
            return type;
        switch (expression)
        {
            case MemberAccessExpressionSyntax memberAccess when ReadsThroughView(memberAccess):
                return MakeRead(type);
            case CallExpressionSyntax { Target: MemberAccessExpressionSyntax callee } call
                when !IsCopyCall(call, out _, out _) && ReadsThroughView(callee):
                return MakeRead(type);
        }
        return NormalizeRead(type);
    }

    /// <summary>Whether a member is read through a <c>Read</c> view of a class, struct or record.</summary>
    private bool ReadsThroughView(MemberAccessExpressionSyntax memberAccess)
    {
        if (TryGetQualifiedModuleMemberName(memberAccess, out _) || TryResolveTypeReceiver(memberAccess.Receiver, out _))
            return false;
        return IsReadType(InferExpressionType(memberAccess.Receiver));
    }

    /// <summary>
    /// Assignability when a <c>Read</c> is involved: a <c>T</c> or a <c>Read</c> of a subtype converts to a
    /// <c>Read</c>; a <c>Read</c> converts to nothing writable, <c>Any</c> included, outside a display function.
    /// Returns false when no top-level <c>Read</c> is involved, after normalising both names.
    /// </summary>
    private bool TryGetReadAssignability(ref string sourceTypeName, ref string targetTypeName, out bool assignable)
    {
        assignable = false;
        if (!sourceTypeName.Contains("Read<", StringComparison.Ordinal) &&
            !targetTypeName.Contains("Read<", StringComparison.Ordinal))
        {
            return false;
        }
        sourceTypeName = NormalizeRead(sourceTypeName);
        targetTypeName = NormalizeRead(targetTypeName);
        if (sourceTypeName == targetTypeName)
        {
            assignable = true;
            return true;
        }
        bool sourceRead = IsReadType(sourceTypeName);
        bool targetRead = IsReadType(targetTypeName);
        if (!sourceRead && !targetRead)
            return false;
        if (sourceTypeName is FletTypeFacts.Never or FletTypeFacts.Null)
        {
            assignable = sourceTypeName == FletTypeFacts.Never || FletTypeFacts.IsNullableType(targetTypeName);
            return true;
        }
        if (FletTypeFacts.IsNullableType(sourceTypeName) && !FletTypeFacts.IsNullableType(targetTypeName))
            return true;
        string source = FletTypeFacts.GetNonNullableTypeName(sourceTypeName);
        string target = FletTypeFacts.GetNonNullableTypeName(targetTypeName);
        if (!targetRead)
        {
            assignable = target == FletTypeFacts.Any && _readMayBecomeAny;
            return true;
        }
        assignable = IsTypeAssignableTo(StripRead(source), StripRead(target));
        return true;
    }

    /// <summary>The names the backends see: <c>Read&lt;X&gt;</c> is <c>X</c>, so a view costs nothing at run time.</summary>
    internal static string EraseReadViews(string typeName)
    {
        int index = typeName.IndexOf("Read<", StringComparison.Ordinal);
        while (index >= 0)
        {
            if (index > 0 && (char.IsLetterOrDigit(typeName[index - 1]) || typeName[index - 1] == '_'))
            {
                index = typeName.IndexOf("Read<", index + 1, StringComparison.Ordinal);
                continue;
            }
            int depth = 0;
            int close = -1;
            for (int cursor = index + 4; cursor < typeName.Length; cursor++)
            {
                if (typeName[cursor] == '<')
                    depth++;
                else if (typeName[cursor] == '>' && --depth == 0)
                {
                    close = cursor;
                    break;
                }
            }
            if (close < 0)
                return typeName;
            string inner = typeName[(index + 5)..close];
            typeName = typeName[..index] + inner + typeName[(close + 1)..];
            index = typeName.IndexOf("Read<", index, StringComparison.Ordinal);
        }
        return typeName;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Writes and calls through a view
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Refuses <c>view.field = v</c>, compound assignment and <c>ref view.field</c>.</summary>
    private bool RejectWriteThroughView(MemberAccessExpressionSyntax target)
    {
        if (!UsesReadViews)
            return false;
        string receiverType = InferExpressionType(target.Receiver);
        if (!IsReadType(receiverType))
            return false;
        Report("FLET1289",
            $"'{FletTypeFacts.GetNonNullableTypeName(receiverType)}' is a read-only view, so its field " +
            $"'{target.NameToken.Text}' cannot be assigned through it; copy it with deepClone() to get one of your own.",
            target.Span);
        return true;
    }

    /// <summary>Refuses a method that may change its object, called through a view (FLET1621).</summary>
    private void ValidateMethodCallThroughView(ExpressionSyntax receiver, MethodBuilder method, string methodName,
        TextSpan span)
    {
        if (!UsesReadViews || !IsReadType(InferExpressionType(receiver)))
            return;
        // Dispatch may reach an override: every implementation the runtime class may have must read only.
        List<FunctionBuilder> implementations = _classBuilders
            .Where(candidate => IsCopySubtype(candidate, method.DeclaringType) || IsCopySubtype(method.DeclaringType, candidate))
            .Select(candidate => candidate.Methods.GetValueOrDefault(method.RuntimeName)?.Implementation)
            .OfType<FunctionBuilder>()
            .Distinct()
            .ToList();
        if (implementations.All(IsReadingMethod))
            return;
        Report("FLET1621",
            $"'{methodName}' may change its object, so it cannot be called through the read-only view " +
            $"'{FletTypeFacts.GetNonNullableTypeName(InferExpressionType(receiver))}'. A method can be called through " +
            "a view when it assigns no field, calls only such methods on its object and its fields, and hands " +
            "them to no other function except through a Read or readonly parameter.",
            span);
    }

    /// <summary>
    /// Whether a method can be seen not to change its object: it assigns no field of <c>this</c> (also through a
    /// path, an index or <c>ref</c>), calls only reading methods and non-mutating collection members on
    /// <c>this</c> and its fields, and hands <c>this</c> or a field holding an object or a collection to no function,
    /// variable, return or closure — except through a <c>Read</c> parameter and to the display functions.
    /// </summary>
    private bool IsReadingMethod(FunctionBuilder method)
    {
        if (_readingMethods.TryGetValue(method, out bool known))
            return known;
        if (method.DeclaringClass is not { } declaringClass || method.IsStatic)
            return _readingMethods[method] = true;
        if (method.IsExtern || method.Body.Statements.Count == 0 && method.ThunkConstructor is not null)
            return _readingMethods[method] = false;
        _readingMethods[method] = true; // a recursive call sees the method as reading: the greatest fixed point
        bool reading = new ReadingMethodAnalysis(this, method, declaringClass).IsReading();
        _readingMethods[method] = reading;
        return reading;
    }

    private static readonly HashSet<string> ReadingCollectionMembers = new(StringComparer.Ordinal)
    {
        "length", "contains", "indexOf", "lastIndexOf", "containsKey", "get", "keys", "values", "isEmpty", "first",
        "last", "toString", "clone", "deepClone", "join", "map", "filter", "any", "all", "count", "sum", "min", "max",
        "find", "slice", "orElse", "hasValue", "value"
    };

    private static readonly HashSet<string> DisplayFunctions = new(StringComparer.Ordinal)
    {
        "print", "str", "String", "typeOf", "len", "assert", "debug", "trace"
    };

    /// <summary>
    /// Whether a function body can be seen not to change an object: <c>this</c> and the fields of
    /// <paramref name="owner"/> for a method, or the parameter <paramref name="parameterRoot"/> for the
    /// <c>readonly</c> suggestion (FLET1626).
    /// </summary>
    private sealed class ReadingMethodAnalysis(BytecodeCompiler compiler, FunctionBuilder method, ClassBuilder? owner,
        string? parameterRoot = null)
    {
        private readonly HashSet<string> _locals = new(method.Parameters.Select(parameter => parameter.Identifier.Text),
            StringComparer.Ordinal);

        public bool IsReading()
        {
            foreach (SyntaxNode node in method.Body.DescendantsAndSelf())
            {
                if (node is VariableDeclarationSyntax declaration)
                    _locals.Add(declaration.Identifier.Text);
            }
            foreach (SyntaxNode node in method.Body.DescendantsAndSelf())
            {
                if (!IsReadingNode(node))
                    return false;
            }
            return true;
        }

        private bool IsReadingNode(SyntaxNode node)
        {
            switch (node)
            {
                case MemberAssignmentExpressionSyntax assignment when IsRootedAtObject(assignment.Target):
                case IndexAssignmentExpressionSyntax indexAssignment when IsRootedAtObject(indexAssignment.Target):
                case ReferenceExpressionSyntax reference when IsRootedAtObject(reference.Target):
                    return false;
                case AssignmentExpressionSyntax assignment when IsField(assignment.IdentifierToken.Text):
                    return false;
                case AnonymousFunctionExpressionSyntax or FunctionDeclarationSyntax:
                    return !node.DescendantsAndSelf().OfType<NameExpressionSyntax>()
                        .Any(name => IsRootName(name.IdentifierToken.Text));
                case CallExpressionSyntax call:
                    return IsReadingCall(call);
                case NameExpressionSyntax name when IsRootName(name.IdentifierToken.Text):
                    return IsHarmlessUse(name);
                case MemberAccessExpressionSyntax memberAccess when IsRootedAtObject(memberAccess):
                    return IsHarmlessUse(memberAccess);
            }
            return true;
        }

        private bool IsReadingCall(CallExpressionSyntax call)
        {
            switch (call.Target)
            {
                case NameExpressionSyntax name when parameterRoot is null && owner is not null &&
                                                    !_locals.Contains(name.IdentifierToken.Text) &&
                                                    owner.Methods.ContainsKey(name.IdentifierToken.Text):
                    return MethodsNamed(owner, name.IdentifierToken.Text).All(compiler.IsReadingMethod);
                case MemberAccessExpressionSyntax { Receiver: NameExpressionSyntax { IdentifierToken.Text: "this" } } member
                    when parameterRoot is null && owner is not null:
                    return MethodsNamed(owner, member.NameToken.Text).All(compiler.IsReadingMethod);
                case MemberAccessExpressionSyntax member when IsRootedAtObject(member.Receiver):
                    if (ReadingCollectionMembers.Contains(member.NameToken.Text))
                        return true;
                    List<FunctionBuilder> candidates = compiler._classBuilders
                        .SelectMany(classBuilder => MethodsNamed(classBuilder, member.NameToken.Text))
                        .Distinct()
                        .ToList();
                    return candidates.Count > 0 && candidates.All(compiler.IsReadingMethod);
            }
            return true;
        }

        private static IEnumerable<FunctionBuilder> MethodsNamed(ClassBuilder classBuilder, string name) =>
            classBuilder.Methods.Values
                .Where(candidate => candidate.Name == name && candidate.Implementation is not null)
                .Select(candidate => candidate.Implementation!);

        /// <summary>
        /// Whether <c>this</c>, a field or a field path is used where it cannot be changed: as the receiver of a
        /// member or an index, as an operand, in a display call, or holding a value that cannot change.
        /// </summary>
        private bool IsHarmlessUse(ExpressionSyntax expression)
        {
            if (FieldHoldsValue(expression) || ParameterPathHoldsValue(expression))
                return true;
            SyntaxNode? parent = Parent(expression);
            return parent switch
            {
                MemberAccessExpressionSyntax member => ReferenceEquals(member.Receiver, expression),
                IndexExpressionSyntax index => ReferenceEquals(index.Receiver, expression),
                SliceExpressionSyntax => true,
                BinaryExpressionSyntax or UnaryExpressionSyntax or IsExpressionSyntax or CastExpressionSyntax or
                    InterpolatedStringExpressionSyntax or IfStatementSyntax or WhileStatementSyntax => true,
                ForStatementSyntax => true,
                CallExpressionSyntax { Target: NameExpressionSyntax callee } when
                    DisplayFunctions.Contains(callee.IdentifierToken.Text) => true,
                CallExpressionSyntax call => IsPassedToReadParameter(call, expression),
                // A method's result is itself a view when called through one; a parameter returned as it is
                // would no longer convert to the declared return type once it is readonly.
                ReturnStatementSyntax => parameterRoot is null,
                _ => false
            };
        }

        private bool IsPassedToReadParameter(CallExpressionSyntax call, ExpressionSyntax argument)
        {
            int index = -1;
            for (int position = 0; position < call.Arguments.Count; position++)
            {
                if (ReferenceEquals(call.Arguments[position], argument))
                    index = position;
            }
            if (index < 0)
                return true; // the callee itself, not an argument
            if (call.Target is not NameExpressionSyntax name)
                return false;
            ModuleState saved = compiler._currentModule;
            compiler.SetCurrentModule(method.Module);
            try
            {
                if (!compiler.TryResolveFunction(name.IdentifierToken.Text, out FunctionBuilder? callee) ||
                    callee is null || index >= callee.ParameterTypeNames.Count)
                {
                    return false;
                }
                string? parameterType = callee.ParameterTypeNames[index];
                return parameterType is not null && compiler.IsReadInvariantOrView(parameterType);
            }
            finally
            {
                compiler.SetCurrentModule(saved);
            }
        }

        /// <summary>Whether a field (or <c>this.field</c>) holds a value nothing can change through.</summary>
        private bool FieldHoldsValue(ExpressionSyntax expression)
        {
            string? fieldName = expression switch
            {
                NameExpressionSyntax name when name.IdentifierToken.Text != "this" => name.IdentifierToken.Text,
                MemberAccessExpressionSyntax { Receiver: NameExpressionSyntax { IdentifierToken.Text: "this" } } member =>
                    member.NameToken.Text,
                _ => null
            };
            if (fieldName is null || parameterRoot is not null || owner is null ||
                !owner.Fields.TryGetValue(fieldName, out FieldBuilder? field))
                return false;
            ModuleState saved = compiler._currentModule;
            compiler.SetCurrentModule(field.DeclaringType.Module);
            try
            {
                return compiler.IsReadInvariant(field.StaticTypeName, []);
            }
            finally
            {
                compiler.SetCurrentModule(saved);
            }
        }

        /// <summary>In the parameter analysis, whether <c>p.a.b</c> has a type nothing can change through.</summary>
        private bool ParameterPathHoldsValue(ExpressionSyntax expression)
        {
            if (parameterRoot is null || expression is not MemberAccessExpressionSyntax)
                return false;
            ModuleState saved = compiler._currentModule;
            compiler.SetCurrentModule(method.Module);
            try
            {
                return TryGetPathType(expression, out string? type) && type is not null &&
                    compiler.IsReadInvariant(type, []);
            }
            finally
            {
                compiler.SetCurrentModule(saved);
            }
        }

        private bool TryGetPathType(ExpressionSyntax expression, out string? type)
        {
            type = null;
            switch (expression)
            {
                case NameExpressionSyntax name when name.IdentifierToken.Text == parameterRoot:
                    int index = method.Parameters.ToList().FindIndex(parameter =>
                        parameter.Identifier.Text == parameterRoot);
                    type = index < 0 ? null : method.ParameterTypeNames[index];
                    return type is not null;
                case MemberAccessExpressionSyntax member when TryGetPathType(member.Receiver, out string? receiverType):
                    string bare = FletTypeFacts.GetNonNullableTypeName(receiverType!);
                    if (!compiler.TryResolveClass(bare, out ClassBuilder? classBuilder) || classBuilder is null ||
                        !classBuilder.Fields.TryGetValue(member.NameToken.Text, out FieldBuilder? field))
                    {
                        return false;
                    }
                    type = field.StaticTypeName;
                    return type is not null;
                default:
                    return false;
            }
        }

        private bool IsField(string name) =>
            parameterRoot is null && owner is not null && !_locals.Contains(name) && owner.Fields.ContainsKey(name);

        private bool IsRootName(string name) =>
            parameterRoot is null ? name == "this" || IsField(name) : name == parameterRoot;

        private bool IsRootedAtObject(ExpressionSyntax expression)
        {
            while (true)
            {
                switch (expression)
                {
                    case MemberAccessExpressionSyntax member:
                        expression = member.Receiver;
                        continue;
                    case IndexExpressionSyntax index:
                        expression = index.Receiver;
                        continue;
                    case ParenthesizedExpressionSyntax parenthesized:
                        expression = parenthesized.Expression;
                        continue;
                    case NameExpressionSyntax name:
                        return IsRootName(name.IdentifierToken.Text);
                    default:
                        return false;
                }
            }
        }

        private SyntaxNode? Parent(SyntaxNode node)
        {
            _parents ??= BuildParents();
            return _parents.GetValueOrDefault(node);
        }

        private Dictionary<SyntaxNode, SyntaxNode>? _parents;

        private Dictionary<SyntaxNode, SyntaxNode> BuildParents()
        {
            Dictionary<SyntaxNode, SyntaxNode> parents = new(ReferenceEqualityComparer.Instance);
            foreach (SyntaxNode node in method.Body.DescendantsAndSelf())
            {
                foreach (SyntaxNode child in node.GetChildren())
                    parents.TryAdd(child, node);
            }
            return parents;
        }
    }

    /// <summary>
    /// FLET1626: a parameter holding an object, a List or a Map that the function never changes could say so with
    /// <c>readonly</c>. Not for a method that overrides or implements another (its signature is not its own), an
    /// extern, an event handler or a function the compiler wrote.
    /// </summary>
    private void SuggestReadonlyParameters(FunctionBuilder function)
    {
        if (!ReportHints || function.SyntheticSpan is not null || function.IsExtern || function.EventName is not null ||
            function.IsConstructor || function.Name.StartsWith('$') || IsInheritedSignature(function))
        {
            return;
        }
        for (int index = 0; index < function.Parameters.Count; index++)
        {
            ParameterSyntax parameter = function.Parameters[index];
            string? typeName = function.ParameterTypeNames[index];
            if (parameter.IsReference || parameter.IsClone || parameter.IsReadonly || typeName is null ||
                IsReadInvariantOrView(typeName) || !IsViewableType(typeName))
            {
                continue;
            }
            if (!new ReadingMethodAnalysis(this, function, function.DeclaringClass, parameter.Identifier.Text).IsReading())
                continue;
            ReportHint("FLET1626",
                $"'{parameter.Identifier.Text}' is never changed here: 'readonly {parameter.Identifier.Text}: " +
                $"{typeName}' says so to every caller, and the compiler keeps it true.",
                parameter.Identifier.Span);
        }
    }

    private bool IsViewableType(string typeName)
    {
        string bare = FletTypeFacts.GetNonNullableTypeName(typeName);
        return FletTypeFacts.TryGetGenericArguments(bare, FletTypeFacts.List, 1, out _) ||
            FletTypeFacts.TryGetGenericArguments(bare, FletTypeFacts.Map, 2, out _) ||
            TryResolveClass(bare, out ClassBuilder? classBuilder) && classBuilder is { IsInterface: false };
    }

    private bool IsInheritedSignature(FunctionBuilder function)
    {
        if (function.DeclaringClass is not { } declaringClass)
            return false;
        MethodBuilder? method = declaringClass.Methods.Values.FirstOrDefault(candidate =>
            ReferenceEquals(candidate.Implementation, function));
        return method is null || method.IsOverride || method.Overridden is not null ||
            declaringClass.Interfaces.Any(interfaceType => interfaceType.Methods.ContainsKey(method.RuntimeName)) ||
            _classBuilders.Any(other => !ReferenceEquals(other, declaringClass) &&
                IsCopySubtype(other, declaringClass) &&
                other.Methods.TryGetValue(method.RuntimeName, out MethodBuilder? overriding) &&
                !ReferenceEquals(overriding, method));
    }

    private void ReportHint(string code, string message, TextSpan span)
    {
        SourceText source = _currentModule.Source.SyntaxTree.Text;
        if (span.Start < 0 || span.End > source.Length)
            return;
        TextPosition position = source.GetPosition(span.Start);
        _warnings.Add(new Froglet.Diagnostics.Diagnostic(code, message, source.FilePath, span, position)
        {
            Severity = Froglet.Diagnostics.FletDiagnosticSeverity.Hint
        });
    }

    /// <summary>
    /// FLET1625: <c>deepClone()</c> where it runs again and again — inside a loop, or in an <c>update</c>,
    /// <c>fixedUpdate</c> or real-time handler. It allocates as much as it copies.
    /// </summary>
    private void WarnAboutHotDeepClone(TextSpan span)
    {
        bool inLoop = _loopContexts.Count > 0;
        string? eventName = _currentFunction?.EventName;
        bool inFrameHandler = _currentFunction?.IsRealTime == true || eventName is not null &&
            (eventName.EndsWith("update", StringComparison.OrdinalIgnoreCase) ||
             eventName.EndsWith("fixedUpdate", StringComparison.OrdinalIgnoreCase) ||
             eventName.EndsWith("frame", StringComparison.OrdinalIgnoreCase));
        if (!inLoop && !inFrameHandler)
            return;
        ReportWarning("FLET1625",
            $"deepClone() {(inLoop ? "inside a loop" : "in a handler that runs every frame")} copies the whole value " +
            "each time it runs. Clone once outside, use clone() if the nested values may be shared, or pass a " +
            "readonly view.",
            span);
    }

    /// <summary>Whether a parameter of this type cannot be used to change what it receives.</summary>
    private bool IsReadInvariantOrView(string typeName)
    {
        string normalized = NormalizeRead(typeName);
        return normalized == MakeRead(normalized);
    }
}
