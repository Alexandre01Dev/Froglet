using System.Globalization;

public record Pet(string Name, int Legs);
public enum Size { Small, Large }
public class Box { public object? Inside { get; set; } }

public class AlarmArgs(int level) : EventArgs { public int Level => level; }

public class Alarm
{
    public event EventHandler<AlarmArgs>? Rang;
    public event EventHandler? Stopped;
    public void Ring(int level) => Rang?.Invoke(this, new AlarmArgs(level));
    public void Stop() => Stopped?.Invoke(this, EventArgs.Empty);
}

public static class Anything
{
    public static string Kind(object? value) => value switch
    {
        null => "null",
        IDictionary<string, object?> map => "map of " + string.Join(",", map.Select(entry => entry.Key + "=" + Kind(entry.Value))),
        List<object?> list => "list of " + string.Join(",", list.Select(Kind)),
        IFormattable number and not Enum => number.GetType().Name + " " + number.ToString(null, CultureInfo.InvariantCulture),
        _ => value.GetType().Name + " " + value
    };
    public static object? Same(object? value) => value;
    public static string Named(string name, object? value = null) => name + " " + Kind(value);
    public static string Old(string name = null, List<int> all = null) => (name ?? "nobody") + " " + (all?.Count ?? -1);
    public static object[] Many() => [1, 2.5, "three", true, 'c', new Pet("Rex", 4), Size.Large, new List<int> { 1, 2 }, new Dictionary<string, int> { ["a"] = 1 }, new DateTime(2026, 1, 2)];
    public static object Strange() => new System.Text.StringBuilder("x");
    public static string Told(Exception failure) => failure.GetType().Name + ": " + failure.Message;
    public static Exception Failure() => new InvalidOperationException("kept, not thrown");
    public static string Format(string format, params object?[] values) => string.Format(CultureInfo.InvariantCulture, format, values);

    // What C# prints comes out in its place.
    public static void Print(string text) => Console.WriteLine("C# says " + text);
    public static void Part(char letter) => Console.Write(letter);

    [Obsolete("Gone.", true)]
    public static int Gone() => 1;
}
