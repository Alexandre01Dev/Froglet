using System.Globalization;

// What frog reads of a C# file is what the C# compiler makes of it, and a value that crosses comes back as it was.
public static class Exact
{
    public const int Sign = 1 << 31;
    public const int Low = 1 << 33;
    public const int Wide = int.MaxValue << 1;
    public const int Back = 1 << 31 >> 31;
    public const uint High = 1u << 31;
    public const long Far = 1L << 33;
    public const int Mask = ~0 & -16;
    public const long Sum = int.MaxValue + 1L;
    public const long Beyond = Far << 2;
    public const int Port = Ports.Base + 1;
    public const float Step = 0.1f;
    public static bool Has(int x) => (x & Sign) != 0;
    public static string All() => string.Join(" ", Sign, Low, Wide, Back, High, Far, Mask, Sum, Beyond, Port);
    public static bool IsStep(float x) => x == Step;
    public static int Shift(int by = 1 << 33) => by;

    public static Status Last() => Status.TooMany;
    public static bool IsLast(Status s) => s == Status.RateLimited;

    public static Price MakePrice(double amount) => new(amount);
    public static string Show(Price price) => price.Amount.ToString("F2", CultureInfo.InvariantCulture);
    public static Rounded MakeRounded(double value) => new(value);
    public static string ShowRounded(Rounded rounded) => rounded.Value.ToString("F2", CultureInfo.InvariantCulture);
    public static Spot MakeSpot() => new(1, 2);
    public static string ShowSpot(Spot spot) => $"{spot.X},{spot.Y}";
    public static Named MakeNamed() => new("a");
    public static Span Longer(Span span) => new(span.From, span.To + "!");
}

public static class Ports { public const int Base = 8000; }

public enum Status { Ok = 200, Moved = 301, MovedPermanently = 301, TooMany = 429, RateLimited = TooMany, Last }

// Their constructors make another value of what they are given: objects.
public record Price(double Amount) { public double Amount { get; init; } = Amount * 1.2; }
public readonly struct Rounded { public readonly double Value; public Rounded(double value) { Value = value * 2; } }
// Theirs do not: records.
public readonly struct Spot { public readonly int X; public readonly int Y; public Spot(int x, int y) => (X, Y) = (x, y); }
public readonly struct Span
{
    public readonly int From;
    public readonly string To;
    public Span(int from, string to)
    {
        if (from < 0) { throw new ArgumentOutOfRangeException(nameof(from)); }
        ArgumentNullException.ThrowIfNull(to);
        this.From = from;
        To = to ?? throw new ArgumentNullException(nameof(to));
    }
}
public record Named(string Name) { public string Name { get; init; } = Name ?? throw new ArgumentNullException(nameof(Name)); }
