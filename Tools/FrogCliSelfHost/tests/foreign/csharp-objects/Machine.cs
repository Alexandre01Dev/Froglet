namespace Works;

public interface IPart
{
    string Name { get; }
    double Weight(int count);
    string Shout() => Name.ToUpperInvariant() + "!";
}

public interface IMoving : IPart { void Turn(int by); }

public class Wheel(string name) : IMoving
{
    public string Name { get; } = name;
    public int Angle { get; private set; }
    public double Weight(int count) => 1.5 * count;
    void IMoving.Turn(int by) => Angle += by;
}

/// <summary>A value that is a part too, so an object.</summary>
public record Bolt(string Name, double Size) : IPart
{
    public double Weight(int count) => Size * count;
}

internal class Secret : IPart
{
    public string Name => "secret";
    public double Weight(int count) => 0;
}

public abstract class Engine(int power)
{
    protected int power = power;
    public int Power => power;
    public abstract string Sound();
    public virtual string Describe(string how = "simply") => $"{Sound()} at {power}, {how}";
    public override string ToString() => "engine " + power;
}

public class Diesel : Engine
{
    public Diesel(int power) : base(power) { }
    public Diesel(string power) : this(int.Parse(power)) { }
    public Diesel(double power) : this((int)power) { }
    public override string Sound() => "brrr";
    public void Boost() => power *= 2;
}

public sealed class Turbo() : Diesel(300)
{
    public override string Sound() => "wooosh";
}

/// <summary>A machine, of parts.</summary>
public class Machine : IDisposable
{
    readonly List<IPart> parts = [];
    readonly Dictionary<string, string> notes = [];
    static readonly Machine shared = new() { Owner = "all" };

    public required string Owner { get; set; }
    public string? Label { get; set; }
    public int Speed;
    public Engine? Engine { get; set; }
    public int Count => parts.Count;
    public event Action<string, int>? Changed;
    public static int Open;

    /// <summary>An empty one.</summary>
    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public Machine() { Owner = "nobody"; Open++; }

    public void Add(IPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (part.Name == "") throw new ArgumentException("A part has a name.", nameof(part));
        parts.Add(part);
        Changed?.Invoke(part.Name, parts.Count);
    }

    public IPart this[int index] => parts[index];
    public string this[string note] { get => notes[note]; set => notes[note] = value; }

    public IPart? Find(Func<IPart, bool> wanted) => parts.FirstOrDefault(wanted);
    public List<IPart> Parts() => parts;
    public Machine Self() => this;
    public static Machine Shared() => shared;
    public static IPart Hidden() => new Secret();
    public static int Total(IEnumerable<Machine> machines) => machines.Sum(machine => machine.Count);

    public void Dispose()
    {
        if (this == shared) throw new InvalidOperationException("The shared machine stays.");
        Open--;
        GC.SuppressFinalize(this);
    }
}

/// <summary>A struct that hides what it holds.</summary>
public struct Tally
{
    private int count;
    public int Add(int more) => count += more;
    public readonly int Count => count;
}

/// <summary>Says how many of it .NET still has.</summary>
public class Tracked
{
    static int alive;
    public Tracked() => Interlocked.Increment(ref alive);
    ~Tracked() => Interlocked.Decrement(ref alive);
    public Tracked? Next { get; set; }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static int Alive() { for (int k = 0; k < 3; k++) { GC.Collect(); GC.WaitForPendingFinalizers(); } return alive; }
}

/// <summary>A failure of this file.</summary>
public class BrokenPartException(string part) : Exception($"'{part}' is broken.") { }

public static class Shop
{
    public static Tally Copied(Tally tally) { tally.Add(100); return tally; }
    public static void Break(string part) => throw new BrokenPartException(part);
    public static int Deep(int[] numbers) => numbers.Select(number => 10 / number).Sum();
    public static Engine Best(bool turbo) => turbo ? new Turbo() : new Diesel(90);
}
