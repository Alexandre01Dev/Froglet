using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

// Disjoint overloads (FROGLET_SPEC.md §10, "Named constructors and disjoint overloads").
//
// Several functions, methods, static methods or constructors may share a name when no call can fit two of
// them. A call whose argument types settle it is static; a call where only a gradual argument leaves several
// candidates compiles to a run-time choice made of TypeIs tests and direct calls, so the VM, typed IL and native
// C need nothing new. Disjointness is what makes that choice safe: at most one overload can fit any value.
internal sealed partial class BytecodeCompiler
{
    /// <summary>One member of an overload set, as the resolver sees it.</summary>
    private sealed record OverloadCandidate(
        IReadOnlyList<ParameterSyntax> Parameters,
        ModuleState Module,
        string Display,
        TextSpan DeclarationSpan,
        object Callee);

    private enum OverloadChoiceKind
    {
        None,
        Static,
        Runtime
    }

    private sealed record OverloadChoice(OverloadChoiceKind Kind, IReadOnlyList<OverloadCandidate> Fitting);

    /// <summary>The value hooks the runtime finds by name, which therefore cannot be overloaded.</summary>
    private static readonly string[] NonOverloadableMethods = ["toString", "equals", "hashCode", "dispose"];

    // ---------------------------------------------------------------------------------------------------
    // Names
    // ---------------------------------------------------------------------------------------------------

    private static string OverloadTypeKey(ParameterSyntax parameter) =>
        (parameter.IsReference ? "ref " : string.Empty) +
        (parameter.Type?.Name ?? FletTypeFacts.Any).Replace(" ", string.Empty, StringComparison.Ordinal);

    /// <summary>The bytecode name of an overload: <c>describe(String)</c>, <c>Point.init(Float,Float)</c>.</summary>
    private static string OverloadName(string name, IReadOnlyList<ParameterSyntax> parameters) =>
        $"{name}({string.Join(",", parameters.Select(OverloadTypeKey))})";

    /// <summary>How a declaration is shown in messages: <c>describe(value: String, scale: Int = 1)</c>.</summary>
    private static string DescribeOverload(string name, IReadOnlyList<ParameterSyntax> parameters, ModuleState module) =>
        $"{name}({string.Join(", ", parameters.Select(parameter => DescribeOverloadParameter(parameter, module)))})";

    private static string DescribeOverloadParameter(ParameterSyntax parameter, ModuleState module)
    {
        string text = $"{(parameter.IsReference ? "ref " : string.Empty)}{parameter.Identifier.Text}: " +
            (parameter.Type?.Name ?? FletTypeFacts.Any);
        if (parameter.DefaultValue is { } defaultValue)
            text += " = " + module.Source.SyntaxTree.Text.GetText(defaultValue.Span);
        return text;
    }

    private static int LineOf(ModuleState module, TextSpan span) =>
        module.Source.SyntaxTree.Text.GetPosition(Math.Min(span.Start, module.Source.SyntaxTree.Text.Length)).Line;

