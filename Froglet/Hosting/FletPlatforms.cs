namespace Froglet.Hosting;

/// <summary>
/// A set of (target, platform) pairs (FROGLET_SPEC.md §15.4.1, §15.4.16), held as one bit per pair of
/// <see cref="FletPlatforms.Slots"/>: the native target on <c>windows</c>, <c>macos</c>, <c>linux</c>, <c>android</c>,
/// <c>ios</c>; <c>web</c>; the jvm target on <c>windows</c>, <c>macos</c>, <c>linux</c>. A native or web pair is named
/// by its platform alone (<c>linux</c>), a jvm pair <c>jvm:linux</c>. It is what the <c>platforms</c> and
/// <c>targets</c> lines target, what <c>@platform(...)</c> and <c>@target(...)</c> or a <c>when</c> arm cover, and
/// where a declaration is available.
/// </summary>
public readonly record struct FletPlatformSet(int Mask)
{
    /// <summary>No platform.</summary>
    public static FletPlatformSet Empty => default;

    /// <summary>Every platform.</summary>
    public static FletPlatformSet All => new((1 << FletPlatforms.Count) - 1);

    /// <summary>The set holding only <paramref name="platform"/>, a pair of <see cref="FletPlatforms.Slots"/>.</summary>
    public static FletPlatformSet Of(string platform) => new(1 << FletPlatforms.IndexOf(platform));

    /// <summary>Whether the set is empty.</summary>
    public bool IsEmpty => Mask == 0;

    /// <summary>How many platforms the set holds.</summary>
    public int Count => System.Numerics.BitOperations.PopCount((uint)Mask);

    /// <summary>Whether the set holds <paramref name="platform"/>, a pair of <see cref="FletPlatforms.Slots"/>.</summary>
    public bool Contains(string platform)
    {
        int index = FletPlatforms.IndexOf(platform);
        return index >= 0 && (Mask & (1 << index)) != 0;
    }

    /// <summary>Whether every platform of <paramref name="other"/> is in this set.</summary>
    public bool ContainsAll(FletPlatformSet other) => (other.Mask & ~Mask) == 0;

    /// <summary>Whether the two sets share a platform.</summary>
    public bool Overlaps(FletPlatformSet other) => (Mask & other.Mask) != 0;

    public FletPlatformSet Union(FletPlatformSet other) => new(Mask | other.Mask);

    public FletPlatformSet Intersect(FletPlatformSet other) => new(Mask & other.Mask);

    public FletPlatformSet Except(FletPlatformSet other) => new(Mask & ~other.Mask);

    /// <summary>The pairs of the set, in the order of <see cref="FletPlatforms.Slots"/>.</summary>
    public IEnumerable<string> Names
    {
        get
        {
            for (int index = 0; index < FletPlatforms.Count; index++)
            {
                if ((Mask & (1 << index)) != 0)
                    yield return FletPlatforms.Slots[index];
            }
        }
    }

    /// <summary>
    /// The pairs, comma-separated in the canonical order, as people read them: a platform's name for its native pair,
    /// standing also for its jvm pair (<c>windows</c> for both), and <c>jvm:windows</c> only for a jvm pair alone.
    /// </summary>
    public override string ToString()
    {
        FletPlatformSet set = this;
        return string.Join(", ", Names.Where(name =>
            FletPlatforms.TargetOfSlot(name) != FletPlatforms.Jvm || !set.Contains(FletPlatforms.PlatformOfSlot(name))));
    }
}

/// <summary>
/// The platform names of FROGLET_SPEC.md §15.4.1: the six platforms, the families that group them, and
/// <c>native</c>.
/// <code>
/// by device:  desktop = windows, macos, linux     mobile = android, ios
/// by kernel:  unix = linux, macos, android, ios   apple = macos, ios
/// native = every platform but web                 web
/// </code>
/// The families overlap, as Kotlin's hierarchical source sets do (<c>appleMain</c>, <c>nativeMain</c>): a name is
/// more precise than another when the platforms it stands for are a strict part of the other's (<c>ios</c> is more
/// precise than <c>apple</c>, which is more precise than <c>unix</c>); two names that cover a platform and neither of
/// which is part of the other (<c>apple</c> and <c>mobile</c> on ios) are ambiguous. The names are not keywords: the
/// compiler recognizes them only where §15.4 uses them. Each family's name is written once, here.
/// </summary>
/// <example>
/// <code>
/// FletPlatforms.Expand("apple").ToString()                  // "macos, ios"
/// FletPlatforms.Covers("unix", "android")                    // true
/// FletPlatforms.IsMorePrecise(FletPlatforms.Expand("apple"),
///                             FletPlatforms.Expand("unix"))  // true: on macOS an @platform(apple) variant wins
/// FletPlatforms.Suggest("macOS")                             // "macos"
/// FletPlatforms.ResolveSourceFile("greeter.flet", "android") // "greeter.android.flet", when that file exists
/// </code>
/// </example>
public static class FletPlatforms
{
    /// <summary>The family of the desktop systems: windows, macos, linux.</summary>
    public const string Desktop = "desktop";

