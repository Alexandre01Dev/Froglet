public static class Sums
{
    static int started;
    public static int Started => started;
    public static long Upto(int n, Func<int, int> f) { Interlocked.Increment(ref started); long t = 0; for (int k = 0; k < n; k++) t += f(k); return t; }
    public static async Task<string> Later(string text, Action<string> say) { await Task.Delay(2); say(text); return text + "!"; }
}
