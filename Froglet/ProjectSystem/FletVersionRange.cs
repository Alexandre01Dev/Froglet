using System.Globalization;
using Froglet.Extensions;

namespace Froglet.ProjectSystem;

/// <summary>
/// An npm-style SemVer range used by library dependencies in <c>project.pad</c>: alternatives
/// separated by <c>||</c>, each a conjunction of comparators (<c>&gt;=1.2.0 &lt;2.0.0</c>), caret
/// (<c>^1.2</c>), tilde (<c>~1.2.3</c>), wildcard (<c>1.x</c>, <c>1.2.*</c>, <c>*</c>), partial
/// (<c>1.2</c>), exact (<c>1.2.3</c>) and hyphen (<c>1.2.0 - 1.4.0</c>) forms.
/// </summary>
/// <remarks>
/// Every form desugars into plain comparators, so matching is one rule. Prereleases follow npm: a
/// prerelease version only satisfies an alternative that names a prerelease of the same
/// <c>major.minor.patch</c>, so <c>^1.2.0</c> never selects <c>1.3.0-beta</c> by accident. This is a
/// deliberately wider dialect than <see cref="FletVersionConstraint"/>, which keeps its narrower,
/// documented grammar for JSON language-extension packages.
/// </remarks>
public sealed class FletVersionRange
{
    private readonly IReadOnlyList<Comparator[]> _alternatives;

    private FletVersionRange(string text, IReadOnlyList<Comparator[]> alternatives)
    {
        Text = text;
        _alternatives = alternatives;
    }

    /// <summary>The range as written, with surrounding and repeated whitespace collapsed.</summary>
    public string Text { get; }

    /// <summary>The range accepting every release version.</summary>
    public static FletVersionRange Any { get; } = Parse("*");

    public override string ToString() => Text;

    /// <summary>
    /// The one version this range names, when it is written as an exact version (<c>1.2.3</c> or <c>=1.2.3</c>):
    /// that is how a user names a version on purpose, which lets it skip the new-version cooldown.
    /// </summary>
    public string? ExactVersion
    {
        get
        {
            string text = Text.StartsWith('=') ? Text[1..].TrimStart() : Text;
            return FletPackageMetadataBuilder.IsFullSemanticVersion(text, out FletSemanticVersion version)
                ? version.ToString()
                : null;
        }
    }

    public static FletVersionRange Parse(string text) =>
        TryParse(text, out FletVersionRange? range, out string? error)
            ? range!
            : throw new FormatException(error);

    public static bool TryParse(string? text, out FletVersionRange? range) =>
        TryParse(text, out range, out _);

    public static bool TryParse(string? text, out FletVersionRange? range, out string? error)
    {
        range = null;
        error = null;
        if (text is null)
        {
            error = "A version range is required.";
            return false;
        }

        string normalized = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (normalized.Length == 0)
        {
            error = "A version range is required.";
            return false;
        }

        List<Comparator[]> alternatives = [];
        foreach (string alternative in normalized.Split("||"))
        {
            string trimmed = alternative.Trim();
            if (trimmed.Length == 0)
            {
                error = $"Empty alternative in version range '{normalized}'.";
                return false;
            }
            if (!TryParseAlternative(trimmed, out Comparator[]? comparators, out error))
                return false;
            alternatives.Add(comparators!);
        }

        range = new FletVersionRange(normalized, alternatives);
        return true;
    }

    /// <summary>Whether <paramref name="version"/> satisfies at least one alternative.</summary>
    public bool IsSatisfiedBy(FletSemanticVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        // A folder package without a version (FletPathDependencies.ImplicitVersion) is what any range that takes every
        // version asks for: a folder dependency's own range is "*".
        if (version.ToString() == FletPathDependencies.ImplicitVersion)
            return Text is "*" or "x" or "X";
        foreach (Comparator[] alternative in _alternatives)
        {
            bool all = true;
            foreach (Comparator comparator in alternative)
            {
                if (!comparator.Matches(version))
                {
                    all = false;
                    break;
                }
            }
            if (!all)
                continue;
            if (version.Prerelease is null)
                return true;
            // npm rule: a prerelease is only eligible when this alternative opts into prereleases
            // of exactly that release line.
            foreach (Comparator comparator in alternative)
            {
                if (comparator.Version.Prerelease is not null &&
                    comparator.Version.Major == version.Major &&
                    comparator.Version.Minor == version.Minor &&
                    comparator.Version.Patch == version.Patch)
                    return true;
            }
        }
        return false;
    }

    public bool IsSatisfiedBy(string version) =>
        FletSemanticVersion.TryParse(version, out FletSemanticVersion parsed) && IsSatisfiedBy(parsed);

    /// <summary>The highest version satisfying the range, or null.</summary>
    public FletSemanticVersion? MaxSatisfying(IEnumerable<FletSemanticVersion> versions)
    {
        FletSemanticVersion? best = null;
        foreach (FletSemanticVersion version in versions)
        {
            if (IsSatisfiedBy(version) && (best is null || version.CompareTo(best) > 0))
                best = version;
        }
        return best;
    }

