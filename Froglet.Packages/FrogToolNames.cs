using Froglet.ProjectSystem;

namespace Froglet.Packages;

/// <summary>
/// A tool named by its short name, as people say it: <c>frog tool install hyla</c> for <c>frogengine.hyla</c>. The
/// registry is searched and only a package whose own name is the short one counts; a command of the same name does
/// not (anyone may publish a package with a <c>hyla</c> command). One package is the answer, none or several a
/// refusal that names them: a short name never picks between owners. A search answers at most
/// <see cref="SearchLimit"/> packages, ranked by how well their names match: a full answer may have left an owner
/// out, so it is refused too (else fifty packages named <c>hyla…</c> could push the real one out of it).
/// </summary>
/// <example>
/// <code>
/// FrogToolNameMatch match = FrogToolNames.FromRegistry("hyla", await registry.SearchAsync("hyla"));
/// string package = match.Package ?? throw new InvalidOperationException(match.Refusal);  // "frogengine.hyla"
/// </code>
/// </example>
public static class FrogToolNames
{
    /// <summary>The most packages a registry's search answers (the folder registry and frogpkg both stop there).</summary>
    public const int SearchLimit = 50;

    /// <summary>Whether <paramref name="spec"/> (a name, or <c>name@range</c>) is a short name: no owner.</summary>
    public static bool IsShort(string spec)
    {
        int at = spec.IndexOf('@');
        string name = at < 0 ? spec : spec[..at];
        return name.Length > 0 && !name.Contains('.');
    }

    /// <summary>Whether a short name is well formed: a package name's own part (lowercase letters, digits, <c>_</c>, a letter first).</summary>
    public static bool IsValidShort(string name) =>
        name.Length > 0 && name[0] is >= 'a' and <= 'z' && FletPackageMetadata.IsValidName("x." + name);

    /// <summary>The package's own part: <c>hyla</c> for <c>frogengine.hyla</c>.</summary>
    public static string ShortOf(string package)
    {
        int dot = package.LastIndexOf('.');
        return dot < 0 ? package : package[(dot + 1)..];
    }

    /// <summary>The package of the registry a short name stands for, among what a search for it answered.</summary>
    public static FrogToolNameMatch FromRegistry(string shortName, IEnumerable<FrogSearchHit> hits)
    {
        FrogSearchHit[] all = hits.ToArray();
        if (all.Length >= SearchLimit)
        {
            return new FrogToolNameMatch(null, [],
                $"{shortName} matches too many packages of the registry to stand for one of them. Name the owner: <owner>.{shortName}.");
        }
        string[] packages = all
            .Select(hit => hit.Name)
            .Where(name => name.Contains('.') && FletPackageMetadata.IsValidName(name) && ShortOf(name) == shortName)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        return packages.Length switch
        {
            1 => new FrogToolNameMatch(packages[0], packages, null),
            0 => new FrogToolNameMatch(null, packages, $"No package of the registry is named <owner>.{shortName}."),
            _ => new FrogToolNameMatch(null, packages,
                $"{shortName} names several packages: {string.Join(", ", packages)}. Name the one you want."),
        };
    }

    /// <summary>
    /// The installed tool a short name stands for: one installed under that very name (an old name without owner),
    /// else the one whose package's own part it is, else the one that has a command of that name (it is on the user's
    /// machine, under a name they accepted).
    /// </summary>
    public static FrogToolNameMatch Installed(string shortName, IEnumerable<FrogToolReceipt> receipts)
    {
        FrogToolReceipt[] all = receipts.ToArray();
        if (all.Any(receipt => receipt.Package == shortName))
            return new FrogToolNameMatch(shortName, [shortName], null);
        string[] byPackage = all.Where(receipt => ShortOf(receipt.Package) == shortName)
            .Select(receipt => receipt.Package).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] packages = byPackage.Length > 0
            ? byPackage
            : all.Where(receipt => receipt.Commands.Any(command => command.Name == shortName))
                .Select(receipt => receipt.Package).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return packages.Length switch
        {
            1 => new FrogToolNameMatch(packages[0], packages, null),
            0 => new FrogToolNameMatch(null, packages, $"No installed tool is named {shortName}."),
            _ => new FrogToolNameMatch(null, packages,
                $"{shortName} names several installed tools: {string.Join(", ", packages)}. Name the one you want."),
        };
    }

    /// <summary>
    /// The installed tools that have a command named <paramref name="command"/> (its launcher's name, or the
    /// package's own name for it when <c>--as</c> renamed the launcher), for <c>frog x</c>.
    /// </summary>
    public static IReadOnlyList<FrogToolReceipt> WithCommand(string command, IEnumerable<FrogToolReceipt> receipts) =>
        receipts.Where(receipt => CommandOf(receipt, command) is not null)
            .OrderBy(receipt => receipt.Package, StringComparer.Ordinal)
            .ToArray();

    /// <summary>The command of an installed tool that <paramref name="command"/> names, by its launcher's name first.</summary>
    public static FrogToolCommand? CommandOf(FrogToolReceipt receipt, string command) =>
        receipt.Commands.FirstOrDefault(candidate => candidate.Name == command) ??
        receipt.Commands.FirstOrDefault(candidate => candidate.Command == command);
}

/// <summary>What a short name stands for.</summary>
/// <param name="Package">The package, when exactly one fits.</param>
/// <param name="Candidates">Every package that fits, sorted (none, one or several).</param>
/// <param name="Refusal">Why there is no answer, when <see cref="Package"/> is null.</param>
public sealed record FrogToolNameMatch(string? Package, IReadOnlyList<string> Candidates, string? Refusal);
