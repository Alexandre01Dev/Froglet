// The less usual collections and declarations, and what other files open for this one.
#if NET10_0_OR_GREATER && !DEBUG
public record struct Spot(int X, int Y) { public readonly int Sum => X + Y; }
#else
public record struct Spot(string Wrong);
#endif

public sealed class Later : IAsyncDisposable
{
    public static int Closed { get; private set; }
    public async ValueTask DisposeAsync() { await Task.Delay(1); Closed++; }
}

public static class More
{
    public static SortedDictionary<string, int> Sorted(SortedDictionary<string, int> map) { map["a"] = 0; return map; }
    public static ConcurrentDictionary<int, string> Both(ConcurrentDictionary<int, string> map) => map;
    public static IDictionary<string, List<int>> Nested(IDictionary<string, List<int>> map) { map["new"] = [1]; return map; }
    public static IReadOnlyDictionary<string, int?> Holes() => new Dictionary<string, int?> { ["none"] = null, ["one"] = 1 };
    public static ReadOnlyCollection<int> Read(ReadOnlyCollection<int> all) => all;
    public static LinkedList<string> Linked(LinkedList<string> all) { all.AddFirst("first"); return all; }
    public static ObservableCollection<double> Seen(ObservableCollection<double> all) { all.Add(0.5); return all; }
    public static ICollection<bool> Answers(ICollection<bool> all) { all.Add(true); return all; }
    public static int[] Converted(int[] all, Converter<int, int> by) => Array.ConvertAll(all, by);
    public static nint Address(nint x) => x + 1;
    public static nuint Size(nuint x) => x;
    public static dynamic Same(dynamic x) => x;
    public static async Task<dynamic?> Soon(dynamic? x) { await Task.Yield(); return x; }
    public static Spot Move(Spot spot) => spot with { X = spot.X + 1 };
    public static Count Counted(Count x) => x * 2;
}