    private static bool TryParseAlternative(string text, out Comparator[]? comparators, out string? error)
    {
        comparators = null;
        error = null;
        string[] tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List<Comparator> result = [];

        if (tokens.Length == 3 && tokens[1] == "-")
        {
            if (!TryParsePartial(tokens[0], out Partial low, out error) ||
                !TryParsePartial(tokens[2], out Partial high, out error))
                return false;
            if (!high.IsComplete && PartialBumped(high) == int.MaxValue)
                return TooLarge(tokens[2], out error);
            result.Add(new Comparator(Op.GreaterOrEqual, low.Floor()));
            AddUpperInclusive(result, high);
            comparators = [.. result];
            return true;
        }

        // Allow a detached operator, as in ">= 1.2.0".
        List<string> merged = [];
        for (int index = 0; index < tokens.Length; index++)
        {
            string token = tokens[index];
            if (token is ">" or ">=" or "<" or "<=" or "=" or "^" or "~" && index + 1 < tokens.Length)
            {
                merged.Add(token + tokens[++index]);
                continue;
            }
            if (token == "-")
            {
                error = $"A hyphen range needs exactly one version on each side: '{text}'.";
                return false;
            }
            merged.Add(token);
        }

        foreach (string token in merged)
        {
            if (!TryAddComparators(token, result, out error))
                return false;
        }

        comparators = [.. result];
        return true;
    }

    private static bool TryAddComparators(string token, List<Comparator> result, out string? error)
    {
        error = null;
        if (token is "*" or "x" or "X")
        {
            result.Add(new Comparator(Op.GreaterOrEqual, Version(0, 0, 0)));
            return true;
        }

        if (token[0] == '^')
        {
            if (!TryParsePartial(token[1..], out Partial caret, out error))
                return false;
            if (CaretBumped(caret) == int.MaxValue)
                return TooLarge(token, out error);
            result.Add(new Comparator(Op.GreaterOrEqual, caret.Floor()));
            FletSemanticVersion upper = caret.Major is null ? Version(int.MaxValue, 0, 0) :
                caret.Major > 0 || caret.Minor is null ? CeilingMajor(caret.Major.Value) :
                caret.Minor > 0 || caret.Patch is null ? CeilingMinor(caret.Major.Value, caret.Minor.Value) :
                CeilingPatch(caret.Major.Value, caret.Minor.Value, caret.Patch.Value);
            result.Add(new Comparator(Op.Less, upper));
            return true;
        }

        if (token[0] == '~')
        {
            string body = token.Length > 1 && token[1] == '>' ? token[2..] : token[1..];
            if (!TryParsePartial(body, out Partial tilde, out error))
                return false;
            if (PartialBumped(tilde) == int.MaxValue)
                return TooLarge(token, out error);
            result.Add(new Comparator(Op.GreaterOrEqual, tilde.Floor()));
            if (tilde.Major is not null)
            {
                result.Add(new Comparator(Op.Less, tilde.Minor is null
                    ? CeilingMajor(tilde.Major.Value)
                    : CeilingMinor(tilde.Major.Value, tilde.Minor.Value)));
            }
            return true;
        }

        string op = token.StartsWith(">=", StringComparison.Ordinal) || token.StartsWith("<=", StringComparison.Ordinal)
            ? token[..2]
            : token[0] is '>' or '<' or '=' ? token[..1] : "";
        if (!TryParsePartial(token[op.Length..], out Partial partial, out error))
            return false;
        if (op is "" or "=" or ">" or "<=" && !partial.IsComplete && PartialBumped(partial) == int.MaxValue)
            return TooLarge(token, out error);

        switch (op)
        {
            case "":
            case "=":
                if (partial.IsComplete)
                {
                    result.Add(new Comparator(Op.Equal, partial.Floor()));
                }
                else
                {
                    result.Add(new Comparator(Op.GreaterOrEqual, partial.Floor()));
                    AddUpperExclusiveOfPartial(result, partial);
                }
                return true;
            case ">=":
                result.Add(new Comparator(Op.GreaterOrEqual, partial.Floor()));
                return true;
            case ">":
                if (partial.IsComplete)
                    result.Add(new Comparator(Op.Greater, partial.Floor()));
                else if (partial.Major is null)
                    result.Add(new Comparator(Op.Less, Version(0, 0, 0, "0")));
                else
                    result.Add(new Comparator(Op.GreaterOrEqual, partial.Minor is null
                        ? Version(partial.Major.Value + 1, 0, 0)
                        : Version(partial.Major.Value, partial.Minor.Value + 1, 0)));
                return true;
            case "<":
                result.Add(new Comparator(Op.Less, partial.IsComplete
                    ? partial.Floor()
                    : Version(partial.Major ?? 0, partial.Minor ?? 0, 0, "0")));
                return true;
            case "<=":
                AddUpperInclusive(result, partial);
                return true;
        }

        error = $"Unsupported version comparator '{token}'.";
        return false;
    }

