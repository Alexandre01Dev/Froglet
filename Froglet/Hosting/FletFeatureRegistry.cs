namespace Froglet.Hosting;

/// <summary>Immutable view of feature manifests activated by a Froglet compilation.</summary>
public sealed class FletFeatureRegistry
{
    public static FletFeatureRegistry Empty { get; } = new(Array.Empty<FletFeatureManifest>());

    internal FletFeatureRegistry(IEnumerable<FletFeatureManifest> features)
    {
        Dictionary<string, FletFeatureManifest> manifests = new(StringComparer.Ordinal);
        foreach (FletFeatureManifest feature in features.OrderBy(feature => feature.Name, StringComparer.Ordinal))
            manifests.TryAdd(feature.Name, feature);
        Features = manifests.Values.ToArray();
        _features = manifests;
    }

    private readonly IReadOnlyDictionary<string, FletFeatureManifest> _features;

    public IReadOnlyList<FletFeatureManifest> Features { get; }

    public int Count => Features.Count;

    public bool TryGetFeature(string name, out FletFeatureManifest? manifest) =>
        _features.TryGetValue(name, out manifest);
}
