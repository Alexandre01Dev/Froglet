using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Froglet.InterfaceModel;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Froglet.Generators;

[Generator(LanguageNames.CSharp)]
public sealed class FrogletNativeSourceGenerator : IIncrementalGenerator
{
    private const string ModuleAttributeName = "Froglet.Hosting.FletModuleAttribute";
    private const string FunctionAttributeName = "Froglet.Hosting.FletFunctionAttribute";
    private const string TypeAttributeName = "Froglet.Hosting.FletTypeAttribute";
    private const string ConstructorAttributeName = "Froglet.Hosting.FletConstructorAttribute";
    private const string MethodAttributeName = "Froglet.Hosting.FletMethodAttribute";
    private const string PropertyAttributeName = "Froglet.Hosting.FletPropertyAttribute";
    private const string EventAttributeName = "Froglet.Hosting.FletEventAttribute";
    private const string InterfaceMarkerStart = "// <froglet-native-interface>";
    private const string InterfaceMarkerEnd = "// </froglet-native-interface>";
    private const string InterfaceFileMarker = "// file:";
    private const string InterfaceContentMarker = "// content:";

    private static readonly HashSet<string> FrogletKeywords = new(StringComparer.Ordinal)
    {
        "var", "const", "ref", "if", "else", "while", "for", "in", "is", "break", "continue",
        "defer", "using", "try", "catch", "finally", "throw", "fun", "return", "on", "event",
        "emit", "import", "include", "use", "as", "exclude", "export", "abstract", "static",
        "override", "class", "struct", "interface", "extends", "init", "private", "readonly",
        "this", "super", "true", "false", "null"
    };