    private static void RenameOverloadedFunctions(IReadOnlyList<FunctionBuilder> set, string prefix, string name)
    {
        foreach (FunctionBuilder member in set)
        {
            member.Name = set.Count == 1
                ? $"{prefix}{name}"
                : $"{prefix}{OverloadName(name, member.Parameters)}";
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // Declarations
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Adds a module function to the overload set of its name. False, with a diagnostic, when it cannot join:
    /// the same parameter types as an earlier one, or a generic declaration on either side.
    /// </summary>
    private bool TryJoinFunctionOverloads(FunctionDeclarationSyntax syntax, FunctionBuilder builder)
    {
        string name = syntax.Identifier.Text;
        if (!_currentModule.LocalFunctions.TryGetValue(name, out FunctionBuilder? first))
        {
            builder.Overloads = [builder];
            _currentModule.LocalFunctions.Add(name, builder);
            _currentModule.Functions.Add(name, builder);
            return true;
        }

        List<FunctionBuilder> set = first.Overloads!;
        if (IsGenericFunction(builder) || set.Any(IsGenericFunction))
        {
            Report("FLET1445",
                $"Function '{name}' is generic, so it cannot be overloaded yet: give the other declaration " +
                "another name.",
                syntax.Identifier.Span);
            return false;
        }
        FunctionBuilder? same = set.FirstOrDefault(member =>
            HaveSameParameterTypes(member.Parameters, member.Module, builder.Parameters, builder.Module));
        if (same is not null)
        {
            Report("FLET1207",
                $"Function '{DescribeOverload(name, builder.Parameters, builder.Module)}' is already declared " +
                $"with these parameter types (line {LineOf(same.Module, same.DeclarationSpan)}).",
                syntax.Identifier.Span);
            return false;
        }

        set.Add(builder);
        builder.Overloads = set;
        RenameOverloadedFunctions(set, string.Empty, name);
        return true;
    }

    private bool HaveSameParameterTypes(
        IReadOnlyList<ParameterSyntax> left, ModuleState leftModule,
        IReadOnlyList<ParameterSyntax> right, ModuleState rightModule)
    {
        if (left.Count != right.Count)
            return false;
        for (int index = 0; index < left.Count; index++)
        {
            if (left[index].IsReference != right[index].IsReference ||
                !HaveMatchingTypeNames(leftModule, left[index].Type?.Name ?? FletTypeFacts.Any,
                    rightModule, right[index].Type?.Name ?? FletTypeFacts.Any))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Checks every overload set once all type hierarchies are known: no two members may accept the same call
    /// (FLET1442), and a new method may not overlap an inherited one it does not override (FLET1425).
    /// </summary>
    private void ValidateOverloadSets()
    {
        HashSet<List<FunctionBuilder>> checkedSets = [];
        foreach (ModuleState module in _modules.Values)
        {
            foreach (FunctionBuilder function in module.LocalFunctions.Values)
            {
                if (function.Overloads is { Count: > 1 } set && checkedSets.Add(set))
                    CheckDisjoint(set.Select(member => FunctionCandidate(member, function.Name)).ToList(), "Function");
            }
        }

        foreach (ClassBuilder classBuilder in _classBuilders)
        {
            if (classBuilder.UnnamedConstructors.Count > 1)
            {
                CheckDisjoint(classBuilder.UnnamedConstructors
                    .Select(constructor => ConstructorCandidate(constructor)).ToList(), "Constructor");
            }
            foreach (List<FunctionBuilder> named in classBuilder.NamedConstructors.Values.Where(group => group.Count > 1))
                CheckDisjoint(named.Select(constructor => ConstructorCandidate(constructor)).ToList(), "Constructor");
            foreach (List<MethodBuilder> group in classBuilder.DeclaredStaticMethodGroups.Values.Where(group => group.Count > 1))
                CheckDisjoint(group.Select(MethodCandidate).ToList(), "Static method");
            foreach ((string name, List<MethodBuilder> group) in classBuilder.DeclaredMethodGroups)
            {
                if (group.Count > 1)
                    CheckDisjoint(group.Select(MethodCandidate).ToList(), "Method");
                CheckAgainstInherited(classBuilder, name, group);
            }
        }
    }

    private void CheckDisjoint(IReadOnlyList<OverloadCandidate> members, string kind)
    {
        for (int later = 1; later < members.Count; later++)
        {
            for (int earlier = 0; earlier < later; earlier++)
            {
                (bool overlap, int arguments) = FindOverlap(members[earlier], members[later]);
                if (!overlap)
                    continue;
                Report("FLET1442",
                    $"{kind} '{members[later].Display}' overlaps '{members[earlier].Display}' (line " +
                    $"{LineOf(members[earlier].Module, members[earlier].DeclarationSpan)}): a call with {arguments} " +
                    "argument(s) can fit both. Overloads must differ in a parameter whose types cannot hold the " +
                    "same value (Any overlaps every type, and all numeric types overlap each other).",
                    members[later].DeclarationSpan);
                break;
            }
        }
    }

    private void CheckAgainstInherited(ClassBuilder classBuilder, string name, List<MethodBuilder> group)
    {
        List<MethodBuilder> inherited = InheritedMethods(classBuilder, name);
        foreach (MethodBuilder method in group)
        {
            if (inherited.Any(candidate => ReferenceEquals(candidate, method.Overridden)))
                continue;
            foreach (MethodBuilder ancestor in inherited)
            {
                (bool overlap, _) = FindOverlap(MethodCandidate(ancestor), MethodCandidate(method));
                if (!overlap)
                    continue;
                Report("FLET1425",
                    $"Method '{classBuilder.Name}.{DescribeOverload(name, method.Parameters, method.DeclaringType.Module)}' " +
                    $"must match the inherited signature of '{ancestor.DeclaringType.Name}." +
                    $"{DescribeOverload(name, ancestor.Parameters, ancestor.DeclaringType.Module)}' to override it, " +
                    "or differ from it in a parameter whose types cannot hold the same value to overload it.",
                    method.DeclarationSpan);
                break;
            }
        }
    }

    /// <summary>The methods named <paramref name="name"/> a class inherits from its base class and interfaces.</summary>
    private static List<MethodBuilder> InheritedMethods(ClassBuilder classBuilder, string name)
    {
        List<MethodBuilder> inherited = [];
        if (classBuilder.BaseClass is not null)
            inherited.AddRange(FindMethods(classBuilder.BaseClass.Methods, name));
        foreach (ClassBuilder interfaceType in classBuilder.Interfaces)
        {
            foreach (MethodBuilder method in FindMethods(interfaceType.Methods, name))
            {
                if (!inherited.Contains(method))
                    inherited.Add(method);
            }
        }
        return inherited;
    }

    /// <summary>Every method of a method table with the source name <paramref name="name"/>.</summary>
    private static List<MethodBuilder> FindMethods(Dictionary<string, MethodBuilder> table, string name)
    {
        List<MethodBuilder> found = [];
        foreach (MethodBuilder method in table.Values)
        {
            if (string.Equals(method.Name, name, StringComparison.Ordinal))
                found.Add(method);
        }
        return found;
    }

    private OverloadCandidate FunctionCandidate(FunctionBuilder function, string? shownName = null)
    {
        string name = shownName is null ? SourceNameOf(function) : SourceNameOf(function, shownName);
        return new OverloadCandidate(function.Parameters, function.Module,
            DescribeOverload(name, function.Parameters, function.Module), function.DeclarationSpan, function);
    }

    private static string SourceNameOf(FunctionBuilder function, string? fallback = null)
    {
        string name = fallback ?? function.Name;
        int parenthesis = name.IndexOf('(');
        return parenthesis < 0 ? name : name[..parenthesis];
    }

    private OverloadCandidate ConstructorCandidate(FunctionBuilder constructor) => new(
        constructor.Parameters,
        constructor.Module,
        DescribeOverload(DescribeConstructor(constructor), constructor.Parameters, constructor.Module),
        constructor.DeclarationSpan,
        constructor);

    private static OverloadCandidate MethodCandidate(MethodBuilder method) => new(
        method.Parameters,
        method.DeclaringType.Module,
        DescribeOverload($"{method.DeclaringType.Name}.{method.Name}", method.Parameters, method.DeclaringType.Module),
        method.DeclarationSpan,
        method);

    // ---------------------------------------------------------------------------------------------------
    // Overlap
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether some call can fit both declarations, and with how many arguments. For each argument count both
    /// accept, the positional arguments must overlap position by position, and the required parameters left
    /// over must be supplied by name: every one of those names must exist in both, with overlapping types.
    /// Supplying more names only adds constraints, so the smallest set of names is the one to try.
    /// </summary>
    private (bool Overlap, int Arguments) FindOverlap(OverloadCandidate left, OverloadCandidate right)
    {
        IReadOnlyList<ParameterSyntax> a = left.Parameters;
        IReadOnlyList<ParameterSyntax> b = right.Parameters;
        int requiredA = CountRequiredParameters(a);
        int requiredB = CountRequiredParameters(b);
        int limit = Math.Min(a.Count, b.Count);
        for (int positional = 0; positional <= limit; positional++)
        {
            bool fits = true;
            for (int index = 0; index < positional && fits; index++)
                fits = ParametersOverlap(a[index], left.Module, b[index], right.Module);
            if (!fits)
                continue;

            HashSet<string> named = new(StringComparer.Ordinal);
            for (int index = positional; index < requiredA; index++)
                named.Add(a[index].Identifier.Text);
            for (int index = positional; index < requiredB; index++)
                named.Add(b[index].Identifier.Text);
            foreach (string name in named)
            {
                int inA = IndexOfParameter(a, name);
                int inB = IndexOfParameter(b, name);
                if (inA < positional || inB < positional ||
                    !ParametersOverlap(a[inA], left.Module, b[inB], right.Module))
                {
                    fits = false;
                    break;
                }
            }
            if (fits)
                return (true, positional + named.Count);
        }
        return (false, 0);
    }

    private bool ParametersOverlap(ParameterSyntax left, ModuleState leftModule, ParameterSyntax right,
        ModuleState rightModule) =>
        left.IsReference == right.IsReference &&
        TypesOverlap(left.Type?.Name, leftModule, right.Type?.Name, rightModule);

    private enum TypeFamily
    {
        Any,
        Number,
        Bool,
        String,
        Class,
        Interface,
        Struct,
        Error,
        Record,
        Enum,
        Function,
        Generic,
        Other
    }

    private readonly record struct ClassifiedType(TypeFamily Family, string Key, ClassBuilder? Class);

    /// <summary>
    /// Whether a value can satisfy both types: the overlap rules of FROGLET_SPEC.md §10. Anything this cannot
    /// classify overlaps everything, so an unknown case refuses an overload rather than allowing an ambiguous one.
    /// </summary>
    private bool TypesOverlap(string? left, ModuleState leftModule, string? right, ModuleState rightModule)
    {
        if (left is null || right is null)
            return true;
        bool leftNullable = IsNullableOrOptional(left, out string leftValue);
        bool rightNullable = IsNullableOrOptional(right, out string rightValue);
        if (leftNullable && rightNullable)
            return true;

        ClassifiedType a = ClassifyType(leftValue, leftModule);
        ClassifiedType b = ClassifyType(rightValue, rightModule);
        if (a.Family == TypeFamily.Any || b.Family == TypeFamily.Any)
            return true;
        if (a.Family == TypeFamily.Other && b.Family == TypeFamily.Other)
            return string.Equals(a.Key, b.Key, StringComparison.Ordinal);
        if (a.Family == TypeFamily.Interface || b.Family == TypeFamily.Interface)
            return InterfaceOverlaps(a.Family == TypeFamily.Interface ? b : a, a.Family == TypeFamily.Interface ? a : b);
        if (a.Family != b.Family)
        {
            // Error is the built-in base of user error classes.
            if (a.Family == TypeFamily.Error && b.Family == TypeFamily.Class)
                return b.Class!.ExtendsBuiltInError;
            if (b.Family == TypeFamily.Error && a.Family == TypeFamily.Class)
                return a.Class!.ExtendsBuiltInError;
            return false;
        }

        return a.Family switch
        {
            TypeFamily.Number or TypeFamily.Bool or TypeFamily.String or TypeFamily.Function or TypeFamily.Error => true,
            TypeFamily.Class => IsClassAssignableTo(a.Class!, b.Class!) || IsClassAssignableTo(b.Class!, a.Class!),
            TypeFamily.Struct => a.Class!.Id == b.Class!.Id,
            _ => string.Equals(a.Key, b.Key, StringComparison.Ordinal)
        };
    }

    /// <summary>An interface overlaps a class (a subclass could implement it), another interface, and a struct that implements it.</summary>
    private static bool InterfaceOverlaps(ClassifiedType other, ClassifiedType interfaceType) => other.Family switch
    {
        TypeFamily.Interface or TypeFamily.Class or TypeFamily.Error => true,
        TypeFamily.Struct => interfaceType.Class is null
            ? other.Class!.ImplementsBuiltInDisposable
            : ImplementsInterface(other.Class!, interfaceType.Class),
        _ => false
    };

    private static bool ImplementsInterface(ClassBuilder type, ClassBuilder interfaceType)
    {
        foreach (ClassBuilder implemented in type.Interfaces)
        {
            if (implemented.Id == interfaceType.Id || ImplementsInterface(implemented, interfaceType))
                return true;
        }
        return type.BaseClass is not null && ImplementsInterface(type.BaseClass, interfaceType);
    }

    private static bool IsNullableOrOptional(string typeName, out string valueType)
    {
        if (FletTypeFacts.IsNullableType(typeName))
        {
            valueType = FletTypeFacts.GetNonNullableTypeName(typeName);
            return true;
        }
        if (FletTypeFacts.TryGetOptionalValueType(typeName, out string optionalValue))
        {
            valueType = optionalValue;
            return true;
        }
        valueType = typeName;
        return false;
    }

    private ClassifiedType ClassifyType(string typeName, ModuleState module)
    {
        if (typeName is FletTypeFacts.Any or "Dynamic")
            return new ClassifiedType(TypeFamily.Any, typeName, null);
        if (FletTypeFacts.TryGetNumericType(typeName, out _) || typeName is FletTypeFacts.Number or
                FletTypeFacts.Duration or FletTypeFacts.Angle)
            return new ClassifiedType(TypeFamily.Number, FletTypeFacts.Number, null);
        if (typeName == FletTypeFacts.Bool)
            return new ClassifiedType(TypeFamily.Bool, typeName, null);
        if (typeName == FletTypeFacts.String)
            return new ClassifiedType(TypeFamily.String, typeName, null);
        if (typeName == FletTypeFacts.Error)
            return new ClassifiedType(TypeFamily.Error, typeName, null);
        if (typeName == FletTypeFacts.Disposable)
            return new ClassifiedType(TypeFamily.Interface, typeName, null);
        if (FletTypeFacts.IsFunctionType(typeName))
            return new ClassifiedType(TypeFamily.Function, "fun", null);

        int genericStart = typeName.IndexOf('<');
        string baseName = genericStart > 0 ? typeName[..genericStart] : typeName;
        if (module.Classes.TryGetValue(baseName, out ClassBuilder? classBuilder))
        {
            TypeFamily family = classBuilder.IsInterface ? TypeFamily.Interface
                : classBuilder.IsStruct ? TypeFamily.Struct
                : TypeFamily.Class;
            return new ClassifiedType(family, $"class:{classBuilder.Id}", classBuilder);
        }
        if (module.Records.TryGetValue(baseName, out RecordBuilder? record))
            return new ClassifiedType(TypeFamily.Record, $"record:{record.Id}", null);
        if (module.Enums.TryGetValue(baseName, out EnumBuilder? enumBuilder))
            return new ClassifiedType(TypeFamily.Enum, $"enum:{enumBuilder.Id}", null);
        if (module.Newtypes.TryGetValue(baseName, out NewtypeBuilder? newtype))
        {
            // A newtype is its underlying value at run time, so it overlaps what that value overlaps.
            return newtype.UnderlyingType is { } underlying
                ? ClassifyType(underlying, newtype.Module)
                : new ClassifiedType(TypeFamily.Any, baseName, null);
        }

        // Read-only views overlap the collection they view: ReadOnlyList with List, and so on.
        string key = baseName.StartsWith("ReadOnly", StringComparison.Ordinal) ? baseName["ReadOnly".Length..] : baseName;
        return genericStart > 0 || FletTypeFacts.IsListType(typeName) || FletTypeFacts.IsMapType(typeName)
            ? new ClassifiedType(TypeFamily.Generic, key, null)
            : new ClassifiedType(TypeFamily.Other, key, null);
    }

    // ---------------------------------------------------------------------------------------------------
    // Calls
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Binds a call to one candidate's parameters without reporting anything: each parameter gets the supplied
    /// expression, or null when its default fills it. False when the call cannot bind (an unknown or repeated
    /// name, a positional argument after a named one, too many arguments, a missing required one).
    /// </summary>
    private static bool TryBindForOverload(
        CallExpressionSyntax call, IReadOnlyList<ParameterSyntax> parameters, out ExpressionSyntax?[] bound)
    {
        bound = new ExpressionSyntax?[parameters.Count];
        bool sawNamed = false;
        int position = 0;
        foreach (ExpressionSyntax argument in call.Arguments)
        {
            if (argument is NamedArgumentSyntax named)
            {
                sawNamed = true;
                int index = IndexOfParameter(parameters, named.Name);
                if (index < 0 || bound[index] is not null)
                    return false;
                bound[index] = named.Expression;
                continue;
            }
            if (sawNamed || position >= parameters.Count)
                return false;
            bound[position++] = argument;
        }
        for (int index = 0; index < parameters.Count; index++)
        {
            if (bound[index] is null && !parameters[index].HasDefault)
                return false;
        }
        return true;
    }

    /// <summary>Whether an argument's static type can reach a parameter, as the ordinary call checks decide it.</summary>
    private bool ArgumentFits(ExpressionSyntax argument, ParameterSyntax parameter, ModuleState module)
    {
        bool isReference = argument is ReferenceExpressionSyntax;
        if (isReference != parameter.IsReference)
            return false;
        if (parameter.Type is null)
            return true;
        ExpressionSyntax value = argument is ReferenceExpressionSyntax reference ? reference.Target : argument;
        string argumentType = InferExpressionType(value);
        string parameterType = ResolveVisibleTypeName(module, parameter.Type.Name);
        if (parameter.IsReference)
            return argumentType == FletTypeFacts.Any || parameterType == FletTypeFacts.Any || argumentType == parameterType;
        if (value is LiteralExpressionSyntax { Value: long or double } literal &&
            FletTypeFacts.TryGetNumericType(parameterType, out _) &&
            !FletTypeFacts.IsValueAssignableTo(ToFletValue(literal.Value), parameterType))
            return false;
        return IsTypeAssignableTo(argumentType, parameterType);
    }

    /// <summary>Whether an argument is gradual: its static type does not decide which overload it fits.</summary>
    private bool IsGradualArgument(ExpressionSyntax argument) =>
        argument is not ReferenceExpressionSyntax && InferExpressionType(argument) == FletTypeFacts.Any;

    private OverloadChoice ChooseOverload(CallExpressionSyntax call, IReadOnlyList<OverloadCandidate> candidates)
    {
        List<OverloadCandidate> fitting = [];
        foreach (OverloadCandidate candidate in candidates)
        {
            if (!TryBindForOverload(call, candidate.Parameters, out ExpressionSyntax?[] bound))
                continue;
            bool fits = true;
            for (int index = 0; index < bound.Length && fits; index++)
            {
                if (bound[index] is { } argument)
                    fits = ArgumentFits(argument, candidate.Parameters[index], candidate.Module);
            }
            if (fits)
                fitting.Add(candidate);
        }
        return new OverloadChoice(
            fitting.Count switch { 0 => OverloadChoiceKind.None, 1 => OverloadChoiceKind.Static, _ => OverloadChoiceKind.Runtime },
            fitting);
    }

    private void ReportNoOverloadFits(CallExpressionSyntax call, string shownName, IReadOnlyList<OverloadCandidate> candidates)
    {
        string arguments = string.Join(", ", call.Arguments.Select(argument => argument is NamedArgumentSyntax named
            ? $"{named.Name}: {InferExpressionType(named.Expression)}"
            : InferExpressionType(argument is ReferenceExpressionSyntax reference ? reference.Target : argument)));
        Report("FLET1441",
            $"No overload of '{shownName}' accepts ({arguments}). The overloads are: " +
            string.Join("; ", candidates.Select(candidate =>
                $"{candidate.Display} (line {LineOf(candidate.Module, candidate.DeclarationSpan)})")) + ".",
            call.Span);
    }

    /// <summary>
    /// Compiles a call to an overload set: one static call when the argument types settle it, otherwise a run-time
    /// choice. <paramref name="compileCall"/> compiles a call to one candidate, given the (possibly rewritten) call
    /// and receiver.
    /// </summary>
    private void CompileOverloadedCall(
        CallExpressionSyntax call,
        string shownName,
        IReadOnlyList<OverloadCandidate> candidates,
        ExpressionSyntax? receiver,
        Action<CallExpressionSyntax, ExpressionSyntax?, OverloadCandidate> compileCall)
    {
        OverloadChoice choice = ChooseOverload(call, candidates);
        switch (choice.Kind)
        {
            case OverloadChoiceKind.None:
                ReportNoOverloadFits(call, shownName, candidates);
                if (receiver is not null)
                {
                    CompileExpression(receiver);
                    Emit(OpCode.Pop, receiver.Span);
                }
                CompileDiscardedArguments(call);
                return;
            case OverloadChoiceKind.Static:
                compileCall(call, receiver, choice.Fitting[0]);
                return;
            default:
                EmitRuntimeOverloadChoice(call, receiver, choice.Fitting, compileCall);
                return;
        }
    }

    /// <summary>
    /// The run-time choice: the receiver and the arguments are evaluated once, in source order, into temporaries;
    /// each candidate but the last is guarded by TypeIs tests on the gradual arguments its parameters constrain;
    /// the last is called without a test, so a value no candidate accepts meets that candidate's ordinary
    /// parameter contract and its ordinary run-time type error.
    /// </summary>
    private void EmitRuntimeOverloadChoice(
        CallExpressionSyntax call,
        ExpressionSyntax? receiver,
        IReadOnlyList<OverloadCandidate> fitting,
        Action<CallExpressionSyntax, ExpressionSyntax?, OverloadCandidate> compileCall)
    {
        Dictionary<string, VariableSymbol> scope = new(StringComparer.Ordinal);
        List<ExpressionSyntax> rewritten = [];
        ExpressionSyntax? receiverName = null;
        List<(ExpressionSyntax Value, VariableSymbol Symbol)> pending = [];

        // Types are read before the temporaries' scope exists, so they see the original expressions.
        string? receiverType = receiver is null ? null : InferExpressionType(receiver);
        string[] argumentTypes = call.Arguments
            .Select(argument => InferExpressionType(argument is NamedArgumentSyntax named ? named.Expression : argument))
            .ToArray();

        if (receiver is not null)
        {
            VariableSymbol symbol = AllocateTemporary("overload-receiver", receiverType) with
            {
                TypeName = receiverType == FletTypeFacts.Any ? null : receiverType,
                InferredTypeName = receiverType
            };
            CompileExpression(receiver);
            EmitStore(symbol, receiver.Span);
            receiverName = NameTemporary(scope, symbol, receiver.Span);
        }
        for (int index = 0; index < call.Arguments.Count; index++)
        {
            ExpressionSyntax argument = call.Arguments[index];
            ExpressionSyntax value = argument is NamedArgumentSyntax named ? named.Expression : argument;
            if (value is ReferenceExpressionSyntax)
            {
                // A ref names storage; it is passed as written in whichever branch runs.
                rewritten.Add(argument);
                continue;
            }
            string type = argumentTypes[index];
            VariableSymbol symbol = AllocateTemporary("overload-argument", type) with
            {
                TypeName = type == FletTypeFacts.Any ? null : type,
                InferredTypeName = type
            };
            CompileExpression(value);
            EmitStore(symbol, value.Span);
            NameExpressionSyntax temporary = NameTemporary(scope, symbol, value.Span);
            pending.Add((temporary, symbol));
            rewritten.Add(argument is NamedArgumentSyntax namedArgument
                ? new NamedArgumentSyntax(namedArgument.NameToken, namedArgument.ColonToken, temporary)
                : temporary);
        }

        CallExpressionSyntax rewrittenCall = new(call.Target, call.OpenParenthesisToken, rewritten,
            call.CloseParenthesisToken);
        _scopes.Add(scope);

        // A candidate that constrains no gradual argument accepts whatever the others refuse, so it goes last.
        List<(OverloadCandidate Candidate, List<(VariableSymbol Symbol, string TestType)> Tests)> ordered = fitting
            .Select(candidate => (candidate, GradualTests(rewrittenCall, candidate, pending)))
            .OrderBy(entry => entry.Item2.Count == 0 ? 1 : 0)
            .ToList();

        List<int> endJumps = [];
        for (int index = 0; index < ordered.Count; index++)
        {
            (OverloadCandidate candidate, List<(VariableSymbol Symbol, string TestType)> tests) = ordered[index];
            bool last = index == ordered.Count - 1;
            List<int> nextJumps = [];
            if (!last)
            {
                foreach ((VariableSymbol symbol, string testType) in tests)
                {
                    EmitLoad(symbol, call.Span);
                    Emit(OpCode.TypeIs, AddConstant(FletValue.FromString(testType)), call.Span);
                    nextJumps.Add(EmitJump(OpCode.JumpIfFalse, call.Span));
                }
            }
            compileCall(rewrittenCall, receiverName, candidate);
            if (last)
                break;
            endJumps.Add(EmitJump(OpCode.Jump, call.Span));
            foreach (int jump in nextJumps)
                PatchJump(jump, _instructions.Count);
        }
        foreach (int jump in endJumps)
            PatchJump(jump, _instructions.Count);
        PopScope();
    }

    /// <summary>The TypeIs tests that admit a call to <paramref name="candidate"/>: one per gradual argument it constrains.</summary>
    private List<(VariableSymbol Symbol, string TestType)> GradualTests(
        CallExpressionSyntax rewrittenCall,
        OverloadCandidate candidate,
        List<(ExpressionSyntax Value, VariableSymbol Symbol)> temporaries)
    {
        List<(VariableSymbol, string)> tests = [];
        if (!TryBindForOverload(rewrittenCall, candidate.Parameters, out ExpressionSyntax?[] bound))
            return tests;
        for (int index = 0; index < bound.Length; index++)
        {
            if (bound[index] is not { } argument || candidate.Parameters[index].Type is not { } type)
                continue;
            (ExpressionSyntax Value, VariableSymbol Symbol) temporary = temporaries.FirstOrDefault(entry =>
                ReferenceEquals(entry.Value, argument));
            if (temporary.Symbol is null || temporary.Symbol.TypeName is not null)
                continue;
            string? test = RuntimeOverloadTest(type.Name, candidate.Module);
            if (test is not null)
                tests.Add((temporary.Symbol, test));
        }
        return tests;
    }

    /// <summary>
    /// The type a gradual argument is tested against to admit a parameter of type <paramref name="parameterType"/>.
    /// Overloads are disjoint by family, so the family is enough: any number for a numeric parameter, the
    /// container for a generic one. The chosen overload's own contract then checks the exact type.
    /// </summary>
    private string? RuntimeOverloadTest(string parameterType, ModuleState module)
    {
        bool nullable = IsNullableOrOptional(parameterType, out string valueType);
        ClassifiedType classified = ClassifyType(valueType, module);
        string? test = classified.Family switch
        {
            TypeFamily.Any => null,
            TypeFamily.Number => FletTypeFacts.Number,
            TypeFamily.Generic => classified.Key,
            _ => valueType
        };
        if (test is null)
            return null;
        if (nullable)
            test += "?";
        return EncodeRuntimeTypeName(module, test);
    }

    private NameExpressionSyntax NameTemporary(Dictionary<string, VariableSymbol> scope, VariableSymbol symbol, TextSpan span)
    {
        string name = $"$overload_{_temporaryCounter}_{scope.Count}";
        scope[name] = symbol;
        return new NameExpressionSyntax(new SyntaxToken(SyntaxKind.IdentifierToken, span.Start, name));
    }

    /// <summary>
    /// The return type of a call to an overload set: the chosen overload's, or when the choice is made at run
    /// time, the one type every candidate returns (Any when they differ).
    /// </summary>
    private string InferOverloadedReturnType(
        CallExpressionSyntax call, IReadOnlyList<OverloadCandidate> candidates, Func<OverloadCandidate, string> returnType)
    {
        OverloadChoice choice = ChooseOverload(call, candidates);
        if (choice.Kind == OverloadChoiceKind.None)
            return FletTypeFacts.Any;
        string[] types = choice.Fitting.Select(returnType).Distinct(StringComparer.Ordinal).ToArray();
        return types.Length == 1 ? types[0] : FletTypeFacts.Any;
    }

    // ---------------------------------------------------------------------------------------------------
    // Function values
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// The overload an expected function type picks for a reference to an overload set, by exact parameter types.
    /// </summary>
    private T? SelectOverloadForValue<T>(IReadOnlyList<T> members, string? expectedType,
        Func<T, (IReadOnlyList<ParameterSyntax> Parameters, ModuleState Module)> describe) where T : class
    {
        if (expectedType is null || !FletTypeFacts.TryGetFunctionType(
                FletTypeFacts.GetNonNullableTypeName(expectedType), out string[] parameters, out _))
            return null;
        List<T> matches = members.Where(member =>
        {
            (IReadOnlyList<ParameterSyntax> candidateParameters, ModuleState module) = describe(member);
            if (candidateParameters.Count != parameters.Length)
                return false;
            for (int index = 0; index < parameters.Length; index++)
            {
                ParameterSyntax parameter = candidateParameters[index];
                if (parameter.IsReference || parameter.Type is null ||
                    !string.Equals(ResolveVisibleTypeName(module, parameter.Type.Name), parameters[index],
                        StringComparison.Ordinal))
                    return false;
            }
            return true;
        }).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private void ReportOverloadedValue(string shownName, IReadOnlyList<OverloadCandidate> candidates, TextSpan span)
    {
        Report("FLET1443",
            $"'{shownName}' has several overloads, so a reference to it needs an expected function type that picks " +
            "one by its parameter types, such as a typed variable or a parameter of function type. The overloads " +
            "are: " + string.Join("; ", candidates.Select(candidate => candidate.Display)) + ".",
            span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
    }

    /// <summary>The overloads of a module function this module can call: its own, and the exported ones of others.</summary>
    private IReadOnlyList<FunctionBuilder> VisibleOverloads(FunctionBuilder representative)
    {
        if (representative.Overloads is not { Count: > 1 } set)
            return [representative];
        return set.Where(member => ReferenceEquals(member.Module, _currentModule) || member.IsExported).ToList();
    }

    // ---------------------------------------------------------------------------------------------------
    // Call sites
    // ---------------------------------------------------------------------------------------------------

    /// <summary>A call to a module function by name: the function itself, or the overload the call fits.</summary>
    private void CompileFunctionCallSite(
        CallExpressionSyntax call, FunctionBuilder function, string functionName, string? expectedType)
    {
        IReadOnlyList<FunctionBuilder> overloads = VisibleOverloads(function);
        if (overloads.Count <= 1)
        {
            FunctionBuilder target = overloads.Count == 1 ? overloads[0] : function;
            CompileFletFunctionCall(call, target, functionName, GetFunctionTypeArguments(call, target, expectedType));
            return;
        }
        CompileOverloadedCall(call, functionName, overloads.Select(member => FunctionCandidate(member)).ToList(), null,
            (boundCall, _, candidate) => CompileFletFunctionCall(boundCall, (FunctionBuilder)candidate.Callee,
                functionName, NoTypeArguments));
    }

    /// <summary>
    /// The function a reference to a module function names: itself, or for an overload set the member an expected
    /// function type picks. False, with FLET1443 and a null pushed, when nothing picks one.
    /// </summary>
    private bool TrySelectFunctionValue(
        ExpressionSyntax reference, string shownName, FunctionBuilder function, out FunctionBuilder? chosen)
    {
        IReadOnlyList<FunctionBuilder> overloads = VisibleOverloads(function);
        if (overloads.Count <= 1)
        {
            chosen = overloads.Count == 1 ? overloads[0] : function;
            return true;
        }
        chosen = SelectOverloadForValue(overloads, GetExpectedTypeHint(reference),
            member => (member.Parameters, member.Module));
        if (chosen is not null)
            return true;
        ReportOverloadedValue(shownName, overloads.Select(member => FunctionCandidate(member)).ToList(), reference.Span);
        return false;
    }

    private string InferFunctionValueType(ExpressionSyntax reference, FunctionBuilder function)
    {
        IReadOnlyList<FunctionBuilder> overloads = VisibleOverloads(function);
        FunctionBuilder? chosen = overloads.Count <= 1
            ? overloads.Count == 1 ? overloads[0] : function
            : SelectOverloadForValue(overloads, GetExpectedTypeHint(reference), member => (member.Parameters, member.Module));
        return chosen is null
            ? FletTypeFacts.Any
            : InferFunctionType(chosen.Parameters, chosen.ReturnType, chosen.Module);
    }

    /// <summary>The return type of a call to an overloaded qualified function, static method, method or super method.</summary>
    private bool TryInferOverloadedMemberCallType(
        CallExpressionSyntax call, MemberAccessExpressionSyntax memberAccess, out string type)
    {
        type = FletTypeFacts.Any;
        string name = memberAccess.NameToken.Text;
        if (TryGetQualifiedModuleMemberName(memberAccess, out string? qualifiedName))
        {
            if (TryResolveFunction(qualifiedName, out FunctionBuilder? function) && function is not null &&
                VisibleOverloads(function).Count > 1)
            {
                type = InferFletCallReturnType(call, function);
                return true;
            }
            return false;
        }

        List<MethodBuilder>? methods = null;
        if (TryResolveTypeReceiver(memberAccess.Receiver, out ClassBuilder? staticType) && staticType is not null)
        {
            if (staticType.NamedConstructors.ContainsKey(name))
                return false;
            methods = FindMethods(staticType.StaticMethods, name);
        }
        else if (memberAccess.Receiver is NameExpressionSyntax { IdentifierToken.Text: "super" })
        {
            TryResolveSuperMethods(name, out methods);
        }
        else if (TryResolveReceiverClass(memberAccess.Receiver, out ClassBuilder? classBuilder) && classBuilder is not null)
        {
            methods = FindMethods(classBuilder.Methods, name);
        }

        if (methods is not { Count: > 1 })
            return false;
        type = TypeAnalysisFacts.MakeSafeResultType(
            InferOverloadedReturnType(call, methods.Select(MethodCandidate).ToList(),
                candidate => ((MethodBuilder)candidate.Callee).ReturnType is { } returnType
                    ? ResolveVisibleTypeName(candidate.Module, returnType.Name)
                    : FletTypeFacts.Any),
            memberAccess.IsSafe);
        return true;
    }
}
