using Froglet.Syntax;

namespace Froglet.ProjectSystem;

/// <summary>
/// Package names (Docs/PACKAGES.md, "Package names"). A published package is named <c>owner.name</c>: exactly two
/// dot-separated segments, each a lowercase Froglet identifier. The owner is a registry account or organisation, the
/// only one allowed to publish under it; the whole name is also the import path (<c>import frogengine.paged_map.{…}</c>).
/// Never more than two levels.
/// <para>
/// A single segment (<c>paged_map</c>) is a <b>legacy</b> name: the names packages had before owners. They are still
/// read everywhere (old manifests, locks, indexes, and the aliases that point the old names at their new owners'
/// packages during the migration), but a registry accepts no new package under one.
/// </para>
/// </summary>
public static class FletPackageNaming
{
    /// <summary>The longest owner segment.</summary>
    public const int MaxOwnerLength = 32;

    /// <summary>The longest name segment (and the longest legacy name).</summary>
    public const int MaxNameLength = 64;

    /// <summary>
    /// Owners that belong to the language itself: <c>std</c> (the standard library's modules are <c>std.*</c>) and
    /// <c>froglet</c>. No account, organisation or package may use them, on any registry, administrators included,
    /// so that no package can ever stand in for a module of the language.
    /// </summary>
    public static readonly IReadOnlyList<string> LanguageOwners = ["std", "froglet"];

    /// <summary>What kind of name a string is.</summary>
    public enum Kind
    {
        Invalid,

        /// <summary>A single segment: a name from before owners, read but no longer given out.</summary>
        Legacy,

        /// <summary><c>owner.name</c>.</summary>
        Qualified
    }

    /// <summary>Whether <paramref name="segment"/> can be one segment of a name: a lowercase identifier, not a keyword.</summary>
    public static bool IsSegment(string? segment, int maxLength = MaxNameLength) =>
        segment is { Length: > 0 } && segment.Length <= maxLength &&
        segment[0] is >= 'a' and <= 'z' &&
        segment.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_') &&
        SyntaxFacts.GetKeywordKind(segment) == SyntaxKind.IdentifierToken;

    /// <summary>Whether <paramref name="owner"/> can own packages: a segment of at most 32 characters, not the language's.</summary>
    public static bool IsValidOwner(string? owner) =>
        IsSegment(owner, MaxOwnerLength) && !IsLanguageOwner(owner!);

    /// <summary>Whether <paramref name="owner"/> is one of <see cref="LanguageOwners"/>.</summary>
    public static bool IsLanguageOwner(string owner) => LanguageOwners.Contains(owner, StringComparer.Ordinal);

    /// <summary>What kind of name <paramref name="name"/> is.</summary>
    public static Kind Classify(string? name)
    {
        if (name is null)
            return Kind.Invalid;
        int dot = name.IndexOf('.');
        if (dot < 0)
            return IsSegment(name) && !IsLanguageOwner(name) ? Kind.Legacy : Kind.Invalid;
        string owner = name[..dot];
        string rest = name[(dot + 1)..];
        return IsValidOwner(owner) && IsSegment(rest) ? Kind.Qualified : Kind.Invalid;
    }

    /// <summary>Whether <paramref name="name"/> is a package name at all: <c>owner.name</c>, or a legacy single segment.</summary>
    public static bool IsValid(string? name) => Classify(name) != Kind.Invalid;

    /// <summary>Whether <paramref name="name"/> is <c>owner.name</c>.</summary>
    public static bool IsQualified(string? name) => Classify(name) == Kind.Qualified;

    /// <summary>Whether <paramref name="name"/> is a legacy single-segment name.</summary>
    public static bool IsLegacy(string? name) => Classify(name) == Kind.Legacy;

    /// <summary>The owner of <c>owner.name</c>; null for a legacy or invalid name.</summary>
    public static string? OwnerOf(string? name) =>
        IsQualified(name) ? name![..name!.IndexOf('.')] : null;

    /// <summary>
    /// The last segment: <c>paged_map</c> for both <c>frogengine.paged_map</c> and <c>paged_map</c>. A package's
    /// files are laid out under it (<c>paged_map.flet</c>, <c>paged_map/…</c>), whatever its owner.
    /// </summary>
    public static string ShortName(string name)
    {
        int dot = name.IndexOf('.');
        return dot < 0 ? name : name[(dot + 1)..];
    }

    /// <summary>
    /// Why <paramref name="name"/> is not a package name, in a sentence for a person, or null when it is one. With
    /// <paramref name="requireOwner"/>, a legacy name is refused too (what a registry asks of a new package).
    /// </summary>
    public static string? Refusal(string? name, bool requireOwner = false)
    {
        if (string.IsNullOrEmpty(name))
            return "A package needs a name, written owner.name (for example 'frogengine.paged_map').";
        string[] segments = name.Split('.');
        if (segments.Length > 2)
            return $"'{name}' has {segments.Length} levels: a package name is exactly owner.name, never more.";
        if (segments.Length == 2)
        {
            if (IsSegment(segments[0], MaxOwnerLength) && IsLanguageOwner(segments[0]))
                return $"'{segments[0]}' is reserved for the language itself: no package may be published under it.";
            if (!IsSegment(segments[0], MaxOwnerLength))
                return $"'{segments[0]}' is not a valid owner: lowercase letters, digits and '_', starting with a letter, " +
                       $"at most {MaxOwnerLength} characters, and not a Froglet keyword.";
            if (!IsSegment(segments[1]))
                return $"'{segments[1]}' is not a valid package name: lowercase letters, digits and '_', starting with a letter, " +
                       $"at most {MaxNameLength} characters, and not a Froglet keyword.";
            return null;
        }
        if (IsSegment(name) && IsLanguageOwner(name))
            return $"'{name}' is reserved for the language itself.";
        if (!IsSegment(name))
            return $"'{name}' is not a valid package name: write owner.name, each part lowercase letters, digits and '_', " +
                   "starting with a letter, and not a Froglet keyword.";
        return requireOwner
            ? $"'{name}' has no owner: a published package is named owner.name (for example 'yourname.{name}'), where the " +
              "owner is your registry account or one of your organisations."
            : null;
    }
}
