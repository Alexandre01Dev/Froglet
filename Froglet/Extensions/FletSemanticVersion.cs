using System.Globalization;
using System.Text.RegularExpressions;

namespace Froglet.Extensions;

/// <summary>SemVer precedence, including prerelease identifiers; build metadata does not affect precedence.</summary>
public sealed class FletSemanticVersion : IComparable<FletSemanticVersion>
{
    // \z, not $: $ also matches before a final line feed, and "1.2.3\n" is not a version.
    private static readonly Regex Pattern = new(
        @"^(0|[1-9][0-9]*)(?:\.(0|[1-9][0-9]*))?(?:\.(0|[1-9][0-9]*))?(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private FletSemanticVersion(int major, int minor, int patch, string? prerelease, string? metadata)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = prerelease;
        Metadata = metadata;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public string? Prerelease { get; }
    public string? Metadata { get; }
    public Version SystemVersion => new(Major, Minor, Patch);

    public static bool TryParse(string? text, out FletSemanticVersion version)
    {
        version = null!;
        if (text is null)
            return false;
        Match match = Pattern.Match(text);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
            !TryComponent(match.Groups[2], out int minor) || !TryComponent(match.Groups[3], out int patch))
            return false;
        string? prerelease = match.Groups[4].Success ? match.Groups[4].Value : null;
        if (prerelease is not null && prerelease.Split('.').Any(part =>
                part.Length > 1 && part[0] == '0' && part.All(char.IsAsciiDigit)))
            return false;
        version = new FletSemanticVersion(major, minor, patch, prerelease,
            match.Groups[5].Success ? match.Groups[5].Value : null);
        return true;
    }

    private static bool TryComponent(Group group, out int number)
    {
        number = 0;
        return !group.Success || int.TryParse(group.Value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    public int CompareTo(FletSemanticVersion? other)
    {
        if (other is null) return 1;
        int result = Major.CompareTo(other.Major);
        if (result == 0) result = Minor.CompareTo(other.Minor);
        if (result == 0) result = Patch.CompareTo(other.Patch);
        if (result != 0) return result;
        if (Prerelease is null) return other.Prerelease is null ? 0 : 1;
        if (other.Prerelease is null) return -1;
        string[] left = Prerelease.Split('.');
        string[] right = other.Prerelease.Split('.');
        for (int i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            bool leftNumeric = left[i].All(char.IsAsciiDigit);
            bool rightNumeric = right[i].All(char.IsAsciiDigit);
            if (leftNumeric && rightNumeric)
                result = left[i].Length != right[i].Length
                    ? left[i].Length.CompareTo(right[i].Length)
                    : string.CompareOrdinal(left[i], right[i]);
            else if (leftNumeric != rightNumeric)
                result = leftNumeric ? -1 : 1;
            else
                result = string.CompareOrdinal(left[i], right[i]);
            if (result != 0) return result;
        }
        return left.Length.CompareTo(right.Length);
    }

    public override string ToString() => FormattableString.Invariant($"{Major}.{Minor}.{Patch}") +
        (Prerelease is null ? "" : $"-{Prerelease}") + (Metadata is null ? "" : $"+{Metadata}");
}

/// <summary>A conjunction of exact, wildcard, caret, or comparison constraints.</summary>
public sealed class FletVersionConstraint
{
    private readonly List<Func<FletSemanticVersion, bool>> _predicates;
    private FletVersionConstraint(string text, List<Func<FletSemanticVersion, bool>> predicates)
    {
        Text = text;
        _predicates = predicates;
    }
    public string Text { get; }
    public bool Matches(FletSemanticVersion version) => _predicates.All(predicate => predicate(version));
    public override string ToString() => Text;

    public static bool TryParse(string? text, out FletVersionConstraint constraint)
    {
        constraint = null!;
        if (string.IsNullOrWhiteSpace(text)) return false;
        List<Func<FletSemanticVersion, bool>> predicates = [];
        foreach (string token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token is "*" or "x" or "X") continue;
            string[] parts = token.Split('.');
            if (!token.Contains('-') && !token.Contains('+') && parts.Any(part => part is "*" or "x" or "X"))
            {
                if (parts.Length is < 2 or > 3 || parts[^1] is not ("*" or "x" or "X") ||
                    !parts[..^1].All(part => part.Length > 0 && part.All(char.IsAsciiDigit)) ||
                    !FletSemanticVersion.TryParse(string.Join('.', parts[..^1]), out FletSemanticVersion prefix))
                    return false;
                int count = parts.Length - 1;
                predicates.Add(v => v.Major == prefix.Major && (count == 1 || v.Minor == prefix.Minor));
                continue;
            }
            string op = token.StartsWith(">=", StringComparison.Ordinal) || token.StartsWith("<=", StringComparison.Ordinal)
                ? token[..2] : token[0] is '>' or '<' or '=' or '^' ? token[..1] : "=";
            string value = op == "=" && token[0] != '=' ? token : token[op.Length..];
            if (!FletSemanticVersion.TryParse(value, out FletSemanticVersion target)) return false;
            predicates.Add(op switch
            {
                ">=" => v => v.CompareTo(target) >= 0,
                "<=" => v => v.CompareTo(target) <= 0,
                ">" => v => v.CompareTo(target) > 0,
                "<" => v => v.CompareTo(target) < 0,
                "^" => v => v.CompareTo(target) >= 0 && (target.Major > 0
                    ? Before(v, (long)target.Major + 1, 0, 0)
                    : target.Minor > 0 ? Before(v, 0, (long)target.Minor + 1, 0)
                    : Before(v, 0, 0, (long)target.Patch + 1)),
                _ => v => v.CompareTo(target) == 0
            });
        }
        constraint = new FletVersionConstraint(text, predicates);
        return true;
    }

    private static bool Before(FletSemanticVersion version, long major, long minor, long patch)
    {
        if (version.Major != major) return version.Major < major;
        if (version.Minor != minor) return version.Minor < minor;
        if (version.Patch != patch) return version.Patch < patch;
        return version.Prerelease is not null;
    }
}
