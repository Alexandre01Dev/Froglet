using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Froglet.InterfaceModel;

/// <summary>Renders the canonical native-interface model as deterministic Froglet source.</summary>
public static class FletLibraryInterfaceRenderer
{
    public static string Render(FletLibraryInterfaceModel model)
    {
        if (model is null)
        {
            throw new ArgumentNullException(nameof(model));
        }

        StringBuilder builder = new StringBuilder();
        builder.Append("module ").Append(model.ModuleName).AppendLine(";");
        builder.AppendLine();
        builder.Append("/// Library version: ").AppendLine(model.LibraryVersion);
        builder.Append("/// Froglet API: ").AppendLine(model.ApiVersion);

        foreach (FletInterfaceFunctionModel function in model.Functions.OrderBy(
                     function => function.Name,
                     StringComparer.Ordinal))
        {
            builder.AppendLine();
            AppendDocumentation(
                builder,
                function.Summary,
                function.Parameters,
                function.RealTimeSafe,
                function.MayAllocate);
            builder.Append("native fun ").Append(FormatCallableSignature(
                function.TypeParameters.Count == 0
                    ? function.Name
                    : function.Name + "<" + string.Join(", ", function.TypeParameters) + ">",
                function.ReturnTypeName,
                function.Parameters,
                function.IsVariadic)).AppendLine(";");
        }

        foreach (FletInterfaceEventModel nativeEvent in model.Events.OrderBy(
                     nativeEvent => nativeEvent.Name,
                     StringComparer.Ordinal))
        {
            builder.AppendLine();
            AppendEventDocumentation(builder, nativeEvent);
            builder.Append("native event ").Append(nativeEvent.Name).Append('(')
                .Append(FormatParameters(nativeEvent.Parameters, false)).AppendLine(");");
        }

        foreach (FletInterfaceTypeModel type in model.Types.OrderBy(type => type.Name, StringComparer.Ordinal))
        {
            builder.AppendLine();
            if (!string.IsNullOrWhiteSpace(type.Summary))
            {
                AppendSummary(builder, type.Summary!);
            }
            builder.Append("native type ").Append(type.Name).AppendLine(" {");
            foreach (FletInterfaceConstructorModel constructor in type.Constructors)
            {
                builder.AppendLine();
                AppendDocumentation(
                    builder,
                    constructor.Summary,
                    constructor.Parameters,
                    constructor.RealTimeSafe,
                    constructor.MayAllocate,
                    "    ");
                builder.Append("    native init(")
                    .Append(FormatParameters(constructor.Parameters, false))
                    .AppendLine(");");
            }
            foreach (FletInterfaceMemberModel member in type.Members.OrderBy(
                         member => member.Name,
                         StringComparer.Ordinal))
            {
                builder.AppendLine();
                AppendDocumentation(
                    builder,
                    member.Summary,
                    member.Parameters,
                    member.RealTimeSafe,
                    member.MayAllocate,
                    "    ");
                if (member.Kind == FletInterfaceMemberKind.Property)
                {
                    builder.Append("    /// Writable: ").AppendLine(member.IsWritable ? "yes." : "no.");
                }
                builder.Append("    native ");
                if (member.Kind == FletInterfaceMemberKind.Property)
                {
                    builder.Append("property ").Append(member.Name).Append(": ")
                        .Append(member.ReturnTypeName).AppendLine(";");
                }
                else
                {
                    builder.Append("fun ").Append(FormatCallableSignature(
                        member.Name,
                        member.ReturnTypeName,
                        member.Parameters,
                        member.IsVariadic)).AppendLine(";");
                }
            }
            builder.AppendLine("}");
        }

        return NormalizeLineEndings(builder.ToString());
    }

    private static void AppendSummary(StringBuilder builder, string summary, string indentation = "")
    {
        foreach (string line in NormalizeLineEndings(summary).Split('\n'))
        {
            builder.Append(indentation).Append("/// ").AppendLine(line);
        }
    }

    private static void AppendDocumentation(
        StringBuilder builder,
        string summary,
        IReadOnlyList<FletInterfaceParameterModel> parameters,
        bool realTimeSafe,
        bool mayAllocate,
        string indentation = "")
    {
        AppendSummary(builder, summary, indentation);
        foreach (FletInterfaceParameterModel parameter in parameters)
        {
            if (!string.IsNullOrWhiteSpace(parameter.Description))
            {
                builder.Append(indentation).Append("/// @param ").Append(parameter.Name).Append(' ')
                    .AppendLine(parameter.Description);
            }
        }
        builder.Append(indentation).Append("/// Real-time: ").Append(realTimeSafe ? "safe" : "unsafe")
            .Append(". Allocation: ").AppendLine(mayAllocate ? "possible." : "none.");
    }

    private static void AppendEventDocumentation(
        StringBuilder builder,
        FletInterfaceEventModel nativeEvent)
    {
        AppendSummary(builder, nativeEvent.Summary);
        foreach (FletInterfaceParameterModel parameter in nativeEvent.Parameters)
        {
            if (!string.IsNullOrWhiteSpace(parameter.Description))
            {
                builder.Append("/// @param ").Append(parameter.Name).Append(' ')
                    .AppendLine(parameter.Description);
            }
        }
        builder.Append("/// Real-time: ").Append(nativeEvent.IsRealTime ? "yes" : "no")
            .Append(". Allocation during delivery: ")
            .AppendLine(nativeEvent.MayAllocate ? "possible." : "none.");
        builder.Append("/// Emitter: ").Append(nativeEvent.Emitter).AppendLine(".");
    }

    private static string FormatCallableSignature(
        string name,
        string returnTypeName,
        IReadOnlyList<FletInterfaceParameterModel> parameters,
        bool isVariadic) =>
        name + "(" + FormatParameters(parameters, isVariadic) + "): " + returnTypeName;

    private static string FormatParameters(
        IReadOnlyList<FletInterfaceParameterModel> parameters,
        bool isVariadic)
    {
        IEnumerable<string> formatted = parameters.Select((parameter, index) =>
        {
            string reference = parameter.IsReference ? "ref " : string.Empty;
            string optional = parameter.IsOptional ? "?" : string.Empty;
            string variadic = isVariadic && index == parameters.Count - 1 ? "..." : string.Empty;
            return reference + parameter.Name + optional + ": " + parameter.TypeName + variadic;
        });
        return string.Join(", ", formatted);
    }

    private static string NormalizeLineEndings(string value) => value
        .Replace("\r\n", "\n")
        .Replace('\r', '\n');
}
