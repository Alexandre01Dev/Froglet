using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private void PredeclareEnum(EnumDeclarationSyntax declaration, bool isExported)
    {
        string name = declaration.Identifier.Text;
        if (name == FletTypeFacts.Result)
        {
            Report("FLET1257", "Result is a built-in type and cannot be declared by user code.",
                declaration.Identifier.Span);
            return;
        }
        if (IsDeclaredUserTypeName(_currentModule, name))
        {
            Report("FLET1252", $"Type '{name}' is already declared.", declaration.Identifier.Span);
            return;
        }
        EnumBuilder builder = new(_enumBuilders.Count, name, declaration, _currentModule, isExported)
        {
            // Validated with the variants; the names are needed earlier, when a signature mentions this enum.
            TypeParameters = declaration.TypeParameters?.Names.Where(parameter => parameter.Length > 0)
                .Distinct(StringComparer.Ordinal).ToArray() ?? []
        };
        _currentModule.Enums.Add(name, builder);
        _currentModule.LocalEnums.Add(name, builder);
        _enumBuilders.Add(builder);
    }

    private void ValidateEnumDeclaration(EnumDeclarationSyntax declaration)
    {
        if (!_currentModule.LocalEnums.TryGetValue(declaration.Identifier.Text, out EnumBuilder? builder) ||
            !ReferenceEquals(builder.Declaration, declaration))
            return;
        if (declaration.Variants.Count == 0)
            Report("FLET1252", $"Enum '{builder.Name}' must declare at least one variant.", declaration.Span);
        builder.TypeParameters = ValidateTypeParameterList(declaration.TypeParameters, $"enum '{builder.Name}'");
        EnterTypeParameterScope(builder.TypeParameters);
        HashSet<string> variants = new(StringComparer.Ordinal);
        foreach (EnumVariantSyntax variant in declaration.Variants)
        {
            if (!variants.Add(variant.Identifier.Text))
            {
                Report("FLET1252", $"Enum '{builder.Name}' declares variant '{variant.Identifier.Text}' more than once.",
                    variant.Identifier.Span);
            }
            foreach (TypeReferenceSyntax type in variant.PayloadTypes)
                ValidateTypeReference(type);
            builder.AddVariant(variant);
        }
        LeaveTypeParameterScope();
    }

    private bool TryResolveEnum(string name, out EnumBuilder? builder)
    {
        if (!FletTypeFacts.IsNullableType(name) && name.EndsWith('>'))
            name = GenericTypeNames.GetBaseName(name);
        return _currentModule.Enums.TryGetValue(name, out builder);
    }

    private bool TryResolveEnumVariant(string enumName, string variantName, out EnumBuilder? enumBuilder,
        out int variantIndex)
    {
        variantIndex = -1;
        if (!TryResolveEnum(enumName, out enumBuilder) || enumBuilder is null)
            return false;
        variantIndex = enumBuilder.Variants.FindIndex(variant =>
            string.Equals(variant.Name, variantName, StringComparison.Ordinal));
        return variantIndex >= 0;
    }

    private bool TryGetEnumVariant(MemberAccessExpressionSyntax member, out EnumBuilder? enumBuilder,
        out int variantIndex)
    {
        enumBuilder = null;
        variantIndex = -1;
        if (member.Receiver is MemberAccessExpressionSyntax qualified &&
            TryGetQualifiedModuleMemberName(qualified, out string? qualifiedEnumName))
        {
            // `models.Direction.North`: an enum reached through an include alias.
            return TryResolveEnumVariant(qualifiedEnumName, member.NameToken.Text, out enumBuilder,
                out variantIndex);
        }
        return member.Receiver is NameExpressionSyntax enumName &&
            TryResolveEnumVariant(enumName.IdentifierToken.Text, member.NameToken.Text, out enumBuilder,
                out variantIndex);
    }

    private void CompileEnumMember(MemberAccessExpressionSyntax member, EnumBuilder enumBuilder, int variantIndex)
    {
        FletEnumVariantDefinition variant = enumBuilder.Variants[variantIndex];
        if (variant.PayloadTypes.Count != 0)
        {
            Report("FLET1253", $"Enum variant '{enumBuilder.Name}.{variant.Name}' requires " +
                $"{variant.PayloadTypes.Count} payload argument(s).", member.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), member.Span);
            return;
        }
        EmitEnumInstruction(OpCode.MakeEnum, enumBuilder.Id, variantIndex, member.Span);
    }

    private bool CompileEnumConstructor(CallExpressionSyntax call, MemberAccessExpressionSyntax member,
        string? expectedType = null)
    {
        if (!TryGetEnumVariant(member, out EnumBuilder? enumBuilder, out int variantIndex) || enumBuilder is null)
            return false;
        if (enumBuilder.IsBuiltInResult)
        {
            Report("FLET1253", "Use the unqualified Ok(value) or Err(error) Result constructor.", call.Span);
            foreach (ExpressionSyntax argument in call.Arguments)
            {
                CompileValueArgument(argument);
                Emit(OpCode.Pop, argument.Span);
            }
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return true;
        }
        FletEnumVariantDefinition variant = enumBuilder.Variants[variantIndex];
        IReadOnlyDictionary<string, string> typeArguments =
            GetEnumTypeArguments(call, enumBuilder, variant, call.Arguments, expectedType);
        call = RejectNamedArguments(call, "enum variant constructors take positional arguments only.");
        if (call.Arguments.Count != variant.PayloadTypes.Count)
        {
            Report("FLET1253", $"Enum variant '{enumBuilder.Name}.{variant.Name}' expects " +
                $"{variant.PayloadTypes.Count} payload argument(s), but received {call.Arguments.Count}.", call.Span);
        }
        int count = Math.Min(call.Arguments.Count, variant.PayloadTypes.Count);
        for (int index = 0; index < count; index++)
        {
            ExpressionSyntax argument = call.Arguments[index];
            string payloadType = SubstituteParameterType(
                GetEnumPayloadDeclaredType(enumBuilder, variant, index), typeArguments);
            CompileExpression(argument, payloadType);
            ValidateTypeCompatibility(InferExpressionType(argument), payloadType, "enum payload",
                $"{enumBuilder.Name}.{variant.Name}", argument.Span);
            EmitTypeCheck(payloadType, argument.Span);
        }
        for (int index = count; index < call.Arguments.Count; index++)
        {
            CompileExpression(call.Arguments[index]);
            Emit(OpCode.Pop, call.Arguments[index].Span);
        }
        for (int index = count; index < variant.PayloadTypes.Count; index++)
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
        EmitEnumInstruction(OpCode.MakeEnum, enumBuilder.Id, variantIndex, call.Span);
        return true;
    }

    private void CompileContextualEnumMember(ContextualMemberAccessExpressionSyntax member, string? expectedType)
    {
        string? expectedEnumType = expectedType is null
            ? null
            : FletTypeFacts.GetNonNullableTypeName(expectedType);
        if (expectedEnumType is not null && TryResolveEnum(expectedEnumType, out EnumBuilder? enumBuilder) &&
            enumBuilder is not null)
        {
            int variantIndex = enumBuilder.Variants.FindIndex(variant => variant.Name == member.MemberName.Text);
            if (variantIndex >= 0)
            {
                FletEnumVariantDefinition variant = enumBuilder.Variants[variantIndex];
                if (variant.PayloadTypes.Count == 0)
                {
                    EmitEnumInstruction(OpCode.MakeEnum, enumBuilder.Id, variantIndex, member.Span);
                    return;
                }
                Report("FLET1253", $"Enum variant '{enumBuilder.Name}.{variant.Name}' requires " +
                    $"{variant.PayloadTypes.Count} payload argument(s).", member.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), member.Span);
                return;
            }
        }
        Report("FLET1253", $"Contextual enum member '.{member.MemberName.Text}' requires a known expected enum type.",
            member.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), member.Span);
    }

    /// <summary>Links an imported enum under its local (or alias-qualified) name.</summary>
    /// <remarks>
    /// An enum value carries its declared name at runtime, so two different enums sharing a declared name cannot
    /// both be visible in one module (`FLET1310`), whatever names they are imported under.
    /// </remarks>
    private void LinkEnumImport(ModuleState module, ResolvedModuleImport import, EnumBuilder imported)
    {
        if (module.Enums.TryGetValue(import.LocalName, out EnumBuilder? existing))
        {
            if (!ReferenceEquals(existing, imported))
                Report("FLET1308", $"Import name '{import.LocalName}' conflicts with another symbol.", import.Span);
            return;
        }
        if (module.Classes.ContainsKey(import.LocalName) || module.Records.ContainsKey(import.LocalName) ||
            module.Newtypes.ContainsKey(import.LocalName))
        {
            Report("FLET1308", $"Import name '{import.LocalName}' conflicts with another symbol.", import.Span);
            return;
        }
        if (module.Enums.Values.Any(candidate => !ReferenceEquals(candidate, imported) &&
                string.Equals(candidate.Name, imported.Name, StringComparison.Ordinal)))
        {
            Report("FLET1310",
                $"Enum '{imported.Name}' conflicts with another enum of the same name visible in this module.",
                import.Span);
            return;
        }
        module.Enums.Add(import.LocalName, imported);
    }

    /// <summary>The name the current module gives an enum: an unqualified import first, then an alias form.</summary>
    private string GetVisibleEnumName(EnumBuilder builder) => _currentModule.Enums
        .Where(pair => ReferenceEquals(pair.Value, builder))
        .Select(pair => pair.Key)
        .OrderBy(name => name.Contains('.') ? 1 : 0)
        .ThenBy(name => name, StringComparer.Ordinal)
        .FirstOrDefault() ?? builder.Name;

    /// <summary>Maps an enum named in its declaring module to its name as the current module sees it.</summary>
    private bool TryResolveVisibleEnumName(ModuleState declaringModule, string typeName, out string visibleName)
    {
        visibleName = typeName;
        if (typeName == FletTypeFacts.Result || !declaringModule.Enums.TryGetValue(typeName, out EnumBuilder? builder))
            return false;
        visibleName = GetVisibleEnumName(builder);
        return true;
    }

    /// <summary>Two spellings of one enum (an import and an alias) are the same type; two enums never are.</summary>
    private bool TryGetEnumAssignability(string sourceTypeName, string targetTypeName, out bool assignable)
    {
        assignable = false;
        string sourceValue = FletTypeFacts.GetNonNullableTypeName(sourceTypeName);
        string targetValue = FletTypeFacts.GetNonNullableTypeName(targetTypeName);
        if (sourceValue.IndexOf('<') >= 0 || targetValue.IndexOf('<') >= 0 ||
            !_currentModule.Enums.TryGetValue(sourceValue, out EnumBuilder? source) ||
            !_currentModule.Enums.TryGetValue(targetValue, out EnumBuilder? target) ||
            source.IsBuiltInResult || target.IsBuiltInResult)
        {
            return false;
        }
        assignable = ReferenceEquals(source, target) &&
            (!FletTypeFacts.IsNullableType(sourceTypeName) || FletTypeFacts.IsNullableType(targetTypeName));
        return true;
    }

    private void EmitEnumInstruction(OpCode opCode, int enumId, int variantIndex, TextSpan span) =>
        _instructions.Add(new Instruction(opCode, enumId, variantIndex, span, _currentModule.Source.SourceIndex));

    private sealed class EnumBuilder(int id, string name, EnumDeclarationSyntax? declaration,
        ModuleState module, bool isExported, bool isBuiltInResult = false)
    {
        public int Id { get; } = id;
        public string Name { get; } = name;
        public EnumDeclarationSyntax? Declaration { get; } = declaration;
        public ModuleState Module { get; } = module;
        public bool IsExported { get; } = isExported;
        public bool IsBuiltInResult { get; } = isBuiltInResult;
        public IReadOnlyList<string> TypeParameters { get; set; } = [];
        public List<FletEnumVariantDefinition> Variants { get; } = [];

        public static EnumBuilder CreateResult(int id, ModuleState module)
        {
            EnumBuilder result = new(id, FletTypeFacts.Result, null, module, isExported: true,
                isBuiltInResult: true);
            result.Variants.Add(new FletEnumVariantDefinition("Ok", [FletTypeFacts.Any + "?"]));
            result.Variants.Add(new FletEnumVariantDefinition("Err", [FletTypeFacts.Any + "?"]));
            return result;
        }

        public void AddVariant(EnumVariantSyntax variant)
        {
            if (Variants.Any(existing => existing.Name == variant.Identifier.Text))
                return;
            Variants.Add(new FletEnumVariantDefinition(variant.Identifier.Text,
                variant.PayloadTypes.Select(type => type.Name).ToArray()));
        }

        public FletEnumDefinition ToDefinition(Func<ModuleState, string, string> normalizeTypeName) => new(
            Id,
            Name,
            Variants.Select(variant =>
            {
                string[] runtimePayloadTypes = variant.PayloadTypes
                    .Select(typeName => normalizeTypeName(Module, typeName)).ToArray();
                return new FletEnumVariantDefinition(variant.Name, variant.PayloadTypes)
                {
                    RuntimePayloadTypes = runtimePayloadTypes.SequenceEqual(variant.PayloadTypes)
                        ? null
                        : runtimePayloadTypes
                };
            }).ToArray());
    }
}
