namespace Froglet.Hosting;

/// <summary>Describes a native property or method for diagnostics and editor tooling.</summary>
public sealed class FletNativeMemberInterface
{
    public FletNativeMemberInterface(
        string summary,
        string returnTypeName,
        IReadOnlyList<FletNativeParameterInfo>? parameters = null,
        bool isVariadic = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(returnTypeName);

        IReadOnlyList<FletNativeParameterInfo> actualParameters = parameters ?? [];
        bool foundOptional = false;
        foreach (FletNativeParameterInfo parameter in actualParameters)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(parameter.Name);
            ArgumentException.ThrowIfNullOrWhiteSpace(parameter.TypeName);
            if (parameter.IsReference && parameter.IsOptional)
            {
                throw new ArgumentException(
                    "A reference parameter cannot be optional.",
                    nameof(parameters));
            }
            if (!parameter.IsOptional && foundOptional)
            {
                throw new ArgumentException(
                    "Required parameters cannot follow optional parameters.",
                    nameof(parameters));
            }
            foundOptional |= parameter.IsOptional;
        }
        if (isVariadic && actualParameters.Count == 0)
        {
            throw new ArgumentException("A variadic interface requires a final parameter.", nameof(parameters));
        }
        if (isVariadic && actualParameters[actualParameters.Count - 1].IsReference)
        {
            throw new ArgumentException("A variadic parameter cannot be a reference.", nameof(parameters));
        }

        Summary = summary;
        ReturnTypeName = returnTypeName;
        Parameters = actualParameters;
        IsVariadic = isVariadic;
    }

    public string Summary { get; }

    public string ReturnTypeName { get; }

    public IReadOnlyList<FletNativeParameterInfo> Parameters { get; }

    public bool IsVariadic { get; }

    public string FormatSignature(string memberName, NativeMemberKind kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberName);
        if (kind == NativeMemberKind.Property)
        {
            return $"{memberName}: {ReturnTypeName}";
        }

        IEnumerable<string> parameters = Parameters.Select((parameter, index) =>
        {
            string referenceMarker = parameter.IsReference ? "ref " : string.Empty;
            string optionalMarker = parameter.IsOptional ? "?" : string.Empty;
            string variadicMarker = IsVariadic && index == Parameters.Count - 1 ? "..." : string.Empty;
            return $"{referenceMarker}{parameter.Name}{optionalMarker}: {parameter.TypeName}{variadicMarker}";
        });
        return $"{memberName}({string.Join(", ", parameters)}): {ReturnTypeName}";
    }
}