    private static readonly DiagnosticDescriptor InvalidModule = new(
        "FROGGEN101",
        "Invalid Froglet native module",
        "Froglet native module '{0}' must be a top-level, non-generic static partial class",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor InvalidModuleMetadata = new(
        "FROGGEN102",
        "Invalid Froglet native module metadata",
        "Froglet native module '{0}' has invalid metadata: {1}",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor InvalidFunction = new(
        "FROGGEN103",
        "Invalid Froglet native function",
        "C# method '{0}' cannot be exposed as a Froglet native function: {1}",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor DuplicateFunction = new(
        "FROGGEN104",
        "Duplicate Froglet native function",
        "Froglet native function name '{0}' is declared more than once in module '{1}'; C# overloads need a " +
        "Froglet name each (the attribute's Name), because native modules register one function per name",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor DuplicateModule = new(
        "FROGGEN105",
        "Duplicate Froglet native module",
        "Froglet native module name '{0}' is declared more than once",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor InvalidType = new(
        "FROGGEN107",
        "Invalid Froglet native type",
        "C# type '{0}' cannot be exposed as a Froglet native type: {1}",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor DuplicateType = new(
        "FROGGEN108",
        "Duplicate Froglet native type",
        "Froglet native type name '{0}' is declared more than once in module '{1}'",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor InvalidConstructor = new(
        "FROGGEN109",
        "Invalid Froglet native constructor",
        "C# method '{0}' cannot be exposed as a Froglet native constructor: {1}",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor DuplicateConstructor = new(
        "FROGGEN110",
        "Duplicate Froglet native constructor",
        "Froglet native type '{0}' declares more than one constructor",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor InvalidMember = new(
        "FROGGEN111",
        "Invalid Froglet native member",
        "C# method '{0}' cannot be exposed as a Froglet native member: {1}",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor DuplicateMember = new(
        "FROGGEN112",
        "Duplicate Froglet native member",
        "Froglet native member name '{0}.{1}' is declared more than once",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor InvalidEvent = new(
        "FROGGEN113",
        "Invalid Froglet native event",
        "C# method '{0}' cannot declare a Froglet native event: {1}",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor DuplicateEvent = new(
        "FROGGEN114",
        "Duplicate Froglet native event",
        "Froglet native event name '{0}' is declared more than once in module '{1}'",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor ContradictoryPolicy = new(
        "FROGGEN115",
        "Contradictory Froglet native policy",
        "C# method '{0}' declares a contradictory real-time or allocation policy: {1}",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<NativeModuleCandidate> modules = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                ModuleAttributeName,
                static (node, _) => node is ClassDeclarationSyntax,
                static (attributeContext, _) => new NativeModuleCandidate(
                    (INamedTypeSymbol)attributeContext.TargetSymbol,
                    attributeContext.Attributes[0]));

        context.RegisterSourceOutput(modules.Collect(), static (productionContext, candidates) =>
            Generate(productionContext, candidates));
    }

    private static void Generate(
        SourceProductionContext context,
        ImmutableArray<NativeModuleCandidate> candidates)
    {
        HashSet<string> moduleNames = new(StringComparer.Ordinal);
        List<NativeModuleModel> generatedModules = new();
        foreach (NativeModuleCandidate candidate in candidates
                     .OrderBy(candidate => candidate.Type.ToDisplayString(), StringComparer.Ordinal))
        {
            NativeModuleModel? module = CreateModule(context, candidate);
            if (module is null)
                continue;
            if (!moduleNames.Add(module.Name))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DuplicateModule,
                    candidate.Type.Locations.FirstOrDefault(),
                    module.Name));
                continue;
            }

            context.AddSource(
                $"{SanitizeHintName(candidate.Type.ToDisplayString())}.FrogletNative.g.cs",
                SourceText.From(WriteModule(module), Encoding.UTF8));
            generatedModules.Add(module);
        }

        context.AddSource(
            "FrogletNativeInterfaces.FrogletNative.g.cs",
            SourceText.From(WriteInterfaceCarrier(generatedModules), Encoding.UTF8));
    }

    private static NativeModuleModel? CreateModule(
        SourceProductionContext context,
        NativeModuleCandidate candidate)
    {
        INamedTypeSymbol type = candidate.Type;
        if (!type.IsStatic || type.Arity != 0 || type.ContainingType is not null || !IsPartial(type))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                InvalidModule,
                type.Locations.FirstOrDefault(),
                type.ToDisplayString()));
            return null;
        }
        if (type.GetMembers("FrogletModule").Length != 0)
        {
            ReportInvalidModuleMetadata(context, type, "member name 'FrogletModule' is reserved by the generator");
            return null;
        }

        string? name = GetConstructorString(candidate.Attribute, 0);
        string versionText = GetNamedString(candidate.Attribute, "Version") ?? "1.0.0";
        string? interfaceFileName = GetNamedString(candidate.Attribute, "InterfaceFileName");
        string? platforms = GetNamedString(candidate.Attribute, "Platforms");
        int apiVersion = GetNamedInt(candidate.Attribute, "ApiVersion") ?? 1;
        if (platforms is not null && !ArePlatformNames(platforms))
        {
            ReportInvalidModuleMetadata(context, type,
                $"'{platforms}' is not a list of platform names (windows, macos, linux, android, ios, web, desktop, mobile, apple, unix, native)");
            return null;
        }
        if (string.IsNullOrWhiteSpace(name) || !IsQualifiedName(name!))
        {
            ReportInvalidModuleMetadata(context, type, "the module name must be a qualified Froglet name");
            return null;
        }
        if (!Version.TryParse(versionText, out _))
        {
            ReportInvalidModuleMetadata(context, type, $"'{versionText}' is not a valid version");
            return null;
        }
        if (apiVersion != 1)
        {
            ReportInvalidModuleMetadata(context, type, $"Froglet API version '{apiVersion}' is not supported");
            return null;
        }
        interfaceFileName ??= name + ".fleti";
        if (!IsInterfaceFileName(interfaceFileName))
        {
            ReportInvalidModuleMetadata(
                context,
                type,
                "the interface file name must be a local file name ending in '.fleti'");
            return null;
        }

        List<NativeFunctionModel> functions = new();
        HashSet<string> functionNames = new(StringComparer.Ordinal);
        foreach (IMethodSymbol method in type.GetMembers().OfType<IMethodSymbol>()
                     .Where(method => FindAttribute(method, FunctionAttributeName) is not null)
                     .OrderBy(method => method.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0))
        {
            AttributeData attribute = FindAttribute(method, FunctionAttributeName)!;
            NativeFunctionModel? function = CreateFunction(context, method, attribute, functions.Count);
            if (function is null)
                continue;
            if (!functionNames.Add(function.Name))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DuplicateFunction,
                    method.Locations.FirstOrDefault(),
                    function.Name,
                    name));
                continue;
            }
            functions.Add(function);
        }

        List<NativeDeclaredTypeModel> types = new();
        HashSet<string> typeNames = new(StringComparer.Ordinal);
        int memberIndex = 0;
        foreach (INamedTypeSymbol nestedType in type.GetTypeMembers()
                     .Where(nested => FindAttribute(nested, TypeAttributeName) is not null)
                     .OrderBy(nested => nested.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0))
        {
            AttributeData typeAttribute = FindAttribute(nestedType, TypeAttributeName)!;
            NativeDeclaredTypeModel? nativeType = CreateType(context, nestedType, typeAttribute, ref memberIndex);
            if (nativeType is null)
            {
                continue;
            }
            if (!typeNames.Add(nativeType.Name))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DuplicateType,
                    nestedType.Locations.FirstOrDefault(),
                    nativeType.Name,
                    name));
                continue;
            }
            types.Add(nativeType);
        }

        List<NativeEventModel> events = new();
        HashSet<string> eventNames = new(StringComparer.Ordinal);
        foreach (IMethodSymbol method in type.GetMembers().OfType<IMethodSymbol>()
                     .Where(method => FindAttribute(method, EventAttributeName) is not null)
                     .OrderBy(method => method.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0))
        {
            NativeEventModel? nativeEvent = CreateEvent(
                context,
                method,
                FindAttribute(method, EventAttributeName)!);
            if (nativeEvent is null)
            {
                continue;
            }
            if (!eventNames.Add(nativeEvent.Name))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DuplicateEvent,
                    method.Locations.FirstOrDefault(),
                    nativeEvent.Name,
                    name));
                continue;
            }
            events.Add(nativeEvent);
        }

        return new NativeModuleModel(
            type,
            name!,
            versionText,
            apiVersion,
            interfaceFileName,
            functions,
            types,
            events)
        {
            Platforms = platforms
        };
    }

    private static NativeFunctionModel? CreateFunction(
        SourceProductionContext context,
        IMethodSymbol method,
        AttributeData attribute,
        int index)
    {
        if (!method.IsStatic || method.MethodKind != MethodKind.Ordinary || method.IsGenericMethod)
            return ReportInvalidFunction(context, method, "the method must be a non-generic static method");
        if (method.Parameters.Any(parameter =>
                parameter.IsParams || parameter.RefKind is RefKind.Out or RefKind.In))
        {
            return ReportInvalidFunction(context, method, "out, in, and params parameters are not supported");
        }
        string name = GetConstructorString(attribute, 0) ?? LowerFirst(method.Name);
        if (!IsIdentifier(name))
            return ReportInvalidFunction(context, method, $"'{name}' is not a valid Froglet function name");

        if (!TryMapType(
                method.ReturnType,
                method.ReturnNullableAnnotation,
                method.ContainingType,
                allowVoid: true,
                out NativeTypeModel? returnType))
            return ReportInvalidFunction(context, method, $"return type '{method.ReturnType}' is not supported");

        List<NativeParameterModel> parameters = new();
        bool foundOptional = false;
        bool hasReference = false;
        Dictionary<string, string> parameterDocumentation = ReadParameterDocumentation(method);
        foreach (IParameterSymbol parameter in method.Parameters)
        {
            if (!IsIdentifier(parameter.Name))
                return ReportInvalidFunction(
                    context,
                    method,
                    $"parameter name '{parameter.Name}' is not valid in Froglet");
            if (!TryMapType(
                    parameter.Type,
                    parameter.NullableAnnotation,
                    method.ContainingType,
                    allowVoid: false,
                    out NativeTypeModel? type))
                return ReportInvalidFunction(context, method, $"parameter type '{parameter.Type}' is not supported");
            bool isReference = parameter.RefKind == RefKind.Ref;
            hasReference |= isReference;
            if (foundOptional && !parameter.HasExplicitDefaultValue)
                return ReportInvalidFunction(context, method, "required parameters cannot follow optional parameters");
            string? defaultExpression = null;
            if (parameter.HasExplicitDefaultValue && !TryFormatDefault(parameter, out defaultExpression))
                return ReportInvalidFunction(context, method, $"default value for '{parameter.Name}' is not supported");

            foundOptional |= parameter.HasExplicitDefaultValue;
            parameters.Add(new NativeParameterModel(
                parameter.Name,
                type!,
                parameter.HasExplicitDefaultValue,
                parameter.HasExplicitDefaultValue ? defaultExpression! : string.Empty,
                parameterDocumentation.TryGetValue(parameter.Name, out string? description) ? description : null,
                isReference));
        }

        if (hasReference && !GetNamedBool(attribute, "MayAllocate", defaultValue: true))
        {
            return ReportInvalidFunction(
                context,
                method,
                "ref adapters allocate a FletReferenceCell and must declare MayAllocate = true");
        }

        string? attributeSummary = GetNamedString(attribute, "Summary");
        string summary = (!string.IsNullOrWhiteSpace(attributeSummary) ? attributeSummary : null) ??
            ReadSummary(method) ?? $"Calls the native C# method {method.Name}.";
        FletInterfaceFunctionModel interfaceModel = new(
            name,
            summary,
            returnType!.FrogletName,
            parameters.Select(parameter => new FletInterfaceParameterModel(
                parameter.Name,
                parameter.Type.FrogletName,
                parameter.IsOptional,
                parameter.Description,
                parameter.IsReference)).ToArray(),
            isVariadic: false,
            realTimeSafe: GetNamedBool(attribute, "RealTimeSafe"),
            mayAllocate: GetNamedBool(attribute, "MayAllocate", defaultValue: true));
        return new NativeFunctionModel(
            method,
            interfaceModel,
            returnType!,
            parameters,
            index);
    }

    private static NativeDeclaredTypeModel? CreateType(
        SourceProductionContext context,
        INamedTypeSymbol type,
        AttributeData attribute,
        ref int memberIndex)
    {
        if (type.Arity != 0 || type.TypeKind != TypeKind.Class)
        {
            ReportInvalidType(context, type, "the type must be a non-generic class");
            return null;
        }
        bool objectBacked = !type.IsStatic;

        string? name = GetConstructorString(attribute, 0);
        if (string.IsNullOrWhiteSpace(name) || !IsIdentifier(name!))
        {
            ReportInvalidType(context, type, "the Froglet type name must be a valid identifier");
            return null;
        }

        string? attributeSummary = GetNamedString(attribute, "Summary");
        string summary = (!string.IsNullOrWhiteSpace(attributeSummary) ? attributeSummary : null) ??
            ReadTypeSummary(type) ?? $"Provides the native {name} type.";

        List<IMethodSymbol> constructorMethods = type.GetMembers().OfType<IMethodSymbol>()
            .Where(method => FindAttribute(method, ConstructorAttributeName) is not null)
            .OrderBy(method => method.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0)
            .ToList();
        if (constructorMethods.Count > 1)
        {
            foreach (IMethodSymbol duplicate in constructorMethods.Skip(1))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DuplicateConstructor,
                    duplicate.Locations.FirstOrDefault(),
                    name));
            }
        }

        NativeConstructorModel? constructor = constructorMethods.Count == 0
            ? null
            : CreateConstructor(
                context,
                constructorMethods[0],
                FindAttribute(constructorMethods[0], ConstructorAttributeName)!,
                type,
                name!,
                objectBacked);

        List<NativeMemberModel> members = new();
        HashSet<string> memberNames = new(StringComparer.Ordinal);
        foreach (IMethodSymbol method in type.GetMembers().OfType<IMethodSymbol>()
                     .Where(method => FindAttribute(method, MethodAttributeName) is not null ||
                         FindAttribute(method, PropertyAttributeName) is not null)
                     .OrderBy(method => method.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0))
        {
            AttributeData? methodAttribute = FindAttribute(method, MethodAttributeName);
            AttributeData? propertyAttribute = FindAttribute(method, PropertyAttributeName);
            if (methodAttribute is not null && propertyAttribute is not null)
            {
                ReportInvalidMember(context, method, "a method cannot declare both FletMethod and FletProperty");
                continue;
            }

            NativeMemberModel? member = methodAttribute is not null
                ? CreateMethod(context, method, methodAttribute, memberIndex, objectBacked)
                : CreateProperty(context, type, method, propertyAttribute!, memberIndex, objectBacked);
            if (member is null)
            {
                continue;
            }
            memberIndex++;
            if (!memberNames.Add(member.Name))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DuplicateMember,
                    method.Locations.FirstOrDefault(),
                    name,
                    member.Name));
                continue;
            }
            members.Add(member);
        }
        foreach (IPropertySymbol property in type.GetMembers().OfType<IPropertySymbol>()
                     .Where(property => FindAttribute(property, PropertyAttributeName) is not null)
                     .OrderBy(property => property.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0))
        {
            NativeMemberModel? member = CreateObjectProperty(
                context,
                type,
                property,
                FindAttribute(property, PropertyAttributeName)!,
                memberIndex,
                objectBacked);
            if (member is null)
                continue;
            memberIndex++;
            if (!memberNames.Add(member.Name))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DuplicateMember,
                    property.Locations.FirstOrDefault(),
                    name,
                    member.Name));
                continue;
            }
            members.Add(member);
        }

        FletInterfaceTypeModel interfaceModel = new(
            name!,
            members.Select(member => member.Interface).ToArray(),
            summary,
            constructor is null ? null : new[] { constructor.Interface });
        return new NativeDeclaredTypeModel(type, interfaceModel, constructor, members, objectBacked);
    }

    private static NativeConstructorModel? CreateConstructor(
        SourceProductionContext context,
        IMethodSymbol method,
        AttributeData attribute,
        INamedTypeSymbol declaredType,
        string typeName,
        bool objectBacked)
    {
        bool isClrConstructor = method.MethodKind == MethodKind.Constructor && !method.IsStatic;
        bool isObjectFactory = IsStaticOrdinaryMethod(method) &&
            SymbolEqualityComparer.Default.Equals(method.ReturnType, declaredType);
        if (objectBacked && !isClrConstructor && !isObjectFactory)
        {
            return ReportInvalidConstructor(
                context,
                method,
                "an object-backed type requires an instance constructor or static factory returning that type");
        }
        if (!objectBacked &&
            (!IsStaticOrdinaryMethod(method) || method.ReturnType.SpecialType != SpecialType.System_Int64))
        {
            return ReportInvalidConstructor(
                context,
                method,
                "the method must be a non-generic static method returning a positive Int64 handle");
        }
        if (!TryCreateParameters(
                method,
                0,
                allowOptional: true,
                allowReference: false,
                declaredType.ContainingType!,
                out List<NativeParameterModel>? parameters,
                out string? reason))
        {
            return ReportInvalidConstructor(context, method, reason!);
        }

        if (GetNamedBool(attribute, "RealTimeSafe"))
        {
            return ReportContradictoryConstructorPolicy(
                context,
                method,
                "construction allocates its handle or registered instance and is excluded from " +
                "real-time callbacks, so a native constructor cannot declare RealTimeSafe = true");
        }
        if (!GetNamedBool(attribute, "MayAllocate", defaultValue: true))
        {
            return ReportContradictoryConstructorPolicy(
                context,
                method,
                "construction allocates its handle or registered instance, so a native constructor " +
                "must keep MayAllocate = true");
        }

        string? attributeSummary = GetNamedString(attribute, "Summary");
        string summary = (!string.IsNullOrWhiteSpace(attributeSummary) ? attributeSummary : null) ??
            ReadSummary(method) ?? $"Constructs a native {typeName} value.";
        FletInterfaceConstructorModel interfaceModel = new(
            summary,
            parameters!.Select(CreateInterfaceParameter).ToArray(),
            GetNamedBool(attribute, "RealTimeSafe"),
            GetNamedBool(attribute, "MayAllocate", defaultValue: true));
        return new NativeConstructorModel(method, interfaceModel, parameters!);
    }

    private static NativeMemberModel? CreateMethod(
        SourceProductionContext context,
        IMethodSymbol method,
        AttributeData attribute,
        int index,
        bool objectBacked)
    {
        if (objectBacked &&
            (method.IsStatic || method.MethodKind != MethodKind.Ordinary || method.IsGenericMethod))
        {
            return ReportInvalidMember(
                context,
                method,
                "an object-backed method must be a non-generic instance method");
        }
        if (!objectBacked && !HasHandleReceiver(method))
        {
            return ReportInvalidMember(
                context,
                method,
                "the method must be static, non-generic, and start with an Int64 handle parameter");
        }
        if (!TryMapType(
                method.ReturnType,
                method.ReturnNullableAnnotation,
                method.ContainingType.ContainingType!,
                allowVoid: true,
                out NativeTypeModel? returnType))
        {
            return ReportInvalidMember(context, method, $"return type '{method.ReturnType}' is not supported");
        }
        if (!TryCreateParameters(
                method,
                objectBacked ? 0 : 1,
                allowOptional: true,
                allowReference: true,
                method.ContainingType.ContainingType!,
                out List<NativeParameterModel>? parameters,
                out string? reason))
        {
            return ReportInvalidMember(context, method, reason!);
        }
        if (parameters!.Any(parameter => parameter.IsReference) &&
            !GetNamedBool(attribute, "MayAllocate", defaultValue: true))
        {
            return ReportInvalidMember(
                context,
                method,
                "ref adapters allocate a FletReferenceCell and must declare MayAllocate = true");
        }

        string name = GetConstructorString(attribute, 0) ?? LowerFirst(method.Name);
        if (!IsIdentifier(name))
        {
            return ReportInvalidMember(context, method, $"'{name}' is not a valid Froglet member name");
        }
        string? attributeSummary = GetNamedString(attribute, "Summary");
        string summary = (!string.IsNullOrWhiteSpace(attributeSummary) ? attributeSummary : null) ??
            ReadSummary(method) ?? $"Calls the native C# method {method.Name}.";
        FletInterfaceMemberModel interfaceModel = new(
            name,
            summary,
            returnType!.FrogletName,
            FletInterfaceMemberKind.Method,
            parameters.Select(CreateInterfaceParameter).ToArray(),
            realTimeSafe: GetNamedBool(attribute, "RealTimeSafe"),
            mayAllocate: GetNamedBool(attribute, "MayAllocate", defaultValue: true));
        return new NativeMemberModel(method, null, interfaceModel, returnType, parameters!, index);
    }

    private static NativeMemberModel? CreateProperty(
        SourceProductionContext context,
        INamedTypeSymbol containingType,
        IMethodSymbol getter,
        AttributeData attribute,
        int index,
        bool objectBacked)
    {
        bool isValidObjectGetter = !getter.IsStatic && getter.MethodKind == MethodKind.Ordinary &&
            !getter.IsGenericMethod && getter.Parameters.Length == 0;
        if (objectBacked && !isValidObjectGetter)
        {
            return ReportInvalidMember(
                context,
                getter,
                "an object-backed property getter must be a non-generic instance method without parameters");
        }
        if (!objectBacked && (!HasHandleReceiver(getter) || getter.Parameters.Length != 1))
        {
            return ReportInvalidMember(
                context,
                getter,
                "a property getter must be static, non-generic, and accept only an Int64 handle");
        }
        if (!TryMapType(
                getter.ReturnType,
                getter.ReturnNullableAnnotation,
                containingType.ContainingType!,
                allowVoid: false,
                out NativeTypeModel? returnType))
        {
            return ReportInvalidMember(context, getter, $"property type '{getter.ReturnType}' is not supported");
        }

        string name = GetConstructorString(attribute, 0) ?? LowerFirst(getter.Name);
        if (!IsIdentifier(name))
        {
            return ReportInvalidMember(context, getter, $"'{name}' is not a valid Froglet member name");
        }

        IMethodSymbol? setter = null;
        string? setterName = GetNamedString(attribute, "Setter");
        if (!string.IsNullOrWhiteSpace(setterName))
        {
            IMethodSymbol[] candidates = containingType.GetMembers(setterName!).OfType<IMethodSymbol>().ToArray();
            bool validSetter = objectBacked
                ? candidates.Length == 1 && IsValidObjectPropertySetter(candidates[0], getter)
                : candidates.Length == 1 && IsValidPropertySetter(candidates[0], getter);
            if (!validSetter)
            {
                return ReportInvalidMember(
                    context,
                    getter,
                    $"setter '{setterName}' does not match the native property getter");
            }
            setter = candidates[0];
        }

        string? attributeSummary = GetNamedString(attribute, "Summary");
        string summary = (!string.IsNullOrWhiteSpace(attributeSummary) ? attributeSummary : null) ??
            ReadSummary(getter) ?? $"Gets the native {name} property.";
        FletInterfaceMemberModel interfaceModel = new(
            name,
            summary,
            returnType!.FrogletName,
            FletInterfaceMemberKind.Property,
            realTimeSafe: GetNamedBool(attribute, "RealTimeSafe"),
            mayAllocate: GetNamedBool(attribute, "MayAllocate", defaultValue: true),
            isWritable: setter is not null);
        return new NativeMemberModel(getter, setter, interfaceModel, returnType, Array.Empty<NativeParameterModel>(),
            index);
    }

    private static NativeMemberModel? CreateObjectProperty(
        SourceProductionContext context,
        INamedTypeSymbol containingType,
        IPropertySymbol property,
        AttributeData attribute,
        int index,
        bool objectBacked)
    {
        if (!objectBacked)
        {
            return ReportInvalidMember(
                context,
                property,
                "C# property declarations require an object-backed FletType");
        }
        if (property.IsStatic || property.IsIndexer || property.GetMethod is null)
        {
            return ReportInvalidMember(
                context,
                property,
                "an object-backed property must be a readable non-indexed instance property");
        }
        if (!string.IsNullOrWhiteSpace(GetNamedString(attribute, "Setter")))
        {
            return ReportInvalidMember(
                context,
                property,
                "a C# property uses its own setter and cannot name a separate Setter method");
        }
        if (!TryMapType(
                property.Type,
                property.NullableAnnotation,
                containingType.ContainingType!,
                allowVoid: false,
                out NativeTypeModel? returnType))
        {
            return ReportInvalidMember(context, property, $"property type '{property.Type}' is not supported");
        }

        string name = GetConstructorString(attribute, 0) ?? LowerFirst(property.Name);
        if (!IsIdentifier(name))
            return ReportInvalidMember(context, property, $"'{name}' is not a valid Froglet member name");
        string? attributeSummary = GetNamedString(attribute, "Summary");
        string summary = (!string.IsNullOrWhiteSpace(attributeSummary) ? attributeSummary : null) ??
            ReadSummary(property) ?? $"Gets the native {name} property.";
        FletInterfaceMemberModel interfaceModel = new(
            name,
            summary,
            returnType!.FrogletName,
            FletInterfaceMemberKind.Property,
            realTimeSafe: GetNamedBool(attribute, "RealTimeSafe"),
            mayAllocate: GetNamedBool(attribute, "MayAllocate", defaultValue: true),
            isWritable: property.SetMethod is not null);
        return new NativeMemberModel(
            property.GetMethod,
            property.SetMethod,
            interfaceModel,
            returnType,
            Array.Empty<NativeParameterModel>(),
            index,
            usesPropertyAccess: true);
    }

    private static NativeEventModel? CreateEvent(
        SourceProductionContext context,
        IMethodSymbol method,
        AttributeData attribute)
    {
        if (!IsStaticOrdinaryMethod(method) || method.ReturnsVoid is false)
        {
            return ReportInvalidEvent(
                context,
                method,
                "the signature marker must be a non-generic static Void method");
        }
        if (!TryCreateParameters(
                method,
                0,
                allowOptional: false,
                allowReference: false,
                method.ContainingType,
                out List<NativeParameterModel>? parameters,
                out string? reason))
        {
            return ReportInvalidEvent(context, method, reason!);
        }

        string name = GetConstructorString(attribute, 0) ?? LowerFirst(method.Name);
        if (!IsQualifiedName(name))
        {
            return ReportInvalidEvent(context, method, $"'{name}' is not a valid qualified Froglet event name");
        }
        string emitter = GetNamedString(attribute, "Emitter") ?? "native host";
        if (string.IsNullOrWhiteSpace(emitter))
        {
            return ReportInvalidEvent(context, method, "the emitter description cannot be empty");
        }
        string? attributeSummary = GetNamedString(attribute, "Summary");
        string summary = (!string.IsNullOrWhiteSpace(attributeSummary) ? attributeSummary : null) ??
            ReadSummary(method) ?? $"Declares the native event {name}.";
        FletInterfaceEventModel interfaceModel = new(
            name,
            summary,
            parameters!.Select(CreateInterfaceParameter).ToArray(),
            GetNamedBool(attribute, "IsRealTime"),
            GetNamedBool(attribute, "MayAllocate", defaultValue: true),
            emitter);
        return new NativeEventModel(method, interfaceModel);
    }

    private static bool TryCreateParameters(
        IMethodSymbol method,
        int startIndex,
        bool allowOptional,
        bool allowReference,
        INamedTypeSymbol moduleType,
        out List<NativeParameterModel>? parameters,
        out string? reason)
    {
        parameters = new List<NativeParameterModel>();
        reason = null;
        bool foundOptional = false;
        Dictionary<string, string> documentation = ReadParameterDocumentation(method);
        for (int index = startIndex; index < method.Parameters.Length; index++)
        {
            IParameterSymbol parameter = method.Parameters[index];
            if (parameter.IsParams || parameter.RefKind is RefKind.Out or RefKind.In)
            {
                reason = "out, in, and params parameters are not supported on this attribute";
                return false;
            }
            bool isReference = parameter.RefKind == RefKind.Ref;
            if (isReference && !allowReference)
            {
                reason = "ref parameters are not supported on this attribute";
                return false;
            }
            if (!IsIdentifier(parameter.Name))
            {
                reason = $"parameter name '{parameter.Name}' is not valid in Froglet";
                return false;
            }
            if (!TryMapType(
                    parameter.Type,
                    parameter.NullableAnnotation,
                    moduleType,
                    allowVoid: false,
                    out NativeTypeModel? type))
            {
                reason = $"parameter type '{parameter.Type}' is not supported";
                return false;
            }
            if (!allowOptional && parameter.HasExplicitDefaultValue)
            {
                reason = "event parameters cannot be optional";
                return false;
            }
            if (foundOptional && !parameter.HasExplicitDefaultValue)
            {
                reason = "required parameters cannot follow optional parameters";
                return false;
            }
            string? defaultExpression = null;
            if (parameter.HasExplicitDefaultValue && !TryFormatDefault(parameter, out defaultExpression))
            {
                reason = $"default value for '{parameter.Name}' is not supported";
                return false;
            }

            foundOptional |= parameter.HasExplicitDefaultValue;
            parameters.Add(new NativeParameterModel(
                parameter.Name,
                type!,
                parameter.HasExplicitDefaultValue,
                parameter.HasExplicitDefaultValue ? defaultExpression! : string.Empty,
                documentation.TryGetValue(parameter.Name, out string? description) ? description : null,
                isReference));
        }
        return true;
    }

    private static FletInterfaceParameterModel CreateInterfaceParameter(NativeParameterModel parameter) => new(
        parameter.Name,
        parameter.Type.FrogletName,
        parameter.IsOptional,
        parameter.Description,
        parameter.IsReference);

    private static bool IsStaticOrdinaryMethod(IMethodSymbol method) =>
        method.IsStatic && method.MethodKind == MethodKind.Ordinary && !method.IsGenericMethod;

    private static bool HasHandleReceiver(IMethodSymbol method) =>
        IsStaticOrdinaryMethod(method) && method.Parameters.Length > 0 &&
        method.Parameters[0].RefKind == RefKind.None &&
        method.Parameters[0].Type.SpecialType == SpecialType.System_Int64;

    private static bool IsValidPropertySetter(IMethodSymbol setter, IMethodSymbol getter) =>
        IsStaticOrdinaryMethod(setter) && setter.ReturnsVoid && setter.Parameters.Length == 2 &&
        setter.Parameters[0].RefKind == RefKind.None &&
        setter.Parameters[0].Type.SpecialType == SpecialType.System_Int64 &&
        setter.Parameters[1].RefKind == RefKind.None &&
        SymbolEqualityComparer.Default.Equals(setter.Parameters[1].Type, getter.ReturnType) &&
        setter.Parameters[1].NullableAnnotation == getter.ReturnNullableAnnotation;

    private static bool IsValidObjectPropertySetter(IMethodSymbol setter, IMethodSymbol getter) =>
        !setter.IsStatic && setter.MethodKind == MethodKind.Ordinary && !setter.IsGenericMethod &&
        setter.ReturnsVoid && setter.Parameters.Length == 1 &&
        setter.Parameters[0].RefKind == RefKind.None &&
        SymbolEqualityComparer.Default.Equals(setter.Parameters[0].Type, getter.ReturnType) &&
        setter.Parameters[0].NullableAnnotation == getter.ReturnNullableAnnotation;

    private static string WriteModule(NativeModuleModel module)
    {
        StringBuilder output = new();
        output.AppendLine("// <auto-generated />");
        output.AppendLine("#nullable enable");
        if (!module.Type.ContainingNamespace.IsGlobalNamespace)
        {
            output.Append("namespace ").Append(module.Type.ContainingNamespace.ToDisplayString()).AppendLine(";");
            output.AppendLine();
        }

        output.Append(Accessibility(module.Type.DeclaredAccessibility)).Append(" static partial class ")
            .Append(CSharpIdentifier(module.Type.Name)).AppendLine();
        output.AppendLine("{");
        output.AppendLine("    public static global::Froglet.Hosting.IFletModule FrogletModule { get; } =");
        output.AppendLine("        new __FrogletGeneratedNativeModule();");
        output.AppendLine();
        output.AppendLine(
            "    private sealed class __FrogletGeneratedNativeModule : global::Froglet.Hosting.IFletModule");
        output.AppendLine("    {");
        output.AppendLine("        public global::Froglet.Hosting.FletModuleInfo Info { get; } = new(");
        output.Append("            \"").Append(Escape(module.Name)).AppendLine("\",");
        output.Append("            new global::System.Version(\"").Append(Escape(module.Version)).AppendLine("\"),");
        output.Append("            (global::Froglet.Hosting.FletApiVersion)").Append(module.ApiVersion).AppendLine(",");
        output.Append("            \"").Append(Escape(module.InterfaceFileName)).Append('"');
        if (module.Platforms is not null)
            output.Append(",\n            Platforms: \"").Append(Escape(module.Platforms)).Append('"');
        output.AppendLine(");");
        output.AppendLine();
        output.AppendLine("        public void Register(global::Froglet.Hosting.FletModuleBuilder module)");
        output.AppendLine("        {");
        foreach (NativeDeclaredTypeModel type in module.Types)
        {
            if (type.IsObjectBacked)
            {
                output.Append("            module.NativeObjectType<")
                    .Append(type.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                    .Append(">(\"").Append(Escape(type.Name)).Append("\", \"")
                    .Append(Escape(type.Interface.Summary!)).AppendLine("\");");
            }
            else
            {
                output.Append("            module.NativeType(\"").Append(Escape(type.Name)).Append("\", \"")
                    .Append(Escape(type.Interface.Summary!)).AppendLine("\");");
            }
        }
        foreach (NativeFunctionModel function in module.Functions)
            WriteRegistration(output, function);
        foreach (NativeDeclaredTypeModel type in module.Types)
        {
            if (type.Constructor is not null)
            {
                WriteConstructorRegistration(output, type);
            }
            foreach (NativeMemberModel member in type.Members)
            {
                WriteMemberRegistration(output, type, member);
            }
        }
        foreach (NativeEventModel nativeEvent in module.Events)
        {
            WriteEventRegistration(output, nativeEvent);
        }
        output.AppendLine("        }");
        output.AppendLine("    }");

        foreach (NativeFunctionModel function in module.Functions)
        {
            output.AppendLine();
            WriteAdapter(output, module, function);
        }
        foreach (NativeDeclaredTypeModel type in module.Types)
        {
            if (type.Constructor is not null)
            {
                output.AppendLine();
                WriteConstructorAdapter(output, module, type);
            }
            foreach (NativeMemberModel member in type.Members)
            {
                output.AppendLine();
                WriteMemberAdapter(output, module, type, member, writeSetter: false);
                if (member.Setter is not null)
                {
                    output.AppendLine();
                    WriteMemberAdapter(output, module, type, member, writeSetter: true);
                }
            }
        }
        output.AppendLine("}");
        return output.ToString();
    }

    private static string WriteInterfaceCarrier(IReadOnlyList<NativeModuleModel> modules)
    {
        StringBuilder output = new();
        output.AppendLine("// <auto-generated />");
        foreach (NativeModuleModel module in modules.OrderBy(module => module.Name, StringComparer.Ordinal))
        {
            WriteInterfaceMetadata(output, module.InterfaceFileName, WriteInterface(module));
        }
        output.AppendLine("namespace Froglet.Generated.Metadata;");
        output.AppendLine();
        output.AppendLine("internal static class FrogletNativeInterfaceCarrier");
        output.AppendLine("{");
        output.AppendLine("}");
        return output.ToString();
    }

    private static string WriteInterface(NativeModuleModel module)
    {
        FletLibraryInterfaceModel interfaceModel = new(
            module.Name,
            module.Version,
            "V" + module.ApiVersion,
            module.Functions.Select(function => function.Interface).ToArray(),
            module.Events.Select(nativeEvent => nativeEvent.Interface).ToArray(),
            module.Types.Select(type => type.Interface).ToArray());
        return FletLibraryInterfaceRenderer.Render(interfaceModel);
    }

    private static void WriteInterfaceMetadata(
        StringBuilder output,
        string interfaceFileName,
        string interfaceSource)
    {
        output.AppendLine(InterfaceMarkerStart);
        output.Append(InterfaceFileMarker).AppendLine(ToBase64(interfaceFileName));
        string encodedSource = ToBase64(interfaceSource);
        const int chunkLength = 80;
        for (int index = 0; index < encodedSource.Length; index += chunkLength)
        {
            int length = Math.Min(chunkLength, encodedSource.Length - index);
            output.Append(InterfaceContentMarker).AppendLine(encodedSource.Substring(index, length));
        }
        output.AppendLine(InterfaceMarkerEnd);
    }

    private static void WriteRegistration(StringBuilder output, NativeFunctionModel function)
    {
        int minimumArguments = function.Parameters.Count(parameter => !parameter.IsOptional);
        output.AppendLine("            module.NativeFunction(");
        output.Append("                \"").Append(Escape(function.Name)).AppendLine("\",");
        output.Append("                ").Append(minimumArguments).AppendLine(",");
        output.Append("                ").Append(function.Parameters.Count).AppendLine(",");
        output.Append("                __FrogletInvoke").Append(function.Index).AppendLine(",");
        output.Append("                realTimeSafe: ").Append(Boolean(function.RealTimeSafe)).AppendLine(",");
        output.Append("                mayAllocate: ").Append(Boolean(function.MayAllocate)).AppendLine(",");
        output.AppendLine(
            "                functionInterface: new global::Froglet.Hosting.FletNativeFunctionInterface(");
        output.Append("                    \"").Append(Escape(function.Summary)).AppendLine("\",");
        output.Append("                    \"").Append(Escape(function.Interface.ReturnTypeName)).AppendLine("\",");
        output.AppendLine("                    new global::Froglet.Hosting.FletNativeParameterInfo[]");
        output.AppendLine("                    {");
        foreach (FletInterfaceParameterModel parameter in function.Interface.Parameters)
        {
            output.Append("                        new(\"").Append(Escape(parameter.Name)).Append("\", \"")
                .Append(Escape(parameter.TypeName)).Append("\", ")
                .Append(Boolean(parameter.IsOptional)).Append(", ");
            if (parameter.Description is null)
                output.Append("null");
            else
                output.Append('"').Append(Escape(parameter.Description)).Append('"');
            output.Append(", ").Append(Boolean(parameter.IsReference)).AppendLine("),");
        }
        output.AppendLine("                    }));");
    }

    private static void WriteConstructorRegistration(StringBuilder output, NativeDeclaredTypeModel type)
    {
        NativeConstructorModel constructor = type.Constructor!;
        int minimumArguments = constructor.Parameters.Count(parameter => !parameter.IsOptional);
        output.AppendLine("            module.NativeConstructor(");
        output.Append("                \"").Append(Escape(type.Name)).AppendLine("\",");
        output.Append("                ").Append(minimumArguments).AppendLine(",");
        output.Append("                ").Append(constructor.Parameters.Count).AppendLine(",");
        output.Append("                __FrogletConstruct").Append(type.Name).AppendLine(",");
        output.Append("                realTimeSafe: ").Append(Boolean(constructor.Interface.RealTimeSafe))
            .AppendLine(",");
        output.Append("                mayAllocate: ")
            .Append(Boolean(constructor.Interface.MayAllocate))
            .AppendLine(",");
        output.AppendLine(
            "                constructorInterface: new global::Froglet.Hosting.FletNativeFunctionInterface(");
        output.Append("                    \"").Append(Escape(constructor.Interface.Summary)).AppendLine("\",");
        output.Append("                    \"").Append(Escape(type.Name)).AppendLine("\",");
        WriteParameterArray(output, constructor.Interface.Parameters, "                    ");
        output.AppendLine("                ));");
    }

    private static void WriteMemberRegistration(
        StringBuilder output,
        NativeDeclaredTypeModel type,
        NativeMemberModel member)
    {
        int minimumArguments = member.Parameters.Count(parameter => !parameter.IsOptional);
        string registration = member.Interface.Kind == FletInterfaceMemberKind.Property
            ? "NativeProperty"
            : "NativeMethod";
        output.Append("            module.").Append(registration).AppendLine("(");
        output.Append("                \"").Append(Escape(type.Name)).AppendLine("\",");
        output.Append("                \"").Append(Escape(member.Name)).AppendLine("\",");
        if (member.Interface.Kind == FletInterfaceMemberKind.Method)
        {
            output.Append("                ").Append(minimumArguments).AppendLine(",");
            output.Append("                ").Append(member.Parameters.Count).AppendLine(",");
        }
        output.Append("                __FrogletMember").Append(member.Index).AppendLine(",");
        output.Append("                realTimeSafe: ").Append(Boolean(member.Interface.RealTimeSafe)).AppendLine(",");
        output.Append("                mayAllocate: ").Append(Boolean(member.Interface.MayAllocate)).AppendLine(",");
        output.AppendLine("                memberInterface: new global::Froglet.Hosting.FletNativeMemberInterface(");
        output.Append("                    \"").Append(Escape(member.Interface.Summary)).AppendLine("\",");
        output.Append("                    \"").Append(Escape(member.Interface.ReturnTypeName)).AppendLine("\",");
        WriteParameterArray(output, member.Interface.Parameters, "                    ");
        output.Append("                )");
        if (member.Interface.Kind == FletInterfaceMemberKind.Property)
        {
            output.AppendLine(",");
            output.Append("                setter: ");
            output.Append(member.Setter is null ? "null" : "__FrogletMemberSetter" + member.Index).AppendLine(");");
        }
        else
        {
            output.AppendLine(");");
        }
    }

    private static void WriteEventRegistration(StringBuilder output, NativeEventModel nativeEvent)
    {
        output.AppendLine("            module.NativeEvent(");
        output.Append("                \"").Append(Escape(nativeEvent.Name)).AppendLine("\",");
        output.AppendLine("                new global::Froglet.Hosting.FletNativeEventInterface(");
        output.Append("                    \"").Append(Escape(nativeEvent.Interface.Summary)).AppendLine("\",");
        WriteParameterArray(output, nativeEvent.Interface.Parameters, "                    ", trailingComma: true);
        output.Append("                    isRealTime: ").Append(Boolean(nativeEvent.Interface.IsRealTime))
            .AppendLine(",");
        output.Append("                    mayAllocate: ").Append(Boolean(nativeEvent.Interface.MayAllocate))
            .AppendLine(",");
        output.Append("                    emitter: \"").Append(Escape(nativeEvent.Interface.Emitter))
            .AppendLine("\"));");
    }

    private static void WriteParameterArray(
        StringBuilder output,
        IReadOnlyList<FletInterfaceParameterModel> parameters,
        string indentation,
        bool trailingComma = false)
    {
        output.Append(indentation).AppendLine("new global::Froglet.Hosting.FletNativeParameterInfo[]");
        output.Append(indentation).AppendLine("{");
        foreach (FletInterfaceParameterModel parameter in parameters)
        {
            output.Append(indentation).Append("    new(\"").Append(Escape(parameter.Name)).Append("\", \"")
                .Append(Escape(parameter.TypeName)).Append("\", ")
                .Append(Boolean(parameter.IsOptional)).Append(", ");
            output.Append(parameter.Description is null ? "null" : "\"" + Escape(parameter.Description) + "\"");
            output.Append(", ").Append(Boolean(parameter.IsReference)).AppendLine("),");
        }
        output.Append(indentation).AppendLine(trailingComma ? "}," : "}");
    }

    private static void WriteConstructorAdapter(
        StringBuilder output,
        NativeModuleModel module,
        NativeDeclaredTypeModel type)
    {
        NativeConstructorModel constructor = type.Constructor!;
        int minimumArguments = constructor.Parameters.Count(parameter => !parameter.IsOptional);
        output.Append("    private static global::Froglet.Hosting.FletCallResult __FrogletConstruct")
            .Append(type.Name).AppendLine("(");
        WriteAdapterParameters(output);
        output.AppendLine("    {");
        output.AppendLine("        _ = context;");
        WriteArityGuard(output, module.Name + "." + type.Name, minimumArguments, constructor.Parameters.Count, 0);
        string containingType = constructor.Method.ContainingType.ToDisplayString(
            SymbolDisplayFormat.FullyQualifiedFormat);
        string arguments = string.Join(", ", constructor.Parameters.Select((parameter, index) =>
            ReadAdapterArgument(constructor.Parameters, parameter, index, 0)));
        string invocation = constructor.Method.MethodKind == MethodKind.Constructor
            ? "new " + containingType + "(" + arguments + ")"
            : containingType + "." + CSharpIdentifier(constructor.Method.Name) + "(" + arguments + ")";
        if (type.IsObjectBacked)
        {
            output.Append("        ").Append(containingType).Append(" value = ").Append(invocation).AppendLine(";");
            output.AppendLine("        return global::Froglet.Hosting.FletCallResult.Success(");
            output.Append("            context.RegisterNativeObject(\"").Append(Escape(type.Name))
                .AppendLine("\", value));");
        }
        else
        {
            output.Append("        global::System.Int64 handle = ").Append(invocation).AppendLine(";");
            output.AppendLine("        return global::Froglet.Hosting.FletCallResult.Success(");
            output.Append("            global::Froglet.Runtime.FletValue.FromNativeObject(\"")
                .Append(Escape(type.Name)).AppendLine("\", handle));");
        }
        output.AppendLine("    }");
    }

    private static void WriteMemberAdapter(
        StringBuilder output,
        NativeModuleModel module,
        NativeDeclaredTypeModel type,
        NativeMemberModel member,
        bool writeSetter)
    {
        string adapterName = writeSetter ? "__FrogletMemberSetter" : "__FrogletMember";
        output.Append("    private static global::Froglet.Hosting.FletCallResult ").Append(adapterName)
            .Append(member.Index).AppendLine("(");
        WriteAdapterParameters(output);
        output.AppendLine("    {");
        output.AppendLine("        _ = context;");

        string receiverName = "__fletReceiver";
        if (type.IsObjectBacked)
        {
            string receiverType = type.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            output.Append("        ").Append(receiverType).Append(' ').Append(receiverName)
                .Append(" = context.ResolveNativeObject<").Append(receiverType).Append(">(\"")
                .Append(Escape(type.Name)).AppendLine("\", arguments[0]);");
        }

        if (writeSetter)
        {
            WriteArityGuard(output, module.Name + "." + type.Name + "." + member.Name, 1, 1, 1);
            string setterType = member.Setter!.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (type.IsObjectBacked && member.UsesPropertyAccess)
            {
                output.Append("        ").Append(receiverName).Append('.')
                    .Append(CSharpIdentifier(member.Setter.AssociatedSymbol!.Name)).Append(" = ")
                    .Append(ReadValue(member.ReturnType, "arguments[1]")).AppendLine(";");
            }
            else if (type.IsObjectBacked)
            {
                output.Append("        ").Append(receiverName).Append('.')
                    .Append(CSharpIdentifier(member.Setter.Name)).Append('(')
                    .Append(ReadValue(member.ReturnType, "arguments[1]")).AppendLine(");");
            }
            else
            {
                output.Append("        ").Append(setterType).Append('.').Append(CSharpIdentifier(member.Setter.Name))
                    .Append("(arguments[0].AsNativeHandle(), ")
                    .Append(ReadValue(member.ReturnType, "arguments[1]")).AppendLine(");");
            }
            output.AppendLine("        return global::Froglet.Hosting.FletCallResult.Success(");
            output.AppendLine("            global::Froglet.Runtime.FletValue.Null);");
            output.AppendLine("    }");
            return;
        }

        int minimumArguments = member.Parameters.Count(parameter => !parameter.IsOptional);
        WriteArityGuard(
            output,
            module.Name + "." + type.Name + "." + member.Name,
            minimumArguments,
            member.Parameters.Count,
            1);
        WriteReferenceAdapterLocals(output, member.Parameters, argumentOffset: 1);
        string visibleArguments = string.Join(", ", member.Parameters.Select((parameter, index) =>
            ReadAdapterArgument(member.Parameters, parameter, index, 1)));
        string invocation;
        if (type.IsObjectBacked && member.UsesPropertyAccess)
        {
            invocation = receiverName + "." + CSharpIdentifier(member.Method.AssociatedSymbol!.Name);
        }
        else if (type.IsObjectBacked)
        {
            invocation = receiverName + "." + CSharpIdentifier(member.Method.Name) + "(" + visibleArguments + ")";
        }
        else
        {
            invocation = member.Method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) +
                "." + CSharpIdentifier(member.Method.Name) + "(arguments[0].AsNativeHandle()" +
                (member.Parameters.Count == 0 ? string.Empty : ", ") + visibleArguments + ")";
        }
        if (member.ReturnType.IsVoid)
        {
            output.Append("        ").Append(invocation).AppendLine(";");
            WriteReferenceAdapterWriteBacks(output, member.Parameters);
            output.AppendLine("        return global::Froglet.Hosting.FletCallResult.Success(");
            output.AppendLine("            global::Froglet.Runtime.FletValue.Null);");
        }
        else
        {
            output.Append("        ").Append(member.ReturnType.CSharpName).Append(" result = ")
                .Append(invocation).AppendLine(";");
            WriteReferenceAdapterWriteBacks(output, member.Parameters);
            output.AppendLine("        return global::Froglet.Hosting.FletCallResult.Success(");
            output.Append("            ").Append(WriteValue(member.ReturnType, "result")).AppendLine(");");
        }
        output.AppendLine("    }");
    }

    private static void WriteAdapterParameters(StringBuilder output)
    {
        output.AppendLine("        ref global::Froglet.Hosting.FletCallContext context,");
        output.AppendLine("        global::System.ReadOnlySpan<global::Froglet.Runtime.FletValue> arguments)");
    }

    private static void WriteArityGuard(
        StringBuilder output,
        string qualifiedName,
        int minimumArguments,
        int maximumArguments,
        int hiddenArguments)
    {
        output.Append("        if (arguments.Length < ").Append(minimumArguments + hiddenArguments)
            .Append(" || arguments.Length > ").Append(maximumArguments + hiddenArguments).AppendLine(")");
        output.AppendLine("        {");
        output.AppendLine("            return global::Froglet.Hosting.FletCallResult.Failure(");
        output.AppendLine("                \"FLET3002\",");
        output.Append("                \"Native callable '").Append(Escape(qualifiedName)).Append("' expects ")
            .Append(minimumArguments == maximumArguments
                ? minimumArguments.ToString()
                : minimumArguments + " to " + maximumArguments)
            .AppendLine(" argument(s).\");");
        output.AppendLine("        }");
        output.AppendLine();
    }

    private static string ReadAdapterArgument(
        IReadOnlyList<NativeParameterModel> parameters,
        NativeParameterModel parameter,
        int index,
        int offset)
    {
        if (parameter.IsReference)
        {
            return "ref " + ReferenceArrayName(parameters, index) +
                "[__fletReferenceIndex" + index + "]";
        }
        string argument = ReadValue(parameter.Type, $"arguments[{index + offset}]");
        return parameter.IsOptional
            ? $"arguments.Length > {index + offset} ? {argument} : {parameter.DefaultExpression}"
            : argument;
    }

    private static void WriteAdapter(
        StringBuilder output,
        NativeModuleModel module,
        NativeFunctionModel function)
    {
        int minimumArguments = function.Parameters.Count(parameter => !parameter.IsOptional);
        output.Append("    private static global::Froglet.Hosting.FletCallResult __FrogletInvoke")
            .Append(function.Index).AppendLine("(");
        output.AppendLine("        ref global::Froglet.Hosting.FletCallContext context,");
        output.AppendLine("        global::System.ReadOnlySpan<global::Froglet.Runtime.FletValue> arguments)");
        output.AppendLine("    {");
        output.AppendLine("        _ = context;");
        output.Append("        if (arguments.Length < ").Append(minimumArguments)
            .Append(" || arguments.Length > ").Append(function.Parameters.Count).AppendLine(")");
        output.AppendLine("        {");
        output.AppendLine("            return global::Froglet.Hosting.FletCallResult.Failure(");
        output.AppendLine("                \"FLET3002\",");
        output.Append("                \"Native function '").Append(Escape(module.Name)).Append('.')
            .Append(Escape(function.Name)).Append("' expects ").Append(minimumArguments == function.Parameters.Count
                ? minimumArguments.ToString()
                : minimumArguments + " to " + function.Parameters.Count)
            .AppendLine(" argument(s).\");");
        output.AppendLine("        }");
        output.AppendLine();

        WriteReferenceAdapterLocals(output, function.Parameters, argumentOffset: 0);

        string invocation = function.Method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) +
            "." + CSharpIdentifier(function.Method.Name) + "(" +
            string.Join(", ", function.Parameters.Select((parameter, index) =>
                ReadAdapterArgument(function.Parameters, parameter, index, 0))) + ")";
        if (function.ReturnType.IsVoid)
        {
            output.Append("        ").Append(invocation).AppendLine(";");
            WriteReferenceAdapterWriteBacks(output, function.Parameters);
            output.AppendLine("        return global::Froglet.Hosting.FletCallResult.Success(");
            output.AppendLine("            global::Froglet.Runtime.FletValue.Null);");
        }
        else
        {
            output.Append("        ").Append(function.ReturnType.CSharpName).Append(" result = ")
                .Append(invocation).AppendLine(";");
            WriteReferenceAdapterWriteBacks(output, function.Parameters);
            output.AppendLine("        return global::Froglet.Hosting.FletCallResult.Success(");
            output.Append("            ").Append(WriteValue(function.ReturnType, "result")).AppendLine(");");
        }
        output.AppendLine("    }");
    }

    private static void WriteReferenceAdapterLocals(
        StringBuilder output,
        IReadOnlyList<NativeParameterModel> parameters,
        int argumentOffset)
    {
        for (int index = 0; index < parameters.Count; index++)
        {
            NativeParameterModel parameter = parameters[index];
            if (!parameter.IsReference || FirstReferenceOfType(parameters, index) != index)
                continue;
            int count = parameters.Count(candidate =>
                candidate.IsReference && candidate.Type.CSharpName == parameter.Type.CSharpName);
            output.Append("        ").Append(parameter.Type.CSharpName).Append("[] ")
                .Append(ReferenceArrayName(parameters, index)).Append(" = new ")
                .Append(parameter.Type.CSharpName).Append('[').Append(count).AppendLine("];");
        }
        for (int index = 0; index < parameters.Count; index++)
        {
            NativeParameterModel parameter = parameters[index];
            if (!parameter.IsReference)
                continue;
            output.Append("        global::Froglet.Runtime.FletReferenceCell __fletReference")
                .Append(index).Append(" = arguments[").Append(index + argumentOffset)
                .AppendLine("].AsReferenceCell();");
            IReadOnlyList<int> prior = PriorReferencesOfType(parameters, index);
            output.Append("        int __fletReferenceIndex").Append(index).AppendLine(";");
            for (int priorIndex = 0; priorIndex < prior.Count; priorIndex++)
            {
                output.Append(priorIndex == 0 ? "        if (" : "        else if (")
                    .Append("global::System.Object.ReferenceEquals(__fletReference")
                    .Append(index).Append(", __fletReference").Append(prior[priorIndex]).AppendLine("))");
                output.AppendLine("        {");
                output.Append("            __fletReferenceIndex").Append(index)
                    .Append(" = __fletReferenceIndex").Append(prior[priorIndex]).AppendLine(";");
                output.AppendLine("        }");
            }
            output.Append(prior.Count == 0 ? "        " : "        else ").AppendLine("{");
            output.Append("            __fletReferenceIndex").Append(index).Append(" = ")
                .Append(prior.Count).AppendLine(";");
            output.Append("            ").Append(ReferenceArrayName(parameters, index))
                .Append("[__fletReferenceIndex").Append(index).Append("] = ")
                .Append(ReadValue(parameter.Type, "__fletReference" + index + ".Value"))
                .AppendLine(";");
            output.AppendLine("        }");
        }
    }

    private static void WriteReferenceAdapterWriteBacks(
        StringBuilder output,
        IReadOnlyList<NativeParameterModel> parameters)
    {
        for (int index = 0; index < parameters.Count; index++)
        {
            NativeParameterModel parameter = parameters[index];
            if (!parameter.IsReference)
                continue;
            IReadOnlyList<int> prior = PriorReferencesOfType(parameters, index);
            if (prior.Count > 0)
            {
                output.Append("        if (");
                for (int priorIndex = 0; priorIndex < prior.Count; priorIndex++)
                {
                    if (priorIndex > 0)
                        output.Append(" && ");
                    output.Append("!global::System.Object.ReferenceEquals(__fletReference")
                        .Append(index).Append(", __fletReference").Append(prior[priorIndex]).Append(')');
                }
                output.AppendLine(")");
                output.AppendLine("        {");
            }
            output.Append(prior.Count == 0 ? "        " : "            ")
                .Append("__fletReference").Append(index).Append(".Value = ")
                .Append(WriteValue(
                    parameter.Type,
                    ReferenceArrayName(parameters, index) + "[__fletReferenceIndex" + index + "]"))
                .AppendLine(";");
            if (prior.Count > 0)
                output.AppendLine("        }");
        }
    }

    private static int FirstReferenceOfType(IReadOnlyList<NativeParameterModel> parameters, int index)
    {
        string csharpName = parameters[index].Type.CSharpName;
        for (int candidate = 0; candidate <= index; candidate++)
        {
            if (parameters[candidate].IsReference && parameters[candidate].Type.CSharpName == csharpName)
                return candidate;
        }
        throw new InvalidOperationException("Reference parameter group is empty.");
    }

    private static string ReferenceArrayName(IReadOnlyList<NativeParameterModel> parameters, int index) =>
        "__fletReferenceValues" + FirstReferenceOfType(parameters, index);

    private static IReadOnlyList<int> PriorReferencesOfType(
        IReadOnlyList<NativeParameterModel> parameters,
        int index)
    {
        List<int> result = new();
        string csharpName = parameters[index].Type.CSharpName;
        for (int candidate = 0; candidate < index; candidate++)
        {
            if (parameters[candidate].IsReference && parameters[candidate].Type.CSharpName == csharpName)
                result.Add(candidate);
        }
        return result;
    }

    private static string ReadValue(NativeTypeModel type, string value)
    {
        if (type.IsNullable)
        {
            NativeTypeModel underlying = type.Underlying!;
            return $"{value}.Kind == global::Froglet.Runtime.FletValueKind.Null ? " +
                $"({type.CSharpName})null : {ReadValue(underlying, value)}";
        }

        return type.Kind switch
        {
            NativeTypeKind.Object =>
                "context.ResolveNativeObject<" + type.CSharpName + ">(\"" +
                Escape(type.FrogletName) + "\", " + value + ")",
            NativeTypeKind.Bool => value + ".AsBoolean()",
            NativeTypeKind.String => value + ".AsString()",
            NativeTypeKind.Float64 => value + ".AsFloat()",
            NativeTypeKind.Float32 => "checked((global::System.Single)" + value + ".AsFloat())",
            NativeTypeKind.Int64 => value + ".AsInteger()",
            NativeTypeKind.UInt64 => "checked((global::System.UInt64)" + value + ".AsInteger())",
            _ => "checked((" + type.CSharpName + ")" + value + ".AsInteger())"
        };
    }

    private static string WriteValue(NativeTypeModel type, string value)
    {
        if (type.IsNullable)
        {
            NativeTypeModel underlying = type.Underlying!;
            string hasValue = underlying.Kind is NativeTypeKind.String or NativeTypeKind.Object
                ? value + " is not null"
                : value + ".HasValue";
            string innerValue = underlying.Kind is NativeTypeKind.String or NativeTypeKind.Object
                ? value
                : value + ".Value";
            return hasValue + " ? " + WriteValue(underlying, innerValue) +
                " : global::Froglet.Runtime.FletValue.Null";
        }

        return type.Kind switch
        {
            NativeTypeKind.Object =>
                "context.RegisterNativeObject(\"" + Escape(type.FrogletName) + "\", " + value + ")",
            NativeTypeKind.Bool => "global::Froglet.Runtime.FletValue.FromBoolean(" + value + ")",
            NativeTypeKind.String => "global::Froglet.Runtime.FletValue.FromString(" + value + ")",
            NativeTypeKind.Float32 or NativeTypeKind.Float64 =>
                "global::Froglet.Runtime.FletValue.FromFloat(" + value + ")",
            NativeTypeKind.UInt64 =>
                "global::Froglet.Runtime.FletValue.FromInteger(checked((global::System.Int64)" + value + "))",
            _ => "global::Froglet.Runtime.FletValue.FromInteger(" + value + ")"
        };
    }

    private static bool TryMapType(
        ITypeSymbol symbol,
        NullableAnnotation nullableAnnotation,
        INamedTypeSymbol moduleType,
        bool allowVoid,
        out NativeTypeModel? type)
    {
        if (allowVoid && symbol.SpecialType == SpecialType.System_Void)
        {
            type = new NativeTypeModel(NativeTypeKind.Void, "Void", "void", false, null);
            return true;
        }
        if (symbol is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            ITypeSymbol argument = named.TypeArguments[0];
            if (!TryMapType(
                    argument,
                    NullableAnnotation.NotAnnotated,
                    moduleType,
                    allowVoid: false,
                    out NativeTypeModel? underlying))
            {
                type = null;
                return false;
            }
            type = new NativeTypeModel(
                underlying!.Kind,
                underlying.FrogletName + "?",
                underlying.CSharpName + "?",
                true,
                underlying);
            return true;
        }

        if (symbol is INamedTypeSymbol objectType &&
            TryGetRegisteredObjectType(objectType, moduleType, out string? objectTypeName))
        {
            NativeTypeModel objectModel = new(
                NativeTypeKind.Object,
                objectTypeName!,
                objectType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                false,
                null);
            if (nullableAnnotation == NullableAnnotation.Annotated)
            {
                type = new NativeTypeModel(
                    NativeTypeKind.Object,
                    objectTypeName + "?",
                    objectModel.CSharpName + "?",
                    true,
                    objectModel);
                return true;
            }
            type = objectModel;
            return true;
        }

        NativeTypeKind kind;
        string frogletName;
        string csharpName;
        switch (symbol.SpecialType)
        {
            case SpecialType.System_Boolean:
                kind = NativeTypeKind.Bool; frogletName = "Bool"; csharpName = "global::System.Boolean"; break;
            case SpecialType.System_SByte:
                kind = NativeTypeKind.Int8; frogletName = "Int8"; csharpName = "global::System.SByte"; break;
            case SpecialType.System_Byte:
                kind = NativeTypeKind.UInt8; frogletName = "UInt8"; csharpName = "global::System.Byte"; break;
            case SpecialType.System_Int16:
                kind = NativeTypeKind.Int16; frogletName = "Int16"; csharpName = "global::System.Int16"; break;
            case SpecialType.System_UInt16:
                kind = NativeTypeKind.UInt16; frogletName = "UInt16"; csharpName = "global::System.UInt16"; break;
            case SpecialType.System_Int32:
                kind = NativeTypeKind.Int32; frogletName = "Int32"; csharpName = "global::System.Int32"; break;
            case SpecialType.System_UInt32:
                kind = NativeTypeKind.UInt32; frogletName = "UInt32"; csharpName = "global::System.UInt32"; break;
            case SpecialType.System_Int64:
                kind = NativeTypeKind.Int64; frogletName = "Int64"; csharpName = "global::System.Int64"; break;
            case SpecialType.System_UInt64:
                kind = NativeTypeKind.UInt64; frogletName = "UInt64"; csharpName = "global::System.UInt64"; break;
            case SpecialType.System_Single:
                kind = NativeTypeKind.Float32; frogletName = "Float32"; csharpName = "global::System.Single"; break;
            case SpecialType.System_Double:
                kind = NativeTypeKind.Float64; frogletName = "Float64"; csharpName = "global::System.Double"; break;
            case SpecialType.System_String:
                kind = NativeTypeKind.String; frogletName = "String"; csharpName = "global::System.String"; break;
            default:
                type = null;
                return false;
        }

        NativeTypeModel baseType = new(kind, frogletName, csharpName, false, null);
        if (symbol.IsReferenceType && nullableAnnotation == NullableAnnotation.Annotated)
        {
            type = new NativeTypeModel(kind, frogletName + "?", csharpName + "?", true, baseType);
            return true;
        }
        type = baseType;
        return true;
    }

    private static bool TryGetRegisteredObjectType(
        INamedTypeSymbol type,
        INamedTypeSymbol moduleType,
        out string? frogletName)
    {
        frogletName = null;
        if (type.IsStatic || type.Arity != 0 || type.TypeKind != TypeKind.Class ||
            !SymbolEqualityComparer.Default.Equals(type.ContainingType, moduleType))
        {
            return false;
        }
        AttributeData? attribute = FindAttribute(type, TypeAttributeName);
        string? name = attribute is null ? null : GetConstructorString(attribute, 0);
        if (string.IsNullOrWhiteSpace(name) || !IsIdentifier(name!))
            return false;
        frogletName = name;
        return true;
    }

    private static bool TryFormatDefault(IParameterSymbol parameter, out string? expression)
    {
        object? value = parameter.ExplicitDefaultValue;
        if (value is null)
        {
            expression = "null";
            return parameter.NullableAnnotation == NullableAnnotation.Annotated ||
                parameter.Type is INamedTypeSymbol named &&
                named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        }
        expression = value switch
        {
            bool boolValue => Boolean(boolValue),
            string stringValue => "\"" + Escape(stringValue) + "\"",
            char charValue => "'" + (charValue == '\'' ? "\\'" : charValue.ToString()) + "'",
            float floatValue when float.IsNaN(floatValue) => "global::System.Single.NaN",
            float floatValue when float.IsPositiveInfinity(floatValue) => "global::System.Single.PositiveInfinity",
            float floatValue when float.IsNegativeInfinity(floatValue) => "global::System.Single.NegativeInfinity",
            float floatValue => floatValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "F",
            double doubleValue when double.IsNaN(doubleValue) => "global::System.Double.NaN",
            double doubleValue when double.IsPositiveInfinity(doubleValue) => "global::System.Double.PositiveInfinity",
            double doubleValue when double.IsNegativeInfinity(doubleValue) => "global::System.Double.NegativeInfinity",
            double doubleValue => doubleValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "D",
            sbyte or byte or short or ushort or int =>
                Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
            uint uintValue => uintValue.ToString(System.Globalization.CultureInfo.InvariantCulture) + "U",
            long longValue => longValue.ToString(System.Globalization.CultureInfo.InvariantCulture) + "L",
            ulong ulongValue => ulongValue.ToString(System.Globalization.CultureInfo.InvariantCulture) + "UL",
            _ => null
        };
        return expression is not null;
    }

    private static bool IsPartial(INamedTypeSymbol type) => type.DeclaringSyntaxReferences
        .Select(reference => reference.GetSyntax())
        .OfType<ClassDeclarationSyntax>()
        .Any(declaration => declaration.Modifiers.Any(SyntaxKind.PartialKeyword));

    private static AttributeData? FindAttribute(ISymbol symbol, string metadataName) => symbol.GetAttributes()
        .FirstOrDefault(attribute => string.Equals(
            attribute.AttributeClass?.ToDisplayString(), metadataName, StringComparison.Ordinal));

    private static string? GetConstructorString(AttributeData attribute, int index) =>
        attribute.ConstructorArguments.Length > index
            ? attribute.ConstructorArguments[index].Value as string
            : null;

    private static string? GetNamedString(AttributeData attribute, string name) => attribute.NamedArguments
        .FirstOrDefault(pair => pair.Key == name).Value.Value as string;

    private static int? GetNamedInt(AttributeData attribute, string name)
    {
        TypedConstant value = attribute.NamedArguments.FirstOrDefault(pair => pair.Key == name).Value;
        return value.Value is int number ? number : null;
    }

    private static bool GetNamedBool(AttributeData attribute, string name, bool defaultValue = false)
    {
        TypedConstant value = attribute.NamedArguments.FirstOrDefault(pair => pair.Key == name).Value;
        return value.Value is bool boolean ? boolean : defaultValue;
    }

    private static string? ReadSummary(IMethodSymbol method)
    {
        XElement? member = ReadDocumentation(method);
        return NormalizeDocumentation(member?.Element("summary")?.Value);
    }

    private static string? ReadSummary(IPropertySymbol property)
    {
        string? xml = property.GetDocumentationCommentXml();
        if (string.IsNullOrWhiteSpace(xml))
            return null;
        try
        {
            return NormalizeDocumentation(XElement.Parse(xml!).Element("summary")?.Value);
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadTypeSummary(INamedTypeSymbol type)
    {
        string? xml = type.GetDocumentationCommentXml();
        if (!string.IsNullOrWhiteSpace(xml))
        {
            try
            {
                return NormalizeDocumentation(XElement.Parse(xml!).Element("summary")?.Value);
            }
            catch
            {
                // Fall back to source trivia when XML documentation output is disabled.
            }
        }

        TypeDeclarationSyntax? declaration = type.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax())
            .OfType<TypeDeclarationSyntax>()
            .FirstOrDefault();
        if (declaration is null)
        {
            return null;
        }
        StringBuilder documentation = new("<member>");
        foreach (string line in declaration.GetLeadingTrivia().ToFullString()
                     .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
        {
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("///", StringComparison.Ordinal))
            {
                documentation.AppendLine(trimmed.Substring(3));
            }
        }
        documentation.Append("</member>");
        try
        {
            return NormalizeDocumentation(XElement.Parse(documentation.ToString()).Element("summary")?.Value);
        }
        catch
        {
            return null;
        }
    }

    private static Dictionary<string, string> ReadParameterDocumentation(IMethodSymbol method)
    {
        XElement? member = ReadDocumentation(method);
        if (member is null)
            return new Dictionary<string, string>(StringComparer.Ordinal);
        return member.Elements("param")
            .Where(element => element.Attribute("name") is not null)
            .ToDictionary(
                element => element.Attribute("name")!.Value,
                element => NormalizeDocumentation(element.Value) ?? string.Empty,
                StringComparer.Ordinal);
    }

    private static XElement? ReadDocumentation(IMethodSymbol method)
    {
        string? xml = method.GetDocumentationCommentXml();
        if (!string.IsNullOrWhiteSpace(xml))
        {
            try
            {
                return XElement.Parse(xml!);
            }
            catch
            {
                // Fall back to source trivia when XML documentation output is disabled.
            }
        }

        MethodDeclarationSyntax? declaration = method.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax())
            .OfType<MethodDeclarationSyntax>()
            .FirstOrDefault();
        if (declaration is null)
            return null;
        StringBuilder documentation = new("<member>");
        foreach (string line in declaration.GetLeadingTrivia().ToFullString()
                     .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
        {
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("///", StringComparison.Ordinal))
                documentation.AppendLine(trimmed.Substring(3));
        }
        documentation.Append("</member>");
        try
        {
            return XElement.Parse(documentation.ToString());
        }
        catch
        {
            return null;
        }
    }

    private static string? NormalizeDocumentation(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return string.Join(" ", value!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static void ReportInvalidModuleMetadata(
        SourceProductionContext context,
        INamedTypeSymbol type,
        string reason) => context.ReportDiagnostic(Diagnostic.Create(
            InvalidModuleMetadata,
            type.Locations.FirstOrDefault(),
            type.ToDisplayString(),
            reason));

    private static NativeFunctionModel? ReportInvalidFunction(
        SourceProductionContext context,
        IMethodSymbol method,
        string reason)
    {
        context.ReportDiagnostic(Diagnostic.Create(
            InvalidFunction,
            method.Locations.FirstOrDefault(),
            method.ToDisplayString(),
            reason));
        return null;
    }

    private static void ReportInvalidType(
        SourceProductionContext context,
        INamedTypeSymbol type,
        string reason) => context.ReportDiagnostic(Diagnostic.Create(
        InvalidType,
        type.Locations.FirstOrDefault(),
        type.ToDisplayString(),
        reason));

    private static NativeConstructorModel? ReportInvalidConstructor(
        SourceProductionContext context,
        IMethodSymbol method,
        string reason)
    {
        context.ReportDiagnostic(Diagnostic.Create(
            InvalidConstructor,
            method.Locations.FirstOrDefault(),
            method.ToDisplayString(),
            reason));
        return null;
    }

    private static NativeConstructorModel? ReportContradictoryConstructorPolicy(
        SourceProductionContext context,
        IMethodSymbol method,
        string reason)
    {
        context.ReportDiagnostic(Diagnostic.Create(
            ContradictoryPolicy,
            method.Locations.FirstOrDefault(),
            method.ToDisplayString(),
            reason));
        return null;
    }

    private static NativeMemberModel? ReportInvalidMember(
        SourceProductionContext context,
        ISymbol method,
        string reason)
    {
        context.ReportDiagnostic(Diagnostic.Create(
            InvalidMember,
            method.Locations.FirstOrDefault(),
            method.ToDisplayString(),
            reason));
        return null;
    }

    private static NativeEventModel? ReportInvalidEvent(
        SourceProductionContext context,
        IMethodSymbol method,
        string reason)
    {
        context.ReportDiagnostic(Diagnostic.Create(
            InvalidEvent,
            method.Locations.FirstOrDefault(),
            method.ToDisplayString(),
            reason));
        return null;
    }

    private static string Accessibility(Accessibility accessibility) => accessibility switch
    {
        Microsoft.CodeAnalysis.Accessibility.Public => "public",
        _ => "internal"
    };

    private static string LowerFirst(string value) => value.Length == 0
        ? value
        : char.ToLowerInvariant(value[0]) + value.Substring(1);

    private static bool IsQualifiedName(string value) =>
        value.Split('.').All(IsIdentifier);

    // FROGLET_SPEC.md §15.4.1; the generator targets netstandard2.0 and does not reference Froglet itself.
    private static readonly string[] PlatformNames =
        { "windows", "macos", "linux", "android", "ios", "web", "desktop", "mobile", "apple", "unix", "native" };

    private static bool ArePlatformNames(string value)
    {
        string[] names = value.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        return names.Length > 0 && names.All(name => Array.IndexOf(PlatformNames, name) >= 0);
    }

    private static bool IsInterfaceFileName(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) &&
            string.Equals(value, System.IO.Path.GetFileName(value), StringComparison.Ordinal) &&
            string.Equals(
                System.IO.Path.GetExtension(value),
                ".fleti",
                StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsIdentifier(string value)
    {
        if (string.IsNullOrEmpty(value) || FrogletKeywords.Contains(value) ||
            !(char.IsLetter(value[0]) || value[0] == '_'))
            return false;
        return value.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_');
    }

    private static string CSharpIdentifier(string value) => SyntaxFacts.GetKeywordKind(value) != SyntaxKind.None
        ? "@" + value
        : value;

    private static string SanitizeHintName(string value) => string.Concat(value.Select(character =>
        char.IsLetterOrDigit(character) ? character : '_'));

    private static string Escape(string value) => value
        .Replace("\\", "\\\\")
        .Replace("\"", "\\\"")
        .Replace("\r", "\\r")
        .Replace("\n", "\\n");

    private static string Boolean(bool value) => value ? "true" : "false";

    private static string NormalizeLineEndings(string value) => value
        .Replace("\r\n", "\n")
        .Replace('\r', '\n');

    private static string ToBase64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private sealed class NativeModuleCandidate
    {
        public NativeModuleCandidate(INamedTypeSymbol type, AttributeData attribute)
        {
            Type = type;
            Attribute = attribute;
        }

        public INamedTypeSymbol Type { get; }

        public AttributeData Attribute { get; }
    }

    private sealed class NativeModuleModel
    {
        public NativeModuleModel(
            INamedTypeSymbol type,
            string name,
            string version,
            int apiVersion,
            string interfaceFileName,
            IReadOnlyList<NativeFunctionModel> functions,
            IReadOnlyList<NativeDeclaredTypeModel> types,
            IReadOnlyList<NativeEventModel> events)
        {
            Type = type;
            Name = name;
            Version = version;
            ApiVersion = apiVersion;
            InterfaceFileName = interfaceFileName;
            Functions = functions;
            Types = types;
            Events = events;
        }

        public INamedTypeSymbol Type { get; }
        public string Name { get; }
        public string Version { get; }
        public int ApiVersion { get; }
        public string InterfaceFileName { get; }
        public IReadOnlyList<NativeFunctionModel> Functions { get; }
        public IReadOnlyList<NativeDeclaredTypeModel> Types { get; }
        public IReadOnlyList<NativeEventModel> Events { get; }

        /// <summary>Where the module exists (<c>[FletModule(Platforms = …)]</c>), or null for everywhere.</summary>
        public string? Platforms { get; set; }
    }

    private sealed class NativeDeclaredTypeModel
    {
        public NativeDeclaredTypeModel(
            INamedTypeSymbol type,
            FletInterfaceTypeModel interfaceModel,
            NativeConstructorModel? constructor,
            IReadOnlyList<NativeMemberModel> members,
            bool isObjectBacked)
        {
            Type = type;
            Interface = interfaceModel;
            Constructor = constructor;
            Members = members;
            IsObjectBacked = isObjectBacked;
        }

        public INamedTypeSymbol Type { get; }
        public FletInterfaceTypeModel Interface { get; }
        public string Name => Interface.Name;
        public NativeConstructorModel? Constructor { get; }
        public IReadOnlyList<NativeMemberModel> Members { get; }
        public bool IsObjectBacked { get; }
    }

    private sealed class NativeConstructorModel
    {
        public NativeConstructorModel(
            IMethodSymbol method,
            FletInterfaceConstructorModel interfaceModel,
            IReadOnlyList<NativeParameterModel> parameters)
        {
            Method = method;
            Interface = interfaceModel;
            Parameters = parameters;
        }

        public IMethodSymbol Method { get; }
        public FletInterfaceConstructorModel Interface { get; }
        public IReadOnlyList<NativeParameterModel> Parameters { get; }
    }

    private sealed class NativeMemberModel
    {
        public NativeMemberModel(
            IMethodSymbol method,
            IMethodSymbol? setter,
            FletInterfaceMemberModel interfaceModel,
            NativeTypeModel returnType,
            IReadOnlyList<NativeParameterModel> parameters,
            int index,
            bool usesPropertyAccess = false)
        {
            Method = method;
            Setter = setter;
            Interface = interfaceModel;
            ReturnType = returnType;
            Parameters = parameters;
            Index = index;
            UsesPropertyAccess = usesPropertyAccess;
        }

        public IMethodSymbol Method { get; }
        public IMethodSymbol? Setter { get; }
        public FletInterfaceMemberModel Interface { get; }
        public string Name => Interface.Name;
        public NativeTypeModel ReturnType { get; }
        public IReadOnlyList<NativeParameterModel> Parameters { get; }
        public int Index { get; }
        public bool UsesPropertyAccess { get; }
    }

    private sealed class NativeEventModel
    {
        public NativeEventModel(IMethodSymbol method, FletInterfaceEventModel interfaceModel)
        {
            Method = method;
            Interface = interfaceModel;
        }

        public IMethodSymbol Method { get; }
        public FletInterfaceEventModel Interface { get; }
        public string Name => Interface.Name;
    }

    private sealed class NativeFunctionModel
    {
        public NativeFunctionModel(
            IMethodSymbol method,
            FletInterfaceFunctionModel interfaceModel,
            NativeTypeModel returnType,
            IReadOnlyList<NativeParameterModel> parameters,
            int index)
        {
            Method = method;
            Interface = interfaceModel;
            ReturnType = returnType;
            Parameters = parameters;
            Index = index;
        }

        public IMethodSymbol Method { get; }
        public FletInterfaceFunctionModel Interface { get; }
        public string Name => Interface.Name;
        public string Summary => Interface.Summary;
        public bool RealTimeSafe => Interface.RealTimeSafe;
        public bool MayAllocate => Interface.MayAllocate;
        public NativeTypeModel ReturnType { get; }
        public IReadOnlyList<NativeParameterModel> Parameters { get; }
        public int Index { get; }
    }

    private sealed class NativeParameterModel
    {
        public NativeParameterModel(
            string name,
            NativeTypeModel type,
            bool isOptional,
            string defaultExpression,
            string? description,
            bool isReference)
        {
            Name = name;
            Type = type;
            IsOptional = isOptional;
            DefaultExpression = defaultExpression;
            Description = description;
            IsReference = isReference;
        }

        public string Name { get; }
        public NativeTypeModel Type { get; }
        public bool IsOptional { get; }
        public string DefaultExpression { get; }
        public string? Description { get; }
        public bool IsReference { get; }
    }

    private sealed class NativeTypeModel
    {
        public NativeTypeModel(
            NativeTypeKind kind,
            string frogletName,
            string csharpName,
            bool isNullable,
            NativeTypeModel? underlying)
        {
            Kind = kind;
            FrogletName = frogletName;
            CSharpName = csharpName;
            IsNullable = isNullable;
            Underlying = underlying;
        }

        public NativeTypeKind Kind { get; }
        public string FrogletName { get; }
        public string CSharpName { get; }
        public bool IsNullable { get; }
        public NativeTypeModel? Underlying { get; }
        public bool IsVoid => Kind == NativeTypeKind.Void;
    }

    private enum NativeTypeKind
    {
        Void,
        Bool,
        Int8,
        UInt8,
        Int16,
        UInt16,
        Int32,
        UInt32,
        Int64,
        UInt64,
        Float32,
        Float64,
        String,
        Object
    }
}
