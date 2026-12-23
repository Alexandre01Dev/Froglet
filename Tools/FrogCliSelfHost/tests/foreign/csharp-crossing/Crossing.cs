// A value that crosses comes back as it was, or is refused with an error that says why.
public static class Crossing
{
    public static bool IsOne(object o) => o is 1;
    public static string TypeOf(object? o) => o?.GetType().Name ?? "null";
    public static object Same(object o) => o;
    public static int Count(List<object> all) => all.Count;
    public static object Ring() { object[] ring = new object[1]; ring[0] = ring; return ring; }

    public static string Half() => "a\uD83D";
    public static char HalfChar() => '\uD83D';
    public static string Whole() => "a\uD83D\uDC38";
}

public sealed class Engine : IDisposable
{
    bool open = true;
    public bool IsOpen => open;
    public int Run(Func<int, int> each)
    {
        int sum = 0;
        for (int k = 0; k < 3; k++)
            sum += open ? each(k) : throw new ObjectDisposedException("Engine");
        return sum;
    }
    public void Dispose() { open = false; Console.WriteLine("(C# disposed of it)"); }
}
