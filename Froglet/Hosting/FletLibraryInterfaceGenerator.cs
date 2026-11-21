using System.Text;

using Froglet.InterfaceModel;
using Froglet.Runtime;

namespace Froglet.Hosting;

/// <summary>Generates navigable .fleti declarations from registered native module metadata.</summary>
public static class FletLibraryInterfaceGenerator
{
    public static string Generate(FletHost host, string moduleName) =>
        FletLibraryInterfaceRenderer.Render(CreateModel(host, moduleName));

    /// <summary>Creates the canonical serializable interface model for one registered native module.</summary>
    public static FletLibraryInterfaceModel CreateModel(FletHost host, string moduleName)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        if (!host.TryGetModuleInfo(moduleName, out FletModuleInfo? moduleInfo) || moduleInfo is null)
        {
            throw new ArgumentException($"Native module '{moduleName}' is not registered.", nameof(moduleName));
        }

        FletInterfaceFunctionModel[] functions = host.GetFunctionsForModule(moduleName)
            .Where(function => !function.IsConstructor)
            .Select(CreateFunctionModel)
            .ToArray();
        FletInterfaceEventModel[] events = host.GetEventsForModule(moduleName)
            .Select(CreateEventModel)
            .ToArray();
        IReadOnlyList<NativeFunctionDescriptor> registeredFunctions = host.GetFunctionsForModule(moduleName);
        IReadOnlyList<NativeMemberDescriptor> registeredMembers = host.GetMembersForModule(moduleName);
        FletInterfaceTypeModel[] types = host.GetTypesForModule(moduleName)
            .Select(type => new FletInterfaceTypeModel(
                type.Name,
                registeredMembers
                    .Where(member => string.Equals(member.TypeName, type.Name, StringComparison.Ordinal))
                    .Select(CreateMemberModel)
                    .ToArray(),
                type.Summary,
                registeredFunctions
                    .Where(function => string.Equals(
                        function.DeclaringTypeName,
                        type.Name,
                        StringComparison.Ordinal))
                    .Select(CreateConstructorModel)
                    .ToArray()))
            .ToArray();

        return new FletLibraryInterfaceModel(
            moduleInfo.Name,
            moduleInfo.Version.ToString(),
            moduleInfo.ApiVersion.ToString(),
            functions,
            events,
            types);
    }

    public static void WriteFile(FletHost host, string moduleName, string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string? directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }
        File.WriteAllText(
            filePath,
            Generate(host, moduleName),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static FletInterfaceFunctionModel CreateFunctionModel(NativeFunctionDescriptor function)
    {
        FletNativeFunctionInterface? functionInterface = function.Interface;
        return new FletInterfaceFunctionModel(
            function.Name,
            function.Summary ?? "No documentation provided.",
            function.ReturnTypeName ?? FletTypeFacts.Any,
            functionInterface is null
                ? CreateFallbackParameters(function.MinimumArguments, function.MaximumArguments)
                : function.Parameters.Select(CreateParameterModel).ToArray(),
            functionInterface?.IsVariadic ?? function.MaximumArguments == int.MaxValue,
            function.RealTimeSafe,
            function.MayAllocate,
            functionInterface?.TypeParameters);
    }

    private static FletInterfaceEventModel CreateEventModel(NativeEventDescriptor nativeEvent) => new(
        nativeEvent.Name,
        nativeEvent.Summary,
        nativeEvent.Parameters.Select(CreateParameterModel).ToArray(),
        nativeEvent.IsRealTime,
        nativeEvent.MayAllocate,
        nativeEvent.Emitter);

    private static FletInterfaceConstructorModel CreateConstructorModel(NativeFunctionDescriptor constructor)
    {
        FletNativeFunctionInterface? constructorInterface = constructor.Interface;
        return new FletInterfaceConstructorModel(
            constructor.Summary ?? "No documentation provided.",
            constructorInterface is null
                ? CreateFallbackParameters(constructor.MinimumArguments, constructor.MaximumArguments)
                : constructor.Parameters.Select(CreateParameterModel).ToArray(),
            constructor.RealTimeSafe,
            constructor.MayAllocate);
    }

    private static FletInterfaceMemberModel CreateMemberModel(NativeMemberDescriptor member)
    {
        FletNativeMemberInterface? memberInterface = member.Interface;
        return new FletInterfaceMemberModel(
            member.Name,
            member.Summary ?? "No documentation provided.",
            member.ReturnTypeName ?? FletTypeFacts.Any,
            member.Kind == NativeMemberKind.Property
                ? FletInterfaceMemberKind.Property
                : FletInterfaceMemberKind.Method,
            memberInterface is null
                ? CreateFallbackParameters(member.MinimumArguments, member.MaximumArguments)
                : member.Parameters.Select(CreateParameterModel).ToArray(),
            memberInterface?.IsVariadic ?? member.MaximumArguments == int.MaxValue,
            member.RealTimeSafe,
            member.MayAllocate,
            member.IsWritable);
    }

    private static FletInterfaceParameterModel CreateParameterModel(FletNativeParameterInfo parameter) => new(
        parameter.Name,
        parameter.TypeName,
        parameter.IsOptional,
        parameter.Description,
        parameter.IsReference);

    private static FletInterfaceParameterModel[] CreateFallbackParameters(
        int minimumArguments,
        int maximumArguments)
    {
        List<FletInterfaceParameterModel> parameters = [];
        int finiteMaximum = maximumArguments == int.MaxValue ? minimumArguments : maximumArguments;
        for (int index = 0; index < finiteMaximum; index++)
        {
            parameters.Add(new FletInterfaceParameterModel(
                $"argument{index + 1}",
                FletTypeFacts.Any,
                index >= minimumArguments));
        }
        if (maximumArguments == int.MaxValue)
        {
            parameters.Add(new FletInterfaceParameterModel("arguments", FletTypeFacts.Any, isOptional: true));
        }
        return parameters.ToArray();
    }
}
