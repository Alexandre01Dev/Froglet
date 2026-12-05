using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>A package kept at <paramref name="Kept"/> because <paramref name="Newer"/> declares a forbidden capability.</summary>
public sealed record FrogForbiddenVersion(string Name, string Kept, string Newer, FletForbid Forbid)
{
    public string Describe() =>
        $"{Name} stays at {Kept}: {Newer} declares '{Forbid.Name}' ({FletCapabilities.Describe(Forbid.Name)}), which " +
        $"the project forbids ({Forbid.Origin}).";
}

/// <summary>A package refused by the project's <c>forbid</c> lines, before anything of it was unpacked.</summary>
public sealed class FrogForbiddenException(string package, FletForbid forbid, IReadOnlyList<string> chain)
    : FrogPackageException(FrogForbidMessages.Refusal(package, forbid, chain), FrogForbidMessages.Hint(forbid))
{
    public string Package { get; } = package;

    public FletForbid Forbid { get; } = forbid;

    public IReadOnlyList<string> Chain { get; } = chain;
}

/// <summary>The words frog uses when a <c>forbid</c> line refuses a package, wherever it is refused.</summary>
public static class FrogForbidMessages
{
    /// <summary>The refusal, with the chain of dependencies that brings the package in.</summary>
    public static string Refusal(string package, FletForbid forbid, IReadOnlyList<string> chain)
    {
        string what = forbid.Kind switch
        {
            FletForbidKind.Package => $"Package '{package}' is forbidden by this project ({forbid.Origin}).",
            FletForbidKind.Capability =>
                $"Package '{package}' needs the '{forbid.Name}' capability ({FletCapabilities.Describe(forbid.Name)}), " +
                $"which this project forbids ({forbid.Origin}): every version that fits declares it.",
            _ => $"Package '{package}' reaches module '{forbid.Name}', which this project forbids ({forbid.Origin})."
        };
        return chain.Count > 1
            ? what + "\n  How it comes in: " + string.Join(" → ", chain)
            : what;
    }

    /// <summary>What to do instead; never a flag, since nothing but the manifest lifts a <c>forbid</c>.</summary>
    public static string Hint(FletForbid forbid) =>
        (forbid.Kind == FletForbidKind.Capability
            ? $"Choose a package that does not need '{forbid.Name}' (frog search hides the ones that do), or one that " +
              $"declares it optional. "
            : "Choose another package. ") +
        $"Only editing line {forbid.Line} of {FletProjectManifest.DefaultFileName} lifts the ban; no option does.";
}
