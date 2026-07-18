namespace Froglet.Hosting;

/// <summary>Describes a native event contract for compilation, diagnostics, and editor tooling.</summary>
public sealed class FletNativeEventInterface
{
    public FletNativeEventInterface(
        string summary,
        IReadOnlyList<FletNativeParameterInfo> parameters,
        bool isRealTime = false,
        bool mayAllocate = true,
        string emitter = "native host")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentException.ThrowIfNullOrWhiteSpace(emitter);

        HashSet<string> parameterNames = new(StringComparer.Ordinal);
        foreach (FletNativeParameterInfo parameter in parameters)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(parameter.Name);
            ArgumentException.ThrowIfNullOrWhiteSpace(parameter.TypeName);
            if (parameter.IsReference)
            {
                throw new ArgumentException("Native events cannot expose reference parameters.", nameof(parameters));
            }
            if (parameter.IsOptional)
                throw new ArgumentException("Event parameters cannot be optional.", nameof(parameters));
            if (!parameterNames.Add(parameter.Name))
            {
                throw new ArgumentException(
                    $"Event parameter '{parameter.Name}' is already declared.",
                    nameof(parameters));
            }
        }

        Summary = summary;
        Parameters = parameters.ToArray();
        IsRealTime = isRealTime;
        MayAllocate = mayAllocate;
        Emitter = emitter;
    }

    public string Summary { get; }

    public IReadOnlyList<FletNativeParameterInfo> Parameters { get; }

    public bool IsRealTime { get; }

    public bool MayAllocate { get; }

    public string Emitter { get; }

    public string FormatSignature(string eventName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        IEnumerable<string> parameters = Parameters.Select(parameter => $"{parameter.Name}: {parameter.TypeName}");
        return $"{eventName}({string.Join(", ", parameters)})";
    }
}
