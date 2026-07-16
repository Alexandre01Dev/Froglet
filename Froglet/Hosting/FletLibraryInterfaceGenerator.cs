using System.Text;
using Froglet.Runtime;

namespace Froglet.Hosting;

/// <summary>Generates navigable .fleti declarations from registered native module metadata.</summary>
public static class FletLibraryInterfaceGenerator
{
    public static string Generate(FletHost host, string moduleName)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        if (!host.TryGetModuleInfo(moduleName, out FletModuleInfo? moduleInfo) || moduleInfo is null)
        {
            throw new ArgumentException($"Native module '{moduleName}' is not registered.", nameof(moduleName));
        }

        StringBuilder builder = new();
        builder.AppendLine($"module {moduleInfo.Name};");
        builder.AppendLine();
        builder.AppendLine($"/// Library version: {moduleInfo.Version}");
        builder.AppendLine($"/// Froglet API: {moduleInfo.ApiVersion}");

        IReadOnlyList<NativeFunctionDescriptor> functions = host.GetFunctionsForModule(moduleName)
            .OrderBy(function => function.Name, StringComparer.Ordinal)
            .ToArray();
        foreach (NativeFunctionDescriptor function in functions)
        {
            builder.AppendLine();
            AppendDocumentation(builder, function.Summary, function.Parameters, function.RealTimeSafe,
                function.MayAllocate);
            builder.AppendLine($"native fun {GetFunctionSignature(function)};");
        }

        foreach (NativeEventDescriptor nativeEvent in host.GetEventsForModule(moduleName))
        {
            builder.AppendLine();
            AppendEventDocumentation(builder, nativeEvent);
            builder.AppendLine($"native event {nativeEvent.Signature};");
        }

        IEnumerable<IGrouping<string, NativeMemberDescriptor>> memberGroups = host.GetMembersForModule(moduleName)
            .GroupBy(member => member.TypeName, StringComparer.Ordinal);
        foreach (IGrouping<string, NativeMemberDescriptor> group in memberGroups)
        {
            builder.AppendLine();
            builder.AppendLine($"native type {group.Key} {{");
            foreach (NativeMemberDescriptor member in group)
            {
                builder.AppendLine();
                AppendDocumentation(builder, member.Summary, member.Parameters, member.RealTimeSafe,
                    member.MayAllocate, "    ");
                if (member.Kind == NativeMemberKind.Property)
                    builder.Append("    /// Writable: ").AppendLine(member.IsWritable ? "yes." : "no.");
                string declaration = member.Kind == NativeMemberKind.Property
                    ? $"native property {GetMemberSignature(member)};"
                    : $"native fun {GetMemberSignature(member)};";
                builder.Append("    ").AppendLine(declaration);
            }
            builder.AppendLine("}");
        }

        return builder.ToString().ReplaceLineEndings("\n");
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

    private static void AppendDocumentation(
        StringBuilder builder,
        string? summary,
        IReadOnlyList<FletNativeParameterInfo> parameters,
        bool realTimeSafe,
        bool mayAllocate,
        string indentation = "")
    {
        foreach (string line in (summary ?? "No documentation provided.").ReplaceLineEndings("\n").Split('\n'))
        {
            builder.Append(indentation).Append("/// ").AppendLine(line);
        }
        foreach (FletNativeParameterInfo parameter in parameters)
        {
            if (!string.IsNullOrWhiteSpace(parameter.Description))
            {
                builder.Append(indentation)
                    .Append("/// @param ")
                    .Append(parameter.Name)
                    .Append(' ')
                    .AppendLine(parameter.Description);
            }
        }
        builder.Append(indentation)
            .Append("/// Real-time: ")
            .Append(realTimeSafe ? "safe" : "unsafe")
            .Append(". Allocation: ")
            .AppendLine(mayAllocate ? "possible." : "none.");
    }

    private static void AppendEventDocumentation(StringBuilder builder, NativeEventDescriptor nativeEvent)
    {
        foreach (string line in nativeEvent.Summary.ReplaceLineEndings("\n").Split('\n'))
            builder.Append("/// ").AppendLine(line);
        foreach (FletNativeParameterInfo parameter in nativeEvent.Parameters)
        {
            if (!string.IsNullOrWhiteSpace(parameter.Description))
            {
                builder.Append("/// @param ")
                    .Append(parameter.Name)
                    .Append(' ')
                    .AppendLine(parameter.Description);
            }
        }
        builder.Append("/// Real-time: ")
            .Append(nativeEvent.IsRealTime ? "yes" : "no")
            .Append(". Allocation during delivery: ")
            .AppendLine(nativeEvent.MayAllocate ? "possible." : "none.");
        builder.Append("/// Emitter: ").Append(nativeEvent.Emitter).AppendLine(".");
    }

    private static string GetFunctionSignature(NativeFunctionDescriptor function) =>
        function.Interface is not null
            ? function.Signature
            : FormatFallbackSignature(
                function.Name,
                function.MinimumArguments,
                function.MaximumArguments,
                FletTypeFacts.Any);

    private static string GetMemberSignature(NativeMemberDescriptor member)
    {
        if (member.Interface is not null)
        {
            return member.Signature;
        }
        if (member.Kind == NativeMemberKind.Property)
        {
            return $"{member.Name}: {FletTypeFacts.Any}";
        }
        return FormatFallbackSignature(
            member.Name,
            member.MinimumArguments,
            member.MaximumArguments,
            FletTypeFacts.Any);
    }

    private static string FormatFallbackSignature(
        string name,
        int minimumArguments,
        int maximumArguments,
        string returnTypeName)
    {
        List<string> parameters = [];
        int finiteMaximum = maximumArguments == int.MaxValue ? minimumArguments : maximumArguments;
        for (int index = 0; index < finiteMaximum; index++)
        {
            string optionalMarker = index >= minimumArguments ? "?" : string.Empty;
            parameters.Add($"argument{index + 1}{optionalMarker}: {FletTypeFacts.Any}");
        }
        if (maximumArguments == int.MaxValue)
        {
            parameters.Add($"arguments?: {FletTypeFacts.Any}...");
        }
        return $"{name}({string.Join(", ", parameters)}): {returnTypeName}";
    }
}
