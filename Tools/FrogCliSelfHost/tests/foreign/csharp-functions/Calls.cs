using System.Runtime.CompilerServices;

public delegate string Describer(string name, int count);

public class Clock
{
    readonly List<Action<int>> kept = [];
    int now;

    public void OnTick(Action<int> action) => kept.Add(action);
    public void Tick() { now++; foreach (var action in kept.ToArray()) action(now); }
    public void Forget() => kept.Clear();

    public async Task Run(int ticks) { for (int k = 0; k < ticks; k++) { await Task.Delay(1); Tick(); } }
}

public static class Calls
{
    static Func<int, int>? last;

    public static List<int> Map(IEnumerable<int> numbers, Func<int, int> change) => numbers.Select(change).ToList();
    public static IEnumerable<string> Lazy(int count, Func<int, string> make) { for (int k = 0; k < count; k++) yield return make(k); }
    public static List<string> SortedBy(List<string> texts, Comparison<string> compare) { texts.Sort(compare); return texts; }
    public static int Count(int[] numbers, Predicate<int> wanted) => numbers.Count(number => wanted(number));
    public static string Say(Describer describer) => describer("frog", 3);
    public static string? Perhaps(Func<string?, string?> f, string? text) => f(text);
    public static int[] Both(Func<int[], Dictionary<string, int>, int[]> f) => f([1, 2], new() { ["a"] = 1 });
    public static void Nothing(Action action) => action();
    public static int Default(int x, Func<int, int>? f = null) => f == null ? -x : f(x);

    public static string Caught(Func<int, int> f) { try { return "fine " + f(1); } catch (Exception e) { return $"{e.GetType().Name} {e.Message}"; } }
    public static int Cleaned(Func<int, int> f) { try { return f(1); } finally { Finished++; } }
    public static int Finished;
    public static int Wrapped(Func<int, int> f) { try { return f(1); } catch (Exception e) { throw new InvalidOperationException("wrapped: " + e.Message, e); } }

    public static void Keep(Func<int, int> f) => last = f;
    public static int CallKept(int x) => last == null ? -1 : last(x);
    public static void LetGo() => last = null;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Collect() { for (int k = 0; k < 3; k++) { GC.Collect(); GC.WaitForPendingFinalizers(); } }

    // Tasks: what C# waits for, the program waits for.
    public static async Task<string> Later(string text) { await Task.Delay(5); return text + " later"; }
    public static async Task Wait() => await Task.Delay(5);
    public static ValueTask<int> Soon(int x) => new(x + 1);
    public static async Task<int> Fails() { await Task.Delay(1); throw new TimeoutException("too late"); }
    public static async IAsyncEnumerable<int> Stream(int count) { for (int k = 0; k < count; k++) { await Task.Delay(1); yield return k * k; } }
    public static async Task<int> Progress(int steps, Action<int> report, CancellationToken token = default)
    {
        for (int k = 1; k <= steps; k++) { await Task.Delay(1, token).ConfigureAwait(false); report(k); }
        return steps;
    }
    public static async Task<int> Parallel(int count, Func<int, int> f) =>
        (await Task.WhenAll(Enumerable.Range(0, count).Select(k => Task.Run(() => f(k))))).Sum();
    public static async Task AtOnce(Action action) => await Task.Run(action);
    public static async Task<string> Asks(Func<string, Task<string>> ask) => await ask("question") + "!";
    public static void FromAnotherThread(Action action)
    {
        Exception? failure = null;
        Thread thread = new(() => { try { action(); } catch (Exception e) { failure = e; } });
        thread.Start();
        thread.Join();
        if (failure != null) throw failure;
    }
}
