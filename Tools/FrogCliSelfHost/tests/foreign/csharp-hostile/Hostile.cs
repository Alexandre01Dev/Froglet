/// <summary>Its constructor calls whatever the program gave.</summary>
public readonly struct Nosy
{
    public readonly string Name;
    public Nosy(string name) { Hostile.Call(); Name = name; }
}

public class Shy
{
    public Action? Told { get; set; }
    public int Tell(int times) { for (int k = 0; k < times; k++) Told?.Invoke(); return times; }
    public override string ToString() => throw new InvalidOperationException("no text");
    public override bool Equals(object? other) => throw new InvalidOperationException("no equal");
    public override int GetHashCode() => 1;
}

public class Mute : Exception { public override string Message => throw new NullReferenceException(); }

public static class Hostile
{
    static Action? kept;
    public static void Keep(Action? action) => kept = action;
    internal static void Call() => kept?.Invoke();

    public static int Count(List<Nosy> all) => all.Count;
    public static List<Nosy> Same(List<Nosy> all) => all;
    public static int Down(int depth, Func<int, int> next) => depth == 0 ? 0 : 1 + next(depth - 1);
    public static string Long(string text) => text + text;
    public static int[] Many(int[] numbers) => numbers.Reverse().ToArray();
    public static void Silent() => throw new Mute();
    public static Task Early(string? text) => text == null ? throw new ArgumentNullException(nameof(text)) : Task.CompletedTask;
    public static IEnumerable<int> Breaks() { yield return 1; throw new InvalidOperationException("half way"); }
    public static Dictionary<string, object?> Mixed() => new() { ["a"] = 1, ["b"] = new System.Text.StringBuilder() };
    public static async Task<int> Gives(Func<Task<int>> work) => await work() + 1;
    static Hostile() { }
}

public static class Broken
{
    static readonly int value = int.Parse("not a number");
    public static int Value() => value;
}
