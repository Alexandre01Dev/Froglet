using System.Collections.Immutable;
using System.Text;
using Cents = System.Int64;

namespace Froglet.Tests;

/// <summary>A place, and what is there.</summary>
/// <param name="X">To the right.</param>
/// <param name="Y">Up.</param>
public record Place(double X, double Y)
{
    /// <summary>What is written there.</summary>
    public string? Label { get; init; }

    /// <summary>How far it is from <paramref name="other"/>.</summary>
    public double Distance(Place other) => Math.Sqrt(Math.Pow(X - other.X, 2) + Math.Pow(Y - other.Y, 2));

    public bool IsOrigin => X == 0 && Y == 0;

    public static Place Origin() => new(0, 0);
}

public readonly struct Range
{
    public readonly int From;
    public readonly int To;

    public Range(int from, int to)
    {
        if (from > to) throw new ArgumentOutOfRangeException(nameof(from), "it goes backward");
        From = from;
        To = to;
    }

    public static Range operator +(Range a, Range b) { return new(a.From + b.From, a.To + b.To); }
    public static implicit operator int(Range range) { return range.To - range.From; }
    public static Range Twice(Range range) => range + range;
}

public struct Mark { public char Letter; public List<int> At { get; set; } }

/// <summary>How a day is.</summary>
public enum Sky { Clear, Cloudy = 10, Rain, Sunny = Clear }

[Flags]
public enum Rights : byte { None, Read, Write, Run = 1 << 2, All = Read | Write | Run }

public record Report(Sky Sky, Place? Where, Dictionary<string, Range> Ranges, int[] Numbers);

public static class Values
{
    // Numbers and texts.
    public const int Limit = 1_000;
    public const double Half = .5;
    public const double Billion = 1.5e9;
    public const double Tiny = 12.5E-3;
    public const double Huge_ = 1e300;
    public const string Quote = "a \"quoted\" ${text}\n";
    public const long Largest = long.MaxValue;
    public static readonly string Built = "built";
    public static readonly Dictionary<string, int> Ages = new Dictionary<string, int>(StringComparer.Ordinal) { ["Ada"] = 36 };
    public static int Low = 1 < 2 ? 3 : 4, High = 5;
    public static int Counter { get; set; } = 7;

    public static sbyte Small(sbyte x) => (sbyte)-x;
    public static byte Byte(byte x) => (byte)(255 - x);
    public static ushort Short(ushort x) => x;
    public static uint Unsigned(uint x) => x;
    public static ulong Huge(bool big) => big ? ulong.MaxValue : 5;
    public static long Long(long x) => x;
    public static float Single(float x) => x / 3;
    public static decimal Price(decimal x) => x * 1.1m;
    public static char Next(char c) => (char)(c + 1);
    public static bool Not(bool b) => !b;
    public static Cents Double(Cents c) => c * 2;
    public static string Text(string text) => text;
    public static int Length(string text) => text.Length;
    public static string Broken() => "a\uD83Db";
    public static string Zero() => "a\0b";

    // What may not be there.
    public static string? Maybe(string? text) => text?.ToUpperInvariant();
    public static int? Add(int? a, int? b) => a + b;
    public static string Lies() => null!;
    public static List<string?> Holes(List<string?> texts) { texts.Add(null); return texts; }
    public static List<string> Lying() => ["a", null!];

    // Lists, sets and maps.
    public static int[] Sorted(int[] numbers) { Array.Sort(numbers); return numbers; }
    public static double Sum(IEnumerable<double> numbers) => numbers.Sum();
    public static byte[] Reverse(byte[] bytes) { Array.Reverse(bytes); return bytes; }
    public static IEnumerable<string> Lines(string text) { foreach (var line in text.Split('\n')) yield return line; }
    public static Dictionary<string, List<int>> Index(IReadOnlyList<string> words)
    {
        Dictionary<string, List<int>> index = [];
        for (int k = 0; k < words.Count; k++)
        {
            if (!index.TryGetValue(words[k], out var at)) index[words[k]] = at = [];
            at.Add(k);
        }
        return index;
    }
    public static HashSet<int> Common(HashSet<int> a, ISet<int> b) { a.IntersectWith(b); return a; }
    public static ImmutableArray<string> Fixed(ImmutableList<string> texts) => [.. texts];
    public static int[][] Table(int size) => Enumerable.Range(1, size).Select(a => Enumerable.Range(1, size).Select(b => a * b).ToArray()).ToArray();
    public static Queue<int> Turns(Queue<int> turns) { turns.Enqueue(turns.Dequeue()); return turns; }

    // Records, enums, tuples.
    public static Place Move(Place place, double by) => place with { X = place.X + by };
    public static Range Widen(Range range) => new(range.From - 1, range.To + 1);
    public static Mark Marked(Mark mark) { mark.At.Add(0); return mark; }
    public static Sky After(Sky sky) => sky switch { Sky.Clear => Sky.Cloudy, Sky.Cloudy => Sky.Rain, _ => Sky.Clear };
    public static Sky Unknown() => (Sky)99;
    public static Rights Grant(Rights rights, Rights more = Rights.Read) => rights | more;
    public static Report Full(Report report) => report with { Numbers = [.. report.Numbers, 4] };
    public static (string Name, int Age) Oldest(List<(string Name, int Age)> people) => people.MaxBy(person => person.Age);
    public static (int, string) Pair() => (1, "one");

    // Times and identifiers.
    public static DateTime Later(DateTime time, TimeSpan by) => time + by;
    public static DateOnly Day(DateTimeOffset time) => DateOnly.FromDateTime(time.DateTime);
    public static TimeSpan Between(TimeOnly from, TimeOnly to) => to - from;
    public static Guid Same(Guid id) => id;
    public static string Host(Uri address) => address.Host;

    // What a call changes, what it may leave out.
    public static bool TryParse(string text, out int value) => int.TryParse(text, out value);
    public static void Swap(ref string a, ref string b) => (a, b) = (b, a);
    public static string Options(string text, int times = 2, string? end = null, Sky sky = Sky.Rain, double size = 1, bool loud = false, IFormatProvider? format = null, char sign = '!') =>
        string.Concat(Enumerable.Repeat(loud ? text.ToUpperInvariant() : text, times)) + end + sky + size.ToString(format ?? System.Globalization.CultureInfo.InvariantCulture) + sign;

    // One name for several.
    public static string Show(string text) => "text " + text;
    public static string Show(int number) => "int " + number;
    public static string Show(double number) => "double " + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static string Show(bool flag) => "bool " + flag;
    public static string Show(int[] numbers) => "numbers " + numbers.Length;
    public static string Show(Place place) => "place " + place.X;
    public static string Show(string text, int number) => "both " + text + number;
    public static string Show(int number, params string[] more) => "more " + number + string.Join(",", more);

    // Bodies and constraints that the reader goes past.
    public static T Greatest<T>(T a, T b) where T : IComparable<T> { if (a.CompareTo(b) > 0) { return a; } return b; }
    public static int Past(Func<int, int> f) { Func<int, int> g = x => { return f(x); }; return g(1) switch { 1 => 10, var other => other }; }
    public static int Last { get { return 9; } }

    // What stays in C#.
    public static Span<int> Slice(int[] numbers) => numbers;
    public static T Any<T>(T value) => value;
    public static unsafe int Raw(int* at) => *at;
    public static int[,] Grid() => new int[2, 2];
    public static StringBuilder Builder() => new();
    internal static int Hidden() => 1;
}
