namespace Froglet.Hosting;

/// <summary>Describes one parameter exposed by a native Froglet function.</summary>
public sealed record FletNativeParameterInfo(
    string Name,
    string TypeName,
    bool IsOptional = false,
    string? Description = null,
    bool IsReference = false);

/// <summary>Provides editor-facing documentation and type information for a native function.</summary>
public sealed class FletNativeFunctionInterface
{
    public FletNativeFunctionInterface(
        string summary,
        string returnTypeName,
        IReadOnlyList<FletNativeParameterInfo> parameters,
        bool isVariadic = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(returnTypeName);
        ArgumentNullException.ThrowIfNull(parameters);

        bool foundOptional = false;
        foreach (FletNativeParameterInfo parameter in parameters)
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
        if (isVariadic && parameters.Count == 0)
        {
            throw new ArgumentException("A variadic interface requires a final parameter.", nameof(parameters));
        }
        if (isVariadic && parameters[parameters.Count - 1].IsReference)
        {
            throw new ArgumentException("A variadic parameter cannot be a reference.", nameof(parameters));
        }

        Summary = summary;
        ReturnTypeName = returnTypeName;
        Parameters = parameters.ToArray();
        IsVariadic = isVariadic;
    }

    /// <summary>Gets the short documentation shown by language tools.</summary>
    public string Summary { get; }

    /// <summary>Gets the canonical Froglet return type.</summary>
    public string ReturnTypeName { get; }

    /// <summary>Gets the documented parameters in call order.</summary>
    public IReadOnlyList<FletNativeParameterInfo> Parameters { get; }

    /// <summary>Gets whether the final parameter accepts all remaining arguments.</summary>
    public bool IsVariadic { get; }

    /// <summary>Formats the interface as a Froglet signature.</summary>
    public string FormatSignature(string functionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);
        IEnumerable<string> parameters = Parameters.Select((parameter, index) =>
        {
            string reference = parameter.IsReference ? "ref " : string.Empty;
            string optional = parameter.IsOptional ? "?" : string.Empty;
            string variadic = IsVariadic && index == Parameters.Count - 1 ? "..." : string.Empty;
            return $"{reference}{parameter.Name}{optional}: {parameter.TypeName}{variadic}";
        });
        return $"{functionName}({string.Join(", ", parameters)}): {ReturnTypeName}";
    }
}
