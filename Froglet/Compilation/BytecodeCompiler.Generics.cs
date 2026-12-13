using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// Simple generics for functions, records and enums (Froglet 0.2, phase A7).
/// </summary>
/// <remarks>
/// <para>
/// A type parameter is a name that the declaration's own types may mention. Inside the declaration it is an opaque
/// type: a value of type <c>T</c> can be stored, passed, returned and compared, and assigned to <c>Any?</c>, but no
/// member, operator or other type accepts it, because Froglet 0.2 generics have no constraints.
/// </para>
/// <para>
/// A use site is instantiated by inference. The arguments of a call — the field values of a record construction, the
/// payload of an enum variant — are lined up against the declared types, each parameter takes the widest type found
/// in its positions, a parameter nothing determined takes it from the expected type when the context provides one,
/// and anything left over is <c>Any</c> for a function (a dynamic result) and <c>Never</c> for a record or enum, whose
/// immutability makes them covariant so that <c>Tree&lt;Never&gt;</c> is assignable to every <c>Tree&lt;X&gt;</c>.
/// Explicit arguments are written as <c>first&lt;Int&gt;(items)</c> or <c>Pair&lt;Int, String&gt;(…)</c>.
/// </para>
/// <para>
/// Runtime representation is erased, as <c>Result&lt;T, E&gt;</c>'s already is: a type parameter becomes <c>Any?</c>
/// in every runtime contract (parameter, return, field, payload, local check), a generic record or enum keeps only its
/// nominal identity, and a collection or function type mentioning a parameter keeps only its kind. Both backends read
/// those same erased contracts, so the VM and typed IL check exactly the same things; type arguments themselves are
/// never checked at runtime, which is why a runtime <c>is</c> test cannot name them.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private static readonly IReadOnlyDictionary<string, string> NoTypeArguments =
        new Dictionary<string, string>(StringComparer.Ordinal);

    // The type parameters of each generic module-level function.
    private readonly Dictionary<FunctionBuilder, IReadOnlyList<string>> _functionTypeParameters = new();

    // Type parameters visible to the types being checked right now: those of the declaration being validated,
    // or of the function (and its enclosing functions) whose body is being compiled.
    private readonly List<string> _typeParameterScope = [];

    // The instantiation inferred for each generic call, construction or enum value, and the expected type it was
    // inferred under, so that re-inferring the type of a nested generic expression is not exponential.
    private readonly Dictionary<SyntaxNode, GenericInstantiation> _genericInstantiations = new();

    // Expected types seen while compiling an expression, so that inference can use them for that same node.
    private readonly Dictionary<ExpressionSyntax, string> _expectedTypeHints = new();

    private sealed record GenericInstantiation(string? ExpectedType, IReadOnlyDictionary<string, string> Arguments);

    // ---------------------------------------------------------------- declarations and scope

    /// <summary>Validates a declaration's type parameter list and returns its names.</summary>
    private List<string> ValidateTypeParameterList(TypeParameterListSyntax? list, string owner)
    {
        if (list is null)
            return [];
        List<string> names = [];
        foreach (SyntaxToken parameter in list.Parameters)
        {
            string name = parameter.Text;
            if (name.Length == 0)
                continue;
            if (names.Contains(name, StringComparer.Ordinal))
            {
                Report("FLET1277", $"Type parameter '{name}' is declared more than once on {owner}.", parameter.Span);
                continue;
            }
            if (IsExistingTypeName(name))
            {
                Report("FLET1277",
                    $"Type parameter '{name}' of {owner} has the name of an existing type; choose another name.",
                    parameter.Span);
            }
            names.Add(name);
        }
        return names;
    }

    /// <summary>Reports a type parameter list where generics are not supported (methods, local functions).</summary>
    private void RejectTypeParameterList(TypeParameterListSyntax? list, string owner)
    {
        if (list is null)
            return;
        Report("FLET1277",
            $"{owner} cannot declare type parameters; only module-level functions, records and enums are generic.",
            list.Span);
    }

    private bool IsExistingTypeName(string name) =>
        FletTypeFacts.IsBuiltIn(name) || name is FletTypeFacts.Never or FletTypeFacts.Future or "Function" ||
        _host.IsKnownType(name) || _currentModule.Classes.ContainsKey(name) ||
        _currentModule.Records.ContainsKey(name) || _currentModule.Enums.ContainsKey(name);

    private bool IsTypeParameterInScope(string name) => _typeParameterScope.Contains(name, StringComparer.Ordinal);

    private void EnterTypeParameterScope(IReadOnlyList<string> parameters)
    {
        _typeParameterScope.Clear();
        _typeParameterScope.AddRange(parameters);
    }

    private void LeaveTypeParameterScope() => _typeParameterScope.Clear();

    private bool IsGenericFunction(FunctionBuilder function) =>
        _functionTypeParameters.TryGetValue(function, out IReadOnlyList<string>? parameters) && parameters.Count > 0;

    /// <summary>The type parameters visible in a function body: its own and every enclosing function's.</summary>
    private List<string> GetTypeParameterScope(FunctionBuilder function)
    {
        List<string> scope = [];
        for (FunctionBuilder? current = function; current is not null; current = current.Parent)
        {
            if (_functionTypeParameters.TryGetValue(current, out IReadOnlyList<string>? own))
                scope.AddRange(own);
        }
        return scope;
    }

    /// <summary>The type parameters of a user generic record or enum, looked up by its visible name.</summary>
    private static IReadOnlyList<string> GetDeclaredTypeParameters(ModuleState module, string typeName)
    {
        string baseName = GenericTypeNames.GetBaseName(typeName);
        if (module.Records.TryGetValue(baseName, out RecordBuilder? record))
            return record.TypeParameters;
        if (module.Enums.TryGetValue(baseName, out EnumBuilder? enumBuilder))
            return enumBuilder.TypeParameters;
        return [];
    }

    private object? ResolveGenericDeclaration(string baseName)
    {
        if (_currentModule.Records.TryGetValue(baseName, out RecordBuilder? record))
            return record.TypeParameters.Count > 0 ? record : null;
        if (_currentModule.Enums.TryGetValue(baseName, out EnumBuilder? enumBuilder))
            return enumBuilder.TypeParameters.Count > 0 ? enumBuilder : null;
        return null;
    }

    private bool IsUserGenericTypeName(ModuleState module, string baseName) =>
        GetDeclaredTypeParameters(module, baseName).Count > 0;

    /// <summary>
    /// Checks a type reference that names a type parameter or a user generic record or enum. Returns false for every
    /// other type, which the general rules then check.
    /// </summary>
    private bool TryValidateGenericTypeReference(TypeReferenceSyntax type)
    {
        if (type.IsFunction)
            return false;
        if (type.PathSegments.Count == 1 && IsTypeParameterInScope(type.BaseName))
        {
            if (type.LessToken is not null)
                Report("FLET1278", $"Type parameter '{type.BaseName}' does not take type arguments.", type.Span);
            return true;
        }

        IReadOnlyList<string> parameters = GetDeclaredTypeParameters(_currentModule, type.BaseName);
        if (parameters.Count == 0)
            return false;
        if (type.TypeArguments.Count != parameters.Count)
        {
            Report("FLET1278",
                $"Generic type '{type.BaseName}' requires {parameters.Count} type argument(s): " +
                $"{type.BaseName}<{string.Join(", ", parameters)}>.",
                type.Span);
        }
        foreach (TypeReferenceSyntax argument in type.TypeArguments)
            ValidateTypeReference(argument);
        return true;
    }

    /// <summary>Refuses a runtime type test that would have to check an erased type argument or parameter.</summary>
    /// <summary>
    /// Reports FLET1279 when the run time cannot test a value against <paramref name="type"/>; true when it did.
    /// <paramref name="subject"/> names what tests it: an <c>is</c>, a cast, a type pattern.
    /// </summary>
    private bool ValidateRuntimeTypeTest(TypeReferenceSyntax type, string subject = "A runtime type test")
    {
        TypeShape? shape = GenericTypeNames.TryParse(type.Name);
        if (shape is null || !MentionsErasedType(shape))
            return false;
        Report("FLET1279",
            $"{subject} cannot check '{type.Name}': generic type arguments, type parameters and " +
            "newtypes are erased at runtime.",
            type.Span);
        return true;
    }

    private bool MentionsErasedType(TypeShape shape) =>
        shape.IsSimpleName && (IsTypeParameterInScope(shape.Name) || _currentModule.Newtypes.ContainsKey(shape.Name)) ||
        !shape.IsFunction && shape.Arguments.Count > 0 && IsUserGenericTypeName(_currentModule, shape.Name) ||
        shape.Arguments.Any(MentionsErasedType) ||
        shape.FunctionReturn is not null && MentionsErasedType(shape.FunctionReturn);

    /// <summary>Refuses a generic function used as a value: it would need a type argument nothing supplies.</summary>
    private void RejectGenericFunctionValue(FunctionBuilder function, TextSpan span)
    {
        if (!IsGenericFunction(function))
            return;
        Report("FLET1279",
            $"Generic function '{function.Name}' cannot be used as a value; call it, or wrap the call in a " +
            "non-generic function.",
            span);
    }

    // ---------------------------------------------------------------- erasure

    /// <summary>
    /// Erases type parameters and generic arguments from a type name, giving the contract the runtime checks.
    /// </summary>
    private string EraseGenericTypeName(ModuleState module, string typeName, IReadOnlyCollection<string> parameters)
    {
        if (parameters.Count == 0 && typeName.IndexOf('<') < 0 && typeName.IndexOf('.') < 0 &&
            module.Newtypes.Count == 0 && !typeName.Contains(FletTypeFacts.Pointer, StringComparison.Ordinal))
            return typeName;
        TypeShape? shape = GenericTypeNames.TryParse(typeName);
        return shape is null ? typeName : Erase(module, shape, parameters).ToString();
    }

    private TypeShape Erase(ModuleState module, TypeShape shape, IReadOnlyCollection<string> parameters)
    {
        if (shape.IsFunction)
        {
            // A function value's contract is compared exactly at runtime, so a signature mentioning a type
            // parameter cannot be kept: only "a function" survives.
            if (GenericTypeNames.Mentions(shape, parameters))
                return new TypeShape(FletTypeFacts.Any, [], false);
            return shape with
            {
                Arguments = shape.Arguments.Select(argument => Erase(module, argument, parameters)).ToArray(),
                FunctionReturn = Erase(module, shape.FunctionReturn!, parameters)
            };
        }
        if (shape.IsSimpleName)
        {
            if (parameters.Contains(shape.Name))
                return new TypeShape(FletTypeFacts.Any, [], true);
            if (module.Newtypes.ContainsKey(shape.Name))
                return EraseNewtype(module, shape);
            // A Pointer is its address: an Int to every runtime contract and every backend (§14.6.2).
            if (shape.Name == FletTypeFacts.Pointer)
                return shape with { Name = FletTypeFacts.Int };
            // An enum value carries its declared name at runtime, whatever alias the source spelled it with.
            return module.Enums.TryGetValue(shape.Name, out EnumBuilder? spelledEnum) &&
                spelledEnum.Name != shape.Name
                ? shape with { Name = spelledEnum.Name }
                : shape;
        }
        if (IsUserGenericTypeName(module, shape.Name))
        {
            string runtimeName = module.Enums.TryGetValue(shape.Name, out EnumBuilder? genericEnum)
                ? genericEnum.Name
                : shape.Name;
            return new TypeShape(runtimeName, [], shape.IsNullable);
        }
        if (shape.Name == FletTypeFacts.ReadList)
            return new TypeShape(FletTypeFacts.List, [], shape.IsNullable);
        if (shape.Name == FletTypeFacts.ReadMap)
            return new TypeShape(FletTypeFacts.Map, [], shape.IsNullable);
        if (GenericTypeNames.Mentions(shape, parameters))
        {
            if (shape.Name == FletTypeFacts.Optional)
                return new TypeShape(FletTypeFacts.Any, [], true);
            if (shape.Name is FletTypeFacts.List or FletTypeFacts.Map ||
                FletTypeFacts.TryGetElementCollectionType(shape.Name, out _, out _) ||
                FletTypeFacts.TryGetKeyedCollectionType(shape.Name, out _, out _, out _))
            {
                return new TypeShape(shape.Name, [], shape.IsNullable);
            }
        }
        return shape with
        {
            Arguments = shape.Arguments.Select(argument => Erase(module, argument, parameters)).ToArray()
        };
    }

    private Func<ModuleState, string, string> CreateErasingNormalizer(IReadOnlyCollection<string> parameters) =>
        (module, typeName) => EncodeRuntimeTypeName(module, EraseGenericTypeName(module, typeName, parameters));

    // ---------------------------------------------------------------- assignability and joins

    /// <summary>
    /// Assignability between two instances of the same user generic record or enum: covariant in every argument,
    /// which is sound because both are immutable.
    /// </summary>
    private bool TryGetGenericAssignability(string sourceTypeName, string targetTypeName, out bool assignable)
    {
        assignable = false;
        if (sourceTypeName.IndexOf('<') < 0 || targetTypeName.IndexOf('<') < 0 ||
            FletTypeFacts.IsFunctionType(sourceTypeName) || FletTypeFacts.IsFunctionType(targetTypeName))
        {
            return false;
        }
        // Compared by declaration, not by spelling: `Pair` and an alias-qualified `pairs.Pair` are one type.
        object? sourceDeclaration = ResolveGenericDeclaration(GenericTypeNames.GetBaseName(sourceTypeName));
        if (sourceDeclaration is null ||
            !ReferenceEquals(sourceDeclaration,
                ResolveGenericDeclaration(GenericTypeNames.GetBaseName(targetTypeName))))
        {
            return false;
        }
        if (FletTypeFacts.IsNullableType(sourceTypeName) && !FletTypeFacts.IsNullableType(targetTypeName))
            return true;
        IReadOnlyList<string> sourceArguments = GenericTypeNames.GetTypeArguments(sourceTypeName);
        IReadOnlyList<string> targetArguments = GenericTypeNames.GetTypeArguments(targetTypeName);
        if (sourceArguments.Count != targetArguments.Count)
            return true;
        assignable = true;
        for (int index = 0; index < sourceArguments.Count && assignable; index++)
            assignable = IsTypeAssignableTo(sourceArguments[index], targetArguments[index]);
        return true;
    }

    /// <summary>Joins two instances of the same covariant generic type argument by argument.</summary>
    private static bool TryJoinCovariantInstances(string left, string right, out string? joined)
    {
        joined = null;
        TypeShape? leftShape = GenericTypeNames.TryParse(left);
        TypeShape? rightShape = GenericTypeNames.TryParse(right);
        if (leftShape is null || rightShape is null || leftShape.IsFunction || rightShape.IsFunction ||
            leftShape.Arguments.Count == 0 || leftShape.Arguments.Count != rightShape.Arguments.Count ||
            !string.Equals(leftShape.Name, rightShape.Name, StringComparison.Ordinal) ||
            leftShape.Name is FletTypeFacts.List or FletTypeFacts.Map or FletTypeFacts.Optional ||
            IsInvariantCollectionName(leftShape.Name))
        {
            return false;
        }
        List<string> arguments = [];
        for (int index = 0; index < leftShape.Arguments.Count; index++)
        {
            string? argument = FindIfExpressionType(leftShape.Arguments[index].ToString(),
                rightShape.Arguments[index].ToString());
            if (argument is null)
                return true;
            arguments.Add(argument);
        }
        joined = $"{leftShape.Name}<{string.Join(", ", arguments)}>";
        return true;
    }

    // ---------------------------------------------------------------- inference

    private void NoteExpectedType(ExpressionSyntax expression, string? expectedType)
    {
        if (expectedType is null)
            return;
        if (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            NoteExpectedType(parenthesized.Expression, expectedType);
            return;
        }
        if (expression is CallExpressionSyntax or MemberAccessExpressionSyntax or GenericConstructionExpressionSyntax)
            _expectedTypeHints[expression] = expectedType;
        // A function type picks one overload when an overloaded name is used as a value.
        else if (expression is NameExpressionSyntax && FletTypeFacts.IsFunctionType(
                     FletTypeFacts.GetNonNullableTypeName(expectedType)))
            _expectedTypeHints[expression] = expectedType;
    }

    private string? GetExpectedTypeHint(ExpressionSyntax expression) =>
        _expectedTypeHints.TryGetValue(expression, out string? hint) ? hint : null;

    /// <summary>Resolves each parameter's observed types to one: the widest that every observation fits.</summary>
    private Dictionary<string, string> ResolveObservations(
        IReadOnlyList<string> parameters, Dictionary<string, List<string>> observations)
    {
        Dictionary<string, string> resolved = new(StringComparer.Ordinal);
        foreach (string parameter in parameters)
        {
            if (!observations.TryGetValue(parameter, out List<string>? found) || found.Count == 0)
                continue;
            string current = found[0];
            foreach (string next in found.Skip(1))
            {
                if (string.Equals(current, next, StringComparison.Ordinal) || IsTypeAssignableTo(next, current))
                    continue;
                if (IsTypeAssignableTo(current, next))
                {
                    current = next;
                    continue;
                }
                // Incompatible observations keep the first: the argument check then reports the second one at
                // its own position, with the usual mismatch message.
                current = FindIfExpressionType(current, next) is { } joined &&
                    IsTypeAssignableTo(current, joined) && IsTypeAssignableTo(next, joined)
                    ? joined
                    : current;
            }
            resolved[parameter] = current;
        }
        return resolved;
    }

    private Dictionary<string, string> CompleteInstantiation(
        SyntaxNode node,
        string? expectedType,
        IReadOnlyList<string> parameters,
        Dictionary<string, string> resolved,
        string? declaredResultType,
        ModuleState declaringModule,
        string filler)
    {
        if (expectedType is not null && declaredResultType is not null && resolved.Count < parameters.Count)
        {
            Dictionary<string, List<string>> expected = new(StringComparer.Ordinal);
            GenericTypeNames.Unify(declaredResultType, expectedType, parameters, expected);
            foreach ((string parameter, string type) in ResolveObservations(parameters, expected))
            {
                if (type != FletTypeFacts.Any || filler == FletTypeFacts.Any)
                    resolved.TryAdd(parameter, type);
            }
        }
        foreach (string parameter in parameters)
            resolved.TryAdd(parameter, filler);
        _genericInstantiations[node] = new GenericInstantiation(expectedType, resolved);
        return resolved;
    }

    private bool TryGetCachedInstantiation(SyntaxNode node, string? expectedType,
        out IReadOnlyDictionary<string, string> arguments)
    {
        if (_genericInstantiations.TryGetValue(node, out GenericInstantiation? cached) &&
            string.Equals(cached.ExpectedType, expectedType, StringComparison.Ordinal))
        {
            arguments = cached.Arguments;
            return true;
        }
        arguments = NoTypeArguments;
        return false;
    }

    /// <summary>Infers the type arguments of a call to a generic Froglet function.</summary>
    private IReadOnlyDictionary<string, string> GetFunctionTypeArguments(
        CallExpressionSyntax call, FunctionBuilder function, string? expectedType)
    {
        if (!_functionTypeParameters.TryGetValue(function, out IReadOnlyList<string>? parameters) ||
            parameters.Count == 0)
        {
            return NoTypeArguments;
        }
        expectedType ??= GetExpectedTypeHint(call);
        if (TryGetCachedInstantiation(call, expectedType, out IReadOnlyDictionary<string, string> cached))
            return cached;

        Dictionary<string, List<string>> observations = new(StringComparer.Ordinal);
        for (int index = 0; index < call.Arguments.Count; index++)
        {
            ExpressionSyntax argument = call.Arguments[index];
            ParameterSyntax? parameter;
            if (argument is NamedArgumentSyntax named)
            {
                parameter = function.Parameters.FirstOrDefault(candidate =>
                    string.Equals(candidate.Identifier.Text, named.Name, StringComparison.Ordinal));
                argument = named.Expression;
            }
            else
            {
                parameter = index < function.Parameters.Count ? function.Parameters[index] : null;
            }
            if (argument is ReferenceExpressionSyntax reference)
                argument = reference.Target;
            if (parameter?.Type is null)
                continue;
            GenericTypeNames.Unify(ResolveVisibleTypeName(function.Module, parameter.Type.Name),
                InferExpressionType(argument), parameters, observations);
        }

        string? declaredReturn = function.ReturnType is null
            ? null
            : ResolveVisibleTypeName(function.Module, function.ReturnType.Name);
        return CompleteInstantiation(call, expectedType, parameters, ResolveObservations(parameters, observations),
            declaredReturn, function.Module, FletTypeFacts.Any);
    }

    private static Dictionary<string, string> CreateExplicitTypeArguments(
        IReadOnlyList<string> parameters, IReadOnlyList<TypeReferenceSyntax> arguments)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        for (int index = 0; index < parameters.Count; index++)
            map[parameters[index]] = index < arguments.Count ? arguments[index].Name : FletTypeFacts.Any;
        return map;
    }

    /// <summary>The static result type of a call to a Froglet function, generic or not.</summary>
    private string InferFletCallReturnType(CallExpressionSyntax call, FunctionBuilder function)
    {
        IReadOnlyList<FunctionBuilder> overloads = VisibleOverloads(function);
        if (overloads.Count > 1)
        {
            return InferOverloadedReturnType(call, overloads.Select(member => FunctionCandidate(member)).ToList(),
                candidate => ((FunctionBuilder)candidate.Callee).ReturnType is { } returnType
                    ? ResolveVisibleTypeName(candidate.Module, returnType.Name)
                    : FletTypeFacts.Any);
        }
        if (function.ReturnType is null)
            return FletTypeFacts.Any;
        string returnType = ResolveVisibleTypeName(function.Module, function.ReturnType.Name);
        return GenericTypeNames.Substitute(returnType, GetFunctionTypeArguments(call, function, null));
    }

    private static string SubstituteParameterType(
        string parameterType, IReadOnlyDictionary<string, string>? typeArguments) =>
        typeArguments is null || typeArguments.Count == 0
            ? parameterType
            : GenericTypeNames.Substitute(parameterType, typeArguments);

    /// <summary>
    /// Compiles a call to a statically resolved Froglet function, binding named arguments, checking arity and
    /// argument types against the instantiated parameter types, and emitting the call.
    /// </summary>
    private void CompileFletFunctionCall(
        CallExpressionSyntax call,
        FunctionBuilder function,
        string functionName,
        IReadOnlyDictionary<string, string> typeArguments)
    {
        call = BindCallArguments(call, function.Parameters, $"Function '{functionName}'", out bool missing);
        int argumentCount = call.Arguments.Count;
        if (!missing && !IsArityValid(call, function.Parameters))
        {
            Report("FLET1205",
                $"Function '{functionName}' expects {DescribeExpectedArguments(function.Parameters)} " +
                $"argument(s), but received {argumentCount}.",
                call.Span);
        }

        CompileFunctionArguments(call, function.Parameters, function.Module, typeArguments);
        ValidateFunctionArguments(call, function.Parameters, function.Module, typeArguments);
        _instructions.Add(new Instruction(
            OpCode.CallFlet,
            function.Id,
            argumentCount,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    // ---------------------------------------------------------------- records

    private IReadOnlyDictionary<string, string> GetRecordTypeArguments(
        CallExpressionSyntax call, RecordBuilder builder, string? expectedType)
    {
        if (builder.TypeParameters.Count == 0)
            return NoTypeArguments;
        expectedType ??= GetExpectedTypeHint(call);
        if (TryGetCachedInstantiation(call, expectedType, out IReadOnlyDictionary<string, string> cached))
            return cached;

        Dictionary<string, List<string>> observations = new(StringComparer.Ordinal);
        foreach (ExpressionSyntax argument in call.Arguments)
        {
            if (argument is not NamedArgumentSyntax named || !TryGetRecordField(builder, named.Name, out int index))
                continue;
            GenericTypeNames.Unify(ResolveVisibleTypeName(builder.Module, builder.Fields[index].TypeName),
                InferExpressionType(named.Expression), builder.TypeParameters, observations);
        }
        string declared = $"{GetVisibleRecordTypeName(builder)}<{string.Join(", ", builder.TypeParameters)}>";
        return CompleteInstantiation(call, expectedType, builder.TypeParameters,
            ResolveObservations(builder.TypeParameters, observations), declared, builder.Module,
            FletTypeFacts.Never);
    }

    private static string MakeGenericInstanceName(string baseName, IReadOnlyList<string> parameters,
        IReadOnlyDictionary<string, string> arguments) =>
        parameters.Count == 0
            ? baseName
            : $"{baseName}<{string.Join(", ", parameters.Select(parameter => arguments[parameter]))}>";

    /// <summary>The static type of a record construction, with its inferred type arguments.</summary>
    private string InferRecordConstructionType(CallExpressionSyntax call, RecordBuilder builder) =>
        MakeGenericInstanceName(GetVisibleRecordTypeName(builder), builder.TypeParameters,
            GetRecordTypeArguments(call, builder, null));

    /// <summary>The type arguments of a generic instance, keyed by the declaration's parameters.</summary>
    private static IReadOnlyDictionary<string, string> GetInstanceTypeArguments(
        IReadOnlyList<string> parameters, string? instanceType, string filler)
    {
        if (parameters.Count == 0)
            return NoTypeArguments;
        IReadOnlyList<string> arguments = instanceType is null ? [] : GenericTypeNames.GetTypeArguments(instanceType);
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        for (int index = 0; index < parameters.Count; index++)
            map[parameters[index]] = index < arguments.Count ? arguments[index] : filler;
        return map;
    }

    /// <summary>The static type of a record field read through a receiver of the given, maybe generic, type.</summary>
    private string GetRecordFieldType(RecordBuilder builder, int fieldIndex, string receiverType)
    {
        string declared = ResolveVisibleTypeName(builder.Module, builder.Fields[fieldIndex].TypeName);
        return builder.TypeParameters.Count == 0
            ? declared
            : GenericTypeNames.Substitute(declared,
                GetInstanceTypeArguments(builder.TypeParameters, receiverType, FletTypeFacts.Any));
    }

    // ---------------------------------------------------------------- enums

    private string GetEnumPayloadDeclaredType(EnumBuilder builder, FletEnumVariantDefinition variant, int index) =>
        builder.IsBuiltInResult
            ? variant.PayloadTypes[index]
            : ResolveVisibleTypeName(builder.Module, variant.PayloadTypes[index]);

    /// <summary>Infers the type arguments of a generic enum variant built at <paramref name="node"/>.</summary>
    private IReadOnlyDictionary<string, string> GetEnumTypeArguments(
        ExpressionSyntax node, EnumBuilder builder, FletEnumVariantDefinition variant,
        IReadOnlyList<ExpressionSyntax> payload, string? expectedType)
    {
        if (builder.TypeParameters.Count == 0)
            return NoTypeArguments;
        expectedType ??= GetExpectedTypeHint(node);
        if (TryGetCachedInstantiation(node, expectedType, out IReadOnlyDictionary<string, string> cached))
            return cached;

        Dictionary<string, List<string>> observations = new(StringComparer.Ordinal);
        int count = Math.Min(payload.Count, variant.PayloadTypes.Count);
        for (int index = 0; index < count; index++)
        {
            GenericTypeNames.Unify(GetEnumPayloadDeclaredType(builder, variant, index),
                InferExpressionType(payload[index]), builder.TypeParameters, observations);
        }
        string declared = $"{GetVisibleEnumName(builder)}<{string.Join(", ", builder.TypeParameters)}>";
        return CompleteInstantiation(node, expectedType, builder.TypeParameters,
            ResolveObservations(builder.TypeParameters, observations), declared, builder.Module,
            FletTypeFacts.Never);
    }

    /// <summary>The static type of an enum variant construction, with its inferred type arguments.</summary>
    private string InferEnumConstructionType(CallExpressionSyntax call, EnumBuilder builder, int variantIndex) =>
        MakeGenericInstanceName(GetVisibleEnumName(builder), builder.TypeParameters,
            GetEnumTypeArguments(call, builder, builder.Variants[variantIndex], call.Arguments, null));

    /// <summary>The static type of a plain variant named as <c>Tree.Empty</c>.</summary>
    private string InferEnumMemberType(MemberAccessExpressionSyntax member, EnumBuilder builder, int variantIndex) =>
        MakeGenericInstanceName(GetVisibleEnumName(builder), builder.TypeParameters,
            GetEnumTypeArguments(member, builder, builder.Variants[variantIndex], [], null));

    /// <summary>A payload's static type for a subject of the given (possibly generic) enum type.</summary>
    private string GetEnumPayloadType(EnumBuilder builder, FletEnumVariantDefinition variant, int index,
        string? subjectType)
    {
        string declared = GetEnumPayloadDeclaredType(builder, variant, index);
        return builder.TypeParameters.Count == 0
            ? declared
            : GenericTypeNames.Substitute(declared,
                GetInstanceTypeArguments(builder.TypeParameters, subjectType, FletTypeFacts.Any));
    }

    // ---------------------------------------------------------------- explicit instantiation

    /// <summary>Compiles <c>first&lt;Int&gt;(items)</c> or <c>Pair&lt;Int, String&gt;(first: 1, …)</c>.</summary>
    private bool TryCompileExplicitGenericConstruction(GenericConstructionExpressionSyntax construction)
    {
        TypeReferenceSyntax type = construction.Type;
        if (type.IsNullable)
            return false;
        CallExpressionSyntax call = CreateExplicitCall(construction);
        if (TryResolveRecord(type.BaseName, out RecordBuilder? record) && record is not null &&
            record.TypeParameters.Count > 0)
        {
            ValidateTypeReference(type);
            CompileRecordConstruction(call, record, null,
                CreateExplicitTypeArguments(record.TypeParameters, type.TypeArguments));
            return true;
        }
        if (TryResolveFunction(type.BaseName, out FunctionBuilder? function) && function is not null &&
            IsGenericFunction(function))
        {
            IReadOnlyList<string> parameters = _functionTypeParameters[function];
            ValidateExplicitFunctionTypeArguments(type, parameters);
            CompileFletFunctionCall(call, function, type.BaseName,
                CreateExplicitTypeArguments(parameters, type.TypeArguments));
            return true;
        }
        if (type.BaseName == "typeOf")
        {
            if (type.TypeArguments.Count != 1 || construction.Arguments.Count != 0)
                Report("FLET3310", "Use typeOf<T>() for a descriptor or typeOf(value) for a runtime name.", construction.Span);
            else
            {
                TypeReferenceSyntax target = type.TypeArguments[0];
                ValidateTypeReference(target);
                string entry = FletReflectionSynthesis.Entry(target.Name);
                if (target.DescendantsAndSelf().OfType<TypeReferenceSyntax>().Any(t => IsTypeParameterInScope(t.BaseName)))
                    Report("FLET3310", "An erased type parameter has no runtime descriptor. Pass typeOf<Concrete>() from the caller.", target.Span);
                else if (TryResolveFunction(entry, out var factory) && factory is not null)
                {
                    CompileFletFunctionCall(call, factory, entry, NoTypeArguments);
                    return true;
                }
                else
                    Report("FLET3310", $"Cannot generate the descriptor for '{target.Name}'.", target.Span);
            }
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), construction.Span);
            return true;
        }
        if (TryCompileJsonDecode(construction))
            return true;
        if (TryCompileJsonEncode(construction))
            return true;
        return TryCompileReifiedNativeConstruction(construction);
    }

    private void ValidateExplicitFunctionTypeArguments(TypeReferenceSyntax type, IReadOnlyList<string> parameters)
    {
        if (type.TypeArguments.Count != parameters.Count)
        {
            Report("FLET1278",
                $"Generic function '{type.BaseName}' requires {parameters.Count} type argument(s): " +
                $"{type.BaseName}<{string.Join(", ", parameters)}>.",
                type.Span);
        }
        foreach (TypeReferenceSyntax argument in type.TypeArguments)
            ValidateTypeReference(argument);
    }

    private bool TryInferExplicitGenericConstructionType(
        GenericConstructionExpressionSyntax construction, out string typeName)
    {
        typeName = FletTypeFacts.Any;
        TypeReferenceSyntax type = construction.Type;
        if (type.IsNullable)
            return false;
        if (TryResolveRecord(type.BaseName, out RecordBuilder? record) && record is not null &&
            record.TypeParameters.Count > 0)
        {
            typeName = MakeGenericInstanceName(GetVisibleRecordTypeName(record), record.TypeParameters,
                CreateExplicitTypeArguments(record.TypeParameters, type.TypeArguments));
            return true;
        }
        if (TryResolveFunction(type.BaseName, out FunctionBuilder? function) && function is not null &&
            IsGenericFunction(function))
        {
            typeName = function.ReturnType is null
                ? FletTypeFacts.Any
                : GenericTypeNames.Substitute(ResolveVisibleTypeName(function.Module, function.ReturnType.Name),
                    CreateExplicitTypeArguments(_functionTypeParameters[function], type.TypeArguments));
            return true;
        }
        if (type.BaseName == "typeOf")
        {
            typeName = "TypeInfo";
            return true;
        }
        return TryInferReifiedNativeConstructionType(construction, out typeName);
    }

    private static CallExpressionSyntax CreateExplicitCall(GenericConstructionExpressionSyntax construction) =>
        new(new NameExpressionSyntax(construction.Type.NameToken), construction.OpenParenthesisToken,
            construction.Arguments, construction.CloseParenthesisToken);
}