    /// <summary>The number the upper bound of a caret range adds one to (^1.2.3: the 1), or null without a bound.</summary>
    private static int? CaretBumped(Partial caret) =>
        caret.Major is null ? null :
        caret.Major > 0 || caret.Minor is null ? caret.Major :
        caret.Minor > 0 || caret.Patch is null ? caret.Minor :
        caret.Patch;

    /// <summary>The number the upper bound of a partial version adds one to (~1.2, 1.2, &gt;1.2: the 2), or null.</summary>
    private static int? PartialBumped(Partial partial) =>
        partial.Major is null ? null : partial.Minor ?? partial.Major;

    private static bool TooLarge(string token, out string? error)
    {
        error = $"'{token}' has no upper bound: {int.MaxValue} is the largest version number.";
        return false;
    }

    private static void AddUpperInclusive(List<Comparator> result, Partial high)
    {
        if (high.IsComplete)
            result.Add(new Comparator(Op.LessOrEqual, high.Floor()));
        else if (high.Major is not null)
            AddUpperExclusiveOfPartial(result, high);
    }

    private static void AddUpperExclusiveOfPartial(List<Comparator> result, Partial partial)
    {
        if (partial.Major is null)
            return;
        result.Add(new Comparator(Op.Less, partial.Minor is null
            ? CeilingMajor(partial.Major.Value)
            : CeilingMinor(partial.Major.Value, partial.Minor.Value)));
    }

    private static FletSemanticVersion CeilingMajor(int major) => Version(major + 1, 0, 0, "0");

    private static FletSemanticVersion CeilingMinor(int major, int minor) => Version(major, minor + 1, 0, "0");

    private static FletSemanticVersion CeilingPatch(int major, int minor, int patch) =>
        Version(major, minor, patch + 1, "0");

    private static FletSemanticVersion Version(int major, int minor, int patch, string? prerelease = null)
    {
        string text = string.Create(CultureInfo.InvariantCulture, $"{major}.{minor}.{patch}") +
            (prerelease is null ? "" : "-" + prerelease);
        // Built from parsed numbers, plus one only below int.MaxValue (TryAddComparators refuses the rest), and a
        // fixed prerelease tag, the text is always a version.
        return FletSemanticVersion.TryParse(text, out FletSemanticVersion version)
            ? version
            : throw new InvalidOperationException($"'{text}' is not a version.");
    }

    private static bool TryParsePartial(string text, out Partial partial, out string? error)
    {
        partial = default;
        error = null;
        if (text.Length == 0)
        {
            error = "A version is missing after the operator.";
            return false;
        }
        if (text[0] is 'v' or 'V')
            text = text[1..];

        string core = text;
        string? suffix = null;
        int suffixStart = text.IndexOfAny(['-', '+']);
        if (suffixStart >= 0)
        {
            core = text[..suffixStart];
            suffix = text[suffixStart..];
        }

        string[] parts = core.Split('.');
        if (parts.Length is < 1 or > 3)
        {
            error = $"'{text}' is not a version.";
            return false;
        }

        int?[] numbers = new int?[3];
        bool wildcardSeen = false;
        for (int index = 0; index < parts.Length; index++)
        {
            string part = parts[index];
            if (part is "x" or "X" or "*")
            {
                wildcardSeen = true;
                continue;
            }
            if (wildcardSeen || part.Length == 0 || !part.All(char.IsAsciiDigit) ||
                (part.Length > 1 && part[0] == '0') ||
                !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                error = $"'{text}' is not a version.";
                return false;
            }
            numbers[index] = number;
        }

        if (suffix is not null)
        {
            if (numbers[2] is null)
            {
                error = $"'{text}': a prerelease or build suffix needs a full major.minor.patch version.";
                return false;
            }
            if (!FletSemanticVersion.TryParse(text, out FletSemanticVersion full))
            {
                error = $"'{text}' is not a valid SemVer version.";
                return false;
            }
            partial = new Partial(numbers[0], numbers[1], numbers[2], full);
            return true;
        }

        partial = new Partial(numbers[0], numbers[1], numbers[2], null);
        return true;
    }

    private readonly record struct Partial(int? Major, int? Minor, int? Patch, FletSemanticVersion? Full)
    {
        public bool IsComplete => Major is not null && Minor is not null && Patch is not null;

        public FletSemanticVersion Floor() => Full ?? Version(Major ?? 0, Minor ?? 0, Patch ?? 0);
    }

    private enum Op : byte
    {
        Equal,
        Greater,
        GreaterOrEqual,
        Less,
        LessOrEqual
    }

    private readonly record struct Comparator(Op Operator, FletSemanticVersion Version)
    {
        public bool Matches(FletSemanticVersion candidate)
        {
            int comparison = candidate.CompareTo(Version);
            return Operator switch
            {
                Op.Equal => comparison == 0,
                Op.Greater => comparison > 0,
                Op.GreaterOrEqual => comparison >= 0,
                Op.Less => comparison < 0,
                _ => comparison <= 0
            };
        }
    }
}
