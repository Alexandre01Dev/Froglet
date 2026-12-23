public static class Sums
{
    static int started;
    static Func<int, int>? kept, own;
    public static int Started => started;
    public static long Upto(int n, Func<int, int> f) { Interlocked.Increment(ref started); long t = 0; for (int k = 0; k < n; k++) t += f(k); return t; }
    public static async Task<string> Later(string text, Action<string> say) { await Task.Delay(2); say(text); return text + "!"; }

    public static void Keep(Func<int, int> f) => kept = f;
    public static void KeepOwn(Func<int, int> f) => own = f;
    public static int CallKept(int x) => kept!(x);
    // .NET then gives the number of a thread that has ended to the next one.
    public static void Collect()
    {
        own = null;
        for (int k = 0; k < 3; k++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
    }
}
