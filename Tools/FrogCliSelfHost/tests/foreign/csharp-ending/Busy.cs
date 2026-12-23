public static class Busy
{
    static Func<int, int>? kept;
    static readonly List<byte[]> garbage = [];

    // Threads that never end, and always ask for what only the program's thread may call.
    public static void Start(int count, Func<int, int> f)
    {
        kept = f;
        for (int k = 0; k < count; k++)
            new Thread(Spin) { IsBackground = true }.Start();
    }

    static void Spin()
    {
        for (int refused = 0; ;)
        {
            try { kept!(1); } catch (Exception) { refused++; }
            lock (garbage) { garbage.Add(new byte[10000]); if (garbage.Count > 100) garbage.Clear(); }
            if (refused % 100 == 0) GC.Collect();
        }
    }

    public static int Call(Func<int, int> f) { try { return f(1); } finally { Console.WriteLine("not reached either"); } }
    public static void Exit(int code) => Environment.Exit(code);
}

public class Heavy { readonly byte[] room = new byte[100000]; public int Size => room.Length; ~Heavy() { Thread.Sleep(1); } }