    /// <summary>The family of the phone and tablet systems: android, ios.</summary>
    public const string Mobile = "mobile";

    /// <summary>The family of Apple's kernel: macos, ios.</summary>
    public const string Apple = "apple";

    /// <summary>The family of the Unix kernels: linux, macos, android, ios (android is not linux).</summary>
    public const string Unix = "unix";

    /// <summary>Every platform but the web.</summary>
    public const string Native = "native";

    /// <summary>The platforms, in the canonical order diagnostics list them in.</summary>
    public static IReadOnlyList<string> Platforms { get; } = ["windows", "macos", "linux", "android", "ios", "web"];

    /// <summary>The jvm target (FROGLET_SPEC.md §15.4.16): JVM class files, on the desktop systems.</summary>
    public const string Jvm = "jvm";

    /// <summary>The web target, also the name of its only platform.</summary>
    public const string Web = "web";

    /// <summary>The targets of §15.4.16: <c>native</c>, <c>web</c>, <c>jvm</c>.</summary>
    public static IReadOnlyList<string> Targets { get; } = [Native, Web, Jvm];

    /// <summary>
    /// The (target, platform) pairs a program is selected for, in canonical order: a native or web pair is named by
    /// its platform (the names of §15.4.1 before targets were an axis), a jvm pair <c>jvm:&lt;platform&gt;</c>.
    /// </summary>
    public static IReadOnlyList<string> Slots { get; } =
        ["windows", "macos", "linux", "android", "ios", "web", "jvm:windows", "jvm:macos", "jvm:linux"];

    /// <summary>The families, by device then by kernel.</summary>
    public static IReadOnlyList<string> Families { get; } = [Desktop, Mobile, Apple, Unix];

    /// <summary>The names of the device's form that are not platform names: decided at run time.</summary>
    public static IReadOnlyList<string> FormNames { get; } = ["tablet"];

    /// <summary>How many (target, platform) pairs there are: the bits of a <see cref="FletPlatformSet"/>.</summary>
    public const int Count = 9;

    /// <summary>The level of a platform name.</summary>
    public const int PlatformLevel = 3;

    /// <summary>The level of a family name.</summary>
    public const int FamilyLevel = 2;

    /// <summary>The level of <c>native</c>.</summary>
    public const int TargetLevel = 1;

    private static readonly Dictionary<string, (int Level, FletPlatformSet Set)> Names = new(StringComparer.Ordinal)
    {
        // A platform stands for itself on every target that runs on it (bits 6 to 8 are the jvm's).
        ["windows"] = (PlatformLevel, new FletPlatformSet(0b001_000001)),
        ["macos"] = (PlatformLevel, new FletPlatformSet(0b010_000010)),
        ["linux"] = (PlatformLevel, new FletPlatformSet(0b100_000100)),
        ["android"] = (PlatformLevel, new FletPlatformSet(0b000_001000)),
        ["ios"] = (PlatformLevel, new FletPlatformSet(0b000_010000)),
        ["web"] = (PlatformLevel, new FletPlatformSet(0b000_100000)),
        [Desktop] = (FamilyLevel, new FletPlatformSet(0b111_000111)),
        [Mobile] = (FamilyLevel, new FletPlatformSet(0b000_011000)),
        [Apple] = (FamilyLevel, new FletPlatformSet(0b010_010010)),
        [Unix] = (FamilyLevel, new FletPlatformSet(0b110_011110)),
        [Native] = (TargetLevel, new FletPlatformSet(0b111_011111))
    };

    // What a target name stands for in @target, when target, a 'targets' line and a 'target' header (§15.4.16):
    // that target on each of its platforms. As a platform name, 'native' keeps its meaning above (every platform but
    // web, whatever the target).
    private static readonly Dictionary<string, FletPlatformSet> TargetSets = new(StringComparer.Ordinal)
    {
        [Native] = new FletPlatformSet(0b000_011111),
        [Web] = new FletPlatformSet(0b000_100000),
        [Jvm] = new FletPlatformSet(0b111_000000)
    };

