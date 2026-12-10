using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// Newtypes (Froglet 0.2, phase A7): <c>type UserId = Int</c>.
/// </summary>
/// <remarks>
/// <para>
/// A newtype is a nominal type distinct from its underlying type: <c>UserId</c> is not assignable to or from
/// <c>Int</c>. A value is built with <c>UserId(x)</c>, which checks <c>x</c> against the underlying type, and read with
/// <c>.value</c>, which gives the underlying value back. Two newtypes over the same type are distinct from each other.
/// </para>
/// <para>
/// The representation is erased, as <c>Duration</c> and <c>Angle</c> are: at runtime a <c>UserId</c> is its
/// <c>Int</c>, so building and reading one costs nothing and every runtime contract naming the newtype checks the
/// underlying type instead. The distinction exists only in the checker; <c>str</c>, display and equality see the
/// underlying value, and a runtime <c>is UserId</c> test cannot be written.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private void PredeclareNewtype(NewtypeDeclarationSyntax declaration, bool isExported)
    {
        string name = declaration.Identifier.Text;
        if (name == FletTypeFacts.Result || FletTypeFacts.IsBuiltIn(name) || name == FletTypeFacts.Never)
        {
            Report("FLET1288", $"'{name}' is a built-in type and cannot be redeclared as a newtype.",
                declaration.Identifier.Span);
            return;
        }
        if (IsDeclaredUserTypeName(_currentModule, name))
        {
            Report("FLET1288", $"Type '{name}' is already declared.", declaration.Identifier.Span);
            return;
        }
        NewtypeBuilder builder = new(name, declaration, _currentModule, isExported);
        _currentModule.Newtypes.Add(name, builder);
        _currentModule.LocalNewtypes.Add(name, builder);
    }

    private static bool IsDeclaredUserTypeName(ModuleState module, string name) =>
        module.Classes.ContainsKey(name) || module.Records.ContainsKey(name) || module.Enums.ContainsKey(name) ||
        module.Newtypes.ContainsKey(name);

    private void ValidateNewtypeDeclaration(NewtypeDeclarationSyntax declaration)
    {
        if (!_currentModule.LocalNewtypes.TryGetValue(declaration.Identifier.Text, out NewtypeBuilder? builder) ||
            !ReferenceEquals(builder.Declaration, declaration))
        {
            return;
        }

        TypeReferenceSyntax underlying = declaration.UnderlyingType;
        ValidateTypeReference(underlying);
        string underlyingName = ResolveVisibleTypeName(_currentModule, underlying.Name);
        if (FletTypeFacts.IsNullableType(underlyingName) ||
            underlying.BaseName is FletTypeFacts.Null or FletTypeFacts.Void or FletTypeFacts.Never)
        {
            Report("FLET1288",
                $"Newtype '{builder.Name}' needs a non-nullable underlying type, but '{underlying.Name}' is not; " +
                $"declare it over the value type and write '{builder.Name}?' where absence is allowed.",
                underlying.Span);
            builder.UnderlyingType = FletTypeFacts.Any;
            return;
        }
        if (NewtypeReachesItself(builder, builder, []))
        {
            Report("FLET1288", $"Newtype '{builder.Name}' is defined in terms of itself.", underlying.Span);
            builder.UnderlyingType = FletTypeFacts.Any;
            return;
        }
        builder.UnderlyingType = underlyingName;
    }

    private static bool NewtypeReachesItself(
        NewtypeBuilder origin, NewtypeBuilder current, HashSet<NewtypeBuilder> seen)
    {
        if (!seen.Add(current))
            return false;
        TypeShape? shape = GenericTypeNames.TryParse(current.Declaration.UnderlyingType.Name);
        if (shape is null)
            return false;
        foreach (string name in MentionedTypeNames(shape))
        {
            if (!current.Module.Newtypes.TryGetValue(name, out NewtypeBuilder? next))
                continue;
            if (ReferenceEquals(next, origin) || NewtypeReachesItself(origin, next, seen))
                return true;
        }
        return false;
    }

    private static IEnumerable<string> MentionedTypeNames(TypeShape shape)
    {
        if (!shape.IsFunction)
            yield return shape.Name;
        foreach (TypeShape argument in shape.Arguments)
        {
            foreach (string name in MentionedTypeNames(argument))
                yield return name;
        }
        if (shape.FunctionReturn is not null)
        {
            foreach (string name in MentionedTypeNames(shape.FunctionReturn))
                yield return name;
        }
    }

    private bool TryResolveNewtype(string name, out NewtypeBuilder? builder) =>
        _currentModule.Newtypes.TryGetValue(name, out builder);

    private bool TryResolveReceiverNewtype(ExpressionSyntax receiver, out NewtypeBuilder? builder)
    {
        string receiverType = FletTypeFacts.GetNonNullableTypeName(InferExpressionType(receiver));
        return TryResolveNewtype(receiverType, out builder);
    }

    private string GetVisibleNewtypeName(NewtypeBuilder builder) => _currentModule.Newtypes
        .Where(pair => ReferenceEquals(pair.Value, builder))
        .Select(pair => pair.Key)
        .OrderBy(name => name.Contains('.') ? 1 : 0)
        .ThenBy(name => name, StringComparer.Ordinal)
        .FirstOrDefault() ?? builder.Name;

    /// <summary>Maps a newtype named in its declaring module to its name as the current module sees it.</summary>
    private bool TryResolveVisibleNewtypeName(ModuleState declaringModule, string typeName, out string visibleName)
    {
        visibleName = typeName;
        if (!declaringModule.Newtypes.TryGetValue(typeName, out NewtypeBuilder? builder))
            return false;
        visibleName = GetVisibleNewtypeName(builder);
        return true;
    }

    /// <summary>The underlying type of a newtype, as the current module names it.</summary>
    private string GetNewtypeUnderlyingType(NewtypeBuilder builder) =>
        ResolveVisibleTypeName(builder.Module, builder.UnderlyingType ?? FletTypeFacts.Any);

    /// <summary>Two spellings of one newtype (import, alias) are one type; two newtypes never are.</summary>
    private bool TryGetNewtypeAssignability(string sourceTypeName, string targetTypeName, out bool assignable)
    {
        assignable = false;
        if (!TryResolveNewtype(FletTypeFacts.GetNonNullableTypeName(sourceTypeName), out NewtypeBuilder? source) ||
            !TryResolveNewtype(FletTypeFacts.GetNonNullableTypeName(targetTypeName), out NewtypeBuilder? target))
        {
            return false;
        }
        assignable = ReferenceEquals(source, target) &&
            (!FletTypeFacts.IsNullableType(sourceTypeName) || FletTypeFacts.IsNullableType(targetTypeName));
        return true;
    }

    /// <summary>Replaces a newtype by its erased underlying type, as every runtime contract sees it.</summary>
    private TypeShape EraseNewtype(ModuleState module, TypeShape shape)
    {
        if (!module.Newtypes.TryGetValue(shape.Name, out NewtypeBuilder? builder))
            return shape;
        TypeShape? underlying = GenericTypeNames.TryParse(builder.UnderlyingType ?? FletTypeFacts.Any);
        if (underlying is null)
            return new TypeShape(FletTypeFacts.Any, [], shape.IsNullable);
        TypeShape erased = Erase(builder.Module, underlying, []);
        return shape.IsNullable ? erased.WithNullable(true) : erased;
    }

    /// <summary>
    /// Every newtype under each name a module spells it with, to its erased runtime contract
    /// (<see cref="BytecodeModule.NewtypeErasures"/>). A name that two modules give to different newtypes with
    /// different contracts is left out, and so is one another module gives to a record, a class or an enum: the
    /// backends then refuse a slot of that name, as they did before.
    /// </summary>
    private Dictionary<string, string> BuildNewtypeErasures()
    {
        Dictionary<string, string> erasures = new(StringComparer.Ordinal);
        HashSet<string> ambiguous = new(StringComparer.Ordinal);
        Func<ModuleState, string, string> erase = CreateErasingNormalizer([]);
        foreach (ModuleState module in _modules.Values)
        {
            foreach (string name in module.Newtypes.Keys)
            {
                string erased = erase(module, name);
                if (erased == name || ambiguous.Contains(name))
                    continue;
                if (erasures.TryGetValue(name, out string? earlier) && earlier != erased)
                {
                    erasures.Remove(name);
                    ambiguous.Add(name);
                    continue;
                }
                erasures[name] = erased;
            }
        }
        foreach (ModuleState module in _modules.Values)
        {
            foreach (string name in erasures.Keys.ToArray())
            {
                if (module.Records.ContainsKey(name) || module.Classes.ContainsKey(name) || module.Enums.ContainsKey(name))
                    erasures.Remove(name);
            }
        }
        return erasures;
    }

    private void CompileNewtypeConstruction(CallExpressionSyntax call, NewtypeBuilder builder)
    {
        string name = GetVisibleNewtypeName(builder);
        call = RejectNamedArguments(call, $"'{name}' takes its value as one positional argument.");
        if (call.Arguments.Count != 1)
        {
            Report("FLET1288",
                $"Newtype '{name}' is built from exactly one value: {name}(value), but received " +
                $"{call.Arguments.Count} argument(s).",
                call.Span);
            foreach (ExpressionSyntax extra in call.Arguments)
            {
                CompileValueArgument(extra);
                Emit(OpCode.Pop, extra.Span);
            }
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return;
        }

        ExpressionSyntax value = call.Arguments[0];
        string underlying = GetNewtypeUnderlyingType(builder);
        CompileValueArgument(value, underlying);
        if (ValidateNumericLiteralRange(value, underlying, "newtype", name))
            ValidateTypeCompatibility(InferExpressionType(value), underlying, "newtype", name, value.Span);
        EmitTypeCheck(underlying, value.Span);
    }

    /// <summary>Compiles <c>id.value</c>, the value a newtype wraps; returns false for other receivers.</summary>
    private bool TryCompileNewtypeMember(MemberAccessExpressionSyntax memberAccess)
    {
        if (!TryResolveReceiverNewtype(memberAccess.Receiver, out NewtypeBuilder? builder) || builder is null)
            return false;
        if (memberAccess.NameToken.Text != "value")
        {
            Report("FLET1288",
                $"Newtype '{GetVisibleNewtypeName(builder)}' has a single member, 'value'; " +
                $"'{memberAccess.NameToken.Text}' belongs to its underlying type, so read it through '.value'.",
                memberAccess.NameToken.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
            return true;
        }
        CompileExpression(memberAccess.Receiver);
        return true;
    }

    private bool TryInferNewtypeMemberType(MemberAccessExpressionSyntax memberAccess, out string typeName)
    {
        typeName = FletTypeFacts.Any;
        if (!TryResolveReceiverNewtype(memberAccess.Receiver, out NewtypeBuilder? builder) || builder is null)
            return false;
        if (memberAccess.NameToken.Text == "value")
            typeName = TypeAnalysisFacts.MakeSafeResultType(GetNewtypeUnderlyingType(builder), memberAccess.IsSafe);
        return true;
    }

    /// <summary>Refuses <c>id.value = x</c>: a newtype value is immutable, like a record.</summary>
    private bool TryRejectNewtypeMemberAssignment(MemberAccessExpressionSyntax target)
    {
        if (!TryResolveReceiverNewtype(target.Receiver, out NewtypeBuilder? builder) || builder is null)
            return false;
        Report("FLET1288",
            $"A newtype value is immutable; build a new one with {GetVisibleNewtypeName(builder)}(value).",
            target.NameToken.Span);
        return true;
    }

    private void LinkNewtypeImport(ModuleState module, ResolvedModuleImport import, NewtypeBuilder imported)
    {
        if (module.Newtypes.TryGetValue(import.LocalName, out NewtypeBuilder? existing))
        {
            if (!ReferenceEquals(existing, imported))
                Report("FLET1308", $"Import name '{import.LocalName}' conflicts with another symbol.", import.Span);
            return;
        }
        if (module.Classes.ContainsKey(import.LocalName) || module.Records.ContainsKey(import.LocalName) ||
            module.Enums.ContainsKey(import.LocalName))
        {
            Report("FLET1308", $"Import name '{import.LocalName}' conflicts with another symbol.", import.Span);
            return;
        }
        module.Newtypes.Add(import.LocalName, imported);
    }

    private sealed class NewtypeBuilder(
        string name, NewtypeDeclarationSyntax declaration, ModuleState module, bool isExported)
    {
        public string Name { get; } = name;
        public NewtypeDeclarationSyntax Declaration { get; } = declaration;
        public ModuleState Module { get; } = module;
        public bool IsExported { get; } = isExported;
        public TextSpan Span => Declaration.Span;

        /// <summary>The underlying type as the declaring module names it; null until validated.</summary>
        public string? UnderlyingType { get; set; }
    }
}