    // The spellings people reach for first; the edit distance finds the rest.
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["macOS"] = "macos",
        ["mac"] = "macos",
        ["osx"] = "macos",
        ["darwin"] = Apple,
        ["posix"] = Unix,
        ["win"] = "windows",
        ["win32"] = "windows",
        ["win64"] = "windows",
        ["iphone"] = "ios",
        ["ipad"] = "ios",
        ["iphoneos"] = "ios",
        ["droid"] = "android",
        ["phone"] = Mobile,
        ["tablet"] = Mobile,
        ["pc"] = Desktop,
        ["browser"] = "web",
        ["wasm"] = "web",
        ["js"] = "web"
    };

    /// <summary>Whether <paramref name="name"/> is a name of §15.4.1, of any level.</summary>
    public static bool IsName(string name) => Names.ContainsKey(name);

    /// <summary>Whether <paramref name="name"/> is a platform (level 3): one of <see cref="Platforms"/>, not a pair.</summary>
    public static bool IsPlatform(string name) => Platforms.Contains(name, StringComparer.Ordinal);

    /// <summary>Whether <paramref name="name"/> names a form of the device that is no platform name (<c>tablet</c>).</summary>
    public static bool IsFormName(string name) => FormNames.Contains(name, StringComparer.Ordinal);

    /// <summary>The index of a pair in <see cref="Slots"/> (a platform name is its native or web pair), or -1.</summary>
    public static int IndexOf(string platform)
    {
        for (int index = 0; index < Count; index++)
        {
            if (string.Equals(Slots[index], platform, StringComparison.Ordinal))
                return index;
        }
        return -1;
    }

    /// <summary>Whether <paramref name="name"/> is a target of §15.4.16: <c>native</c>, <c>web</c> or <c>jvm</c>.</summary>
    public static bool IsTargetName(string name) => TargetSets.ContainsKey(name);

    /// <summary>The pairs a target name stands for; empty for a name that is not a target.</summary>
    public static FletPlatformSet ExpandTarget(string name) =>
        TargetSets.TryGetValue(name, out FletPlatformSet set) ? set : FletPlatformSet.Empty;

    /// <summary>The pairs several target names stand for together.</summary>
    public static FletPlatformSet ExpandTargets(IEnumerable<string> names)
    {
        FletPlatformSet set = FletPlatformSet.Empty;
        foreach (string name in names)
            set = set.Union(ExpandTarget(name));
        return set;
    }

    /// <summary>
    /// The pair a compilation for <paramref name="target"/> on <paramref name="platform"/> is selected for:
    /// <c>jvm:linux</c> for the jvm, the platform itself otherwise (the web target's platform is <c>web</c>).
    /// </summary>
    public static string SlotOf(string target, string platform)
    {
        if (string.Equals(target, Web, StringComparison.Ordinal))
            return Web;
        if (string.Equals(target, Jvm, StringComparison.Ordinal))
            return Jvm + ":" + (string.Equals(platform, Web, StringComparison.Ordinal) ? "linux" : platform);
        return platform;
    }

    /// <summary>The platform of a pair: <c>linux</c> for <c>jvm:linux</c>.</summary>
    public static string PlatformOfSlot(string slot)
    {
        int colon = slot.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? slot : slot[(colon + 1)..];
    }

    /// <summary>The target of a pair: <c>jvm</c> for <c>jvm:linux</c>, <c>web</c> for web, else <c>native</c>.</summary>
    public static string TargetOfSlot(string slot)
    {
        int colon = slot.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
            return slot[..colon];
        return string.Equals(slot, Web, StringComparison.Ordinal) ? Web : Native;
    }

    /// <summary>
    /// How precisely some target names cover <paramref name="slot"/>: the pairs of the smallest of them that stands for
    /// it, or the empty set when none does (as <see cref="CoverSet"/> for platform names).
    /// </summary>
    public static FletPlatformSet TargetCoverSet(IEnumerable<string> names, string slot)
    {
        FletPlatformSet best = FletPlatformSet.Empty;
        foreach (string name in names)
        {
            FletPlatformSet set = ExpandTarget(name);
            if (!set.Contains(slot))
                continue;
            if (best.IsEmpty || set.Count < best.Count || (set.Count == best.Count && set.Mask < best.Mask))
                best = set;
        }
        return best;
    }

    /// <summary>What an unknown name in place of a target name gets told (FLET4101).</summary>
    public static string UnknownTargetMessage(string name)
    {
        string? suggestion = Nearest(name, TargetSets.Keys, maximumDistance: Math.Max(1, name.Length / 3));
        if (string.Equals(name, "c", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "llvm", StringComparison.OrdinalIgnoreCase))
            suggestion = Native;
        else if (string.Equals(name, "java", StringComparison.OrdinalIgnoreCase))
            suggestion = Jvm;
        else if (string.Equals(name, "js", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "browser", StringComparison.OrdinalIgnoreCase))
            suggestion = Web;
        return suggestion is null
            ? $"'{name}' is not a target name: use {Native}, {Web} or {Jvm}."
            : $"'{name}' is not a target name; did you mean '{suggestion}'?";
    }

    /// <summary>The level of a name: 3 a platform, 2 a family, 1 <c>native</c>; 0 for anything else.</summary>
    public static int Level(string name) => Names.TryGetValue(name, out (int Level, FletPlatformSet Set) entry) ? entry.Level : 0;

    /// <summary>The platforms a name stands for; empty for a name that is not one of §15.4.1.</summary>
    public static FletPlatformSet Expand(string name) =>
        Names.TryGetValue(name, out (int Level, FletPlatformSet Set) entry) ? entry.Set : FletPlatformSet.Empty;

    /// <summary>The platforms several names stand for together.</summary>
    public static FletPlatformSet Expand(IEnumerable<string> names)
    {
        FletPlatformSet set = FletPlatformSet.Empty;
        foreach (string name in names)
            set = set.Union(Expand(name));
        return set;
    }

    /// <summary>Whether <paramref name="name"/> stands for <paramref name="platform"/>.</summary>
    public static bool Covers(string name, string platform) => Expand(name).Contains(platform);

    /// <summary>
    /// How precisely some of <paramref name="names"/> cover <paramref name="platform"/>: the platforms of the most
    /// precise of them that stands for it (of two that are not part of each other, the one with fewer platforms, then
    /// the first in canonical order), or the empty set when none does. A smaller set is more precise.
    /// </summary>
    public static FletPlatformSet CoverSet(IEnumerable<string> names, string platform)
    {
        FletPlatformSet best = FletPlatformSet.Empty;
        foreach (string name in names)
        {
            FletPlatformSet set = Expand(name);
            if (!set.Contains(platform))
                continue;
            if (best.IsEmpty || set.Count < best.Count || (set.Count == best.Count && set.Mask < best.Mask))
                best = set;
        }
        return best;
    }

    /// <summary>Whether <paramref name="a"/> is more precise than <paramref name="b"/>: a strict part of it.</summary>
    public static bool IsMorePrecise(FletPlatformSet a, FletPlatformSet b) => b.ContainsAll(a) && a != b;

    /// <summary>
    /// Of several candidates covering one platform, by the sets their names cover it with, the most precise: the
    /// candidates whose set no other candidate's set is a strict part of. One set among them is the choice (several
    /// candidates with that one set are equally precise); two or more different sets are an ambiguity.
    /// </summary>
    public static IReadOnlyList<T> MostPrecise<T>(IEnumerable<T> candidates, Func<T, FletPlatformSet> coverSet)
    {
        List<T> all = candidates.Where(candidate => !coverSet(candidate).IsEmpty).ToList();
        return all.Where(candidate => !all.Any(other => IsMorePrecise(coverSet(other), coverSet(candidate)))).ToList();
    }

    /// <summary>
    /// The highest level at which some of <paramref name="names"/> covers <paramref name="platform"/>, or 0 when none
    /// does (3 a platform, 2 a family, 1 <c>native</c>). Selection compares precision (<see cref="CoverSet"/>), not
    /// levels; this says how a name is written.
    /// </summary>
    public static int CoverLevel(IEnumerable<string> names, string platform)
    {
        int best = 0;
        foreach (string name in names)
        {
            if (Covers(name, platform))
                best = Math.Max(best, Level(name));
        }
        return best;
    }

    /// <summary>
    /// The nearest name of §15.4.1 to an unknown one, for a diagnostic: a known alias (<c>macOS</c> → <c>macos</c>,
    /// <c>phone</c> → <c>mobile</c>, <c>browser</c> → <c>web</c>), else the closest name by edit distance, else null.
    /// </summary>
    public static string? Suggest(string unknown)
    {
        ArgumentNullException.ThrowIfNull(unknown);
        if (Aliases.TryGetValue(unknown, out string? alias))
            return alias;
        string lowered = unknown.ToLowerInvariant();
        if (Names.ContainsKey(lowered))
            return lowered;
        return Nearest(unknown, Names.Keys, maximumDistance: Math.Max(1, unknown.Length / 3));
    }

    /// <summary>The closest of <paramref name="candidates"/> to <paramref name="word"/>, within a distance, or null.</summary>
    internal static string? Nearest(string word, IEnumerable<string> candidates, int maximumDistance)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        foreach (string candidate in candidates.Order(StringComparer.Ordinal))
        {
            int distance = EditDistance(word.ToLowerInvariant(), candidate.ToLowerInvariant());
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }
        return bestDistance <= maximumDistance ? best : null;
    }

    /// <summary>The Levenshtein distance between two short words.</summary>
    internal static int EditDistance(string a, string b)
    {
        int[] previous = new int[b.Length + 1];
        int[] current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
            previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int substitution = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(substitution, Math.Min(previous[j] + 1, current[j - 1] + 1));
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }

    /// <summary>
    /// What an unknown or form name in place of a platform name gets told (FLET4101): the form names are decided at
    /// run time, and the family of phone systems is <c>phone</c>.
    /// </summary>
    public static string UnknownNameMessage(string name)
    {
        if (IsFormName(name))
        {
            return $"'{name}' is a form, decided at run time (platform.form()), not a platform: a tablet runs android or " +
                   $"ios, whose family is '{Mobile}'.";
        }
        string? suggestion = Suggest(name);
        return suggestion is null
            ? $"'{name}' is not a platform name: use windows, macos, linux, android, ios, web, {Desktop}, {Mobile}, " +
              $"{Apple}, {Unix} or {Native}."
            : $"'{name}' is not a platform name; did you mean '{suggestion}'?";
    }

    /// <summary>
    /// The file a source module <c>dir/name.flet</c> is read from for <paramref name="platform"/> (FROGLET_SPEC.md
    /// §15.4.4): the existing file whose name covers it most precisely — <c>name.ios.flet</c>, <c>name.apple.flet</c>,
    /// <c>name.mobile.flet</c>, <c>name.native.flet</c> — else <paramref name="path"/> itself. A component file
    /// (<c>name.fletx</c>) is resolved the same way among its own (<c>name.native.fletx</c>).
    /// </summary>
    public static string ResolveSourceFile(string path, string platform)
    {
        // A jvm pair reads the files of its platform: there are no target file suffixes (§15.4.16).
        platform = PlatformOfSlot(platform);
        ArgumentNullException.ThrowIfNull(path);
        string extension = path.EndsWith(".fletx", StringComparison.OrdinalIgnoreCase) ? ".fletx"
            : path.EndsWith(".flet", StringComparison.OrdinalIgnoreCase) ? ".flet"
            : string.Empty;
        if (extension.Length == 0 || !IsPlatform(platform))
            return path;
        string stem = path[..^extension.Length];
        IReadOnlyList<string> best = MostPrecise(
            CoveringNames(platform).Where(name => File.Exists(stem + "." + name + extension)),
            name => Expand(name));
        return best.Count == 0 ? path : stem + "." + best[0] + extension;
    }

    /// <summary>The names covering <paramref name="platform"/>, the most precise first: ios, apple, mobile, unix, native.</summary>
    internal static IEnumerable<string> CoveringNames(string platform) =>
        Names.Where(entry => entry.Value.Set.Contains(PlatformOfSlot(platform)))
            .OrderBy(entry => entry.Value.Set.Count)
            .ThenBy(entry => entry.Value.Set.Mask)
            .Select(entry => entry.Key);

    /// <summary>The target a platform is built for: <see cref="FletBuildTarget.Web"/> for <c>web</c>, else native.</summary>
    public static FletBuildTarget TargetOf(string platform) =>
        string.Equals(platform, "web", StringComparison.Ordinal) ? FletBuildTarget.Web : FletBuildTarget.Native;

    /// <summary>
    /// The platform a compilation is for when the host has not chosen one (§15.4.2): <c>web</c> for the web target,
    /// else the operating system the compiler runs on (<c>linux</c> on a system §15.4.1 does not name).
    /// </summary>
    public static string DefaultFor(FletBuildTarget target)
    {
        if (target == FletBuildTarget.Web)
            return "web";
        string system = StandardLibrary.Platform.StandardPlatformModule.NativeSystem();
        return IsPlatform(system) ? system : "linux";
    }
}
