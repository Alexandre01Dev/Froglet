using System.Diagnostics;
using System.Globalization;
using System.Text;
using Froglet.Runtime;

namespace FrogletBenchmarks.Structures;

/// <summary>
/// <c>dotnet run -c Release --project Tools/FrogletBenchmarks -- structures</c>: the runtime's Map layouts measured
/// side by side on the same keys, at the data-structure level rather than through a Froglet program, so the
/// interpreter's own cost does not bury the difference.
/// </summary>
/// <remarks>
/// Bytes are exact. Times are the minimum of fifteen fresh samples after a warm-up long enough for tiered compilation:
/// on a loaded machine a median moves tenfold between runs, while the minimum is the sample the least disturbed by
/// everything else running. They are only compared within one run of this command.
/// </remarks>
internal static class StructureBenchmark
{
    private const int Repeats = 15;
    private const int FrontRemovals = 1_000;

    public static int Run(string[] args)
    {
        if (args.Contains("memory"))
            return RunMemory();
        bool sorted = args.Contains("sorted");
        string[] sizeArguments = args.Skip(1).Where(argument => argument != "sorted").ToArray();
        int[] sizes = sizeArguments.Length > 0
            ? sizeArguments[0].Split(',').Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray()
            : [1_000, 100_000];
        if (sorted)
            return RunSorted(sizes);
        StringBuilder report = new();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Map layouts, {DateTime.Now:yyyy-MM-dd HH:mm}, load average {LoadAverage()}, " +
            $"Vector128 accelerated: {System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated}");
        report.AppendLine();
        report.AppendLine("| Keys | N | Layout | insert ns/op | hit ns/op | miss ns/op | iterate ns/key | " +
            "front remove ns/op | bytes/entry |");
        report.AppendLine("|---|---:|---|---:|---:|---:|---:|---:|---:|");

        foreach (bool strings in new[] { false, true })
        {
            foreach (int size in sizes)
            {
                Keys keys = Keys.Create(size, strings);
                Warm(keys);
                report.Append(Row<DictionaryListAdapter>("Dictionary + key list (c0d91a28)", keys));
                report.Append(Row<DictionaryTombstoneAdapter>("Dictionary + tombstones (2a4748db)", keys));
                report.Append(Row<CompactAdapter>("compact, Swiss-probed (this)", keys));
            }
        }

        Console.Write(report);
        return 0;
    }

    /// <summary>
    /// <c>structures memory</c>: the bytes each collection keeps alive per element at a million Int elements, values
    /// excluded (they exist before and after), growth slack included, which is what a program actually pays. A
    /// million, because the collector's own accounting moves by a few megabytes between two readings, which would
    /// swamp the 2.4 MB a hundred thousand values take.
    /// </summary>
    private static int RunMemory()
    {
        const int size = 1_000_000;
        FletValue[] values = Enumerable.Range(0, size)
            .Select(index => FletValue.FromInteger(index * 2_654_435_761L % 1_000_000_007L))
            .ToArray();
        (string Name, Func<object> Build)[] collections =
        [
            ("List", () => { FletList list = new(1, []); foreach (FletValue value in values) list.Add(value); return list; }),
            ("Map", () => { FletMap map = new(1, []); foreach (FletValue value in values) map.Set(value, value); return map; }),
            ("Set", () => { FletSet set = new(1); foreach (FletValue value in values) set.Add(value); return set; }),
            ("Deque", () => { FletDeque deque = new(1); foreach (FletValue value in values) deque.PushBack(value); return deque; }),
            ("PriorityQueue", () =>
            {
                FletPriorityQueue queue = new(1);
                foreach (FletValue value in values) queue.Push(value, value.AsInteger());
                return queue;
            }),
            ("PersistentList (built by add)", () =>
            {
                FletPersistentList list = FletPersistentList.Empty;
                foreach (FletValue value in values) list = list.Add(value);
                return list;
            }),
            ("PersistentList (built from a List)", () => FletPersistentList.Create(values)),
            ("calibration: the values in bare 32-element arrays", () => values.Chunk(32).ToArray()),
            ("PersistentMap", () =>
            {
                FletPersistentMap map = FletPersistentMap.Empty;
                foreach (FletValue value in values) map = map.Set(value, value);
                return map;
            }),
            ("SortedSet", () => { FletSortedSet set = new(1); foreach (FletValue value in values) set.Add(value); return set; }),
            ("SortedMap", () => { FletSortedMap map = new(1); foreach (FletValue value in values) map.Set(value, value); return map; }),
            ("SlotMap", () => { FletSlotMap slots = new(1); foreach (FletValue value in values) slots.Insert(value); return slots; }),
        ];

        StringBuilder report = new();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Retained bytes per element, {size:N0} Int elements, {DateTime.Now:yyyy-MM-dd HH:mm}");
        report.AppendLine();
        report.AppendLine("| Collection | retained bytes/element | allocated bytes/element |");
        report.AppendLine("|---|---:|---:|");
        foreach ((string name, Func<object> build) in collections)
        {
            // Twice, keeping the second: the first run also pays for one-time statics such as an empty node.
            RetainedBytes(build);
            long bytes = RetainedBytes(build);
            long allocated = AllocatedBytes(build);
            report.AppendLine(CultureInfo.InvariantCulture,
                $"| {name} | {bytes / (double)size:F1} | {allocated / (double)size:F1} |");
        }
        Console.Write(report);
        return 0;
    }

    // Its own frame, so the collection dies when it returns and cannot inflate the next measurement's baseline.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static long RetainedBytes(Func<object> build)
    {
        long before = CompactedHeapBytes();
        object built = build();
        long after = CompactedHeapBytes();
        GC.KeepAlive(built);
        return after - before;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static long AllocatedBytes(Func<object> build)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        object built = build();
        long after = GC.GetAllocatedBytesForCurrentThread();
        GC.KeepAlive(built);
        return after - before;
    }

    // GC.GetTotalMemory counts the free space between surviving small objects as in use, which doubled the reading
    // for anything built from many small arrays (a tree, a trie). The heap size less its fragmentation, after
    // compacting collections, is what the objects occupy: the bare-arrays row of `structures memory`, which allocates
    // nothing but its result, reads the same retained as allocated.
    private static long CompactedHeapBytes()
    {
        for (int pass = 0; pass < 3; pass++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        GCMemoryInfo info = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        return info.HeapSizeBytes - info.FragmentedBytes;
    }

    /// <summary>
    /// <c>structures sorted</c>: the B+tree behind SortedMap at four node widths against .NET's red-black
    /// SortedDictionary, which is the tree a B-tree is chosen over. The removal column removes the first thousand
    /// keys inserted, which are scattered through the order.
    /// </summary>
    private static int RunSorted(int[] sizes)
    {
        StringBuilder report = new();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Sorted map layouts, {DateTime.Now:yyyy-MM-dd HH:mm}, load average {LoadAverage()}");
        report.AppendLine();
        report.AppendLine("| Keys | N | Layout | insert ns/op | hit ns/op | miss ns/op | iterate ns/key | " +
            "remove ns/op | bytes/entry |");
        report.AppendLine("|---|---:|---|---:|---:|---:|---:|---:|---:|");
        foreach (bool strings in new[] { false, true })
        {
            foreach (int size in sizes)
            {
                Keys keys = Keys.Create(size, strings);
                Stopwatch clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 300)
                {
                    WarmOne<SortedDictionaryAdapter>(keys);
                    WarmOne<BTreeAdapter<Width16>>(keys);
                    WarmOne<BTreeAdapter<Width32>>(keys);
                    WarmOne<BTreeAdapter<Width64>>(keys);
                    WarmOne<BTreeAdapter<Width128>>(keys);
                }
                report.Append(Row<SortedDictionaryAdapter>("SortedDictionary (red-black tree)", keys));
                report.Append(Row<BTreeAdapter<Width16>>("B+tree, width 16", keys));
                report.Append(Row<BTreeAdapter<Width32>>("B+tree, width 32", keys));
                report.Append(Row<BTreeAdapter<Width64>>("B+tree, width 64", keys));
                report.Append(Row<BTreeAdapter<Width128>>("B+tree, width 128", keys));
            }
        }
        Console.Write(report);
        return 0;
    }

    private static string Row<TMap>(string name, Keys keys)
        where TMap : struct, IMapUnderTest<TMap>
    {
        double insert = Fastest(() =>
        {
            TMap map = TMap.Create();
            long start = Stopwatch.GetTimestamp();
            foreach (FletValue key in keys.Present)
                map.Set(key, key);
            return Elapsed(start) / keys.Present.Length;
        });

        TMap built = TMap.Create();
        foreach (FletValue key in keys.Present)
            built.Set(key, key);

        double hit = Fastest(() =>
        {
            long start = Stopwatch.GetTimestamp();
            long found = 0;
            foreach (FletValue key in keys.Shuffled)
                found += built.TryGetValue(key, out _) ? 1 : 0;
            double elapsed = Elapsed(start);
            if (found != keys.Shuffled.Length)
                throw new InvalidOperationException($"{name} lost a key.");
            return elapsed / keys.Shuffled.Length;
        });

        double miss = Fastest(() =>
        {
            long start = Stopwatch.GetTimestamp();
            long found = 0;
            foreach (FletValue key in keys.Absent)
                found += built.TryGetValue(key, out _) ? 1 : 0;
            double elapsed = Elapsed(start);
            if (found != 0)
                throw new InvalidOperationException($"{name} found an absent key.");
            return elapsed / keys.Absent.Length;
        });

        double iterate = Fastest(() =>
        {
            long start = Stopwatch.GetTimestamp();
            int checksum = 0;
            for (int index = 0; index < built.Count; index++)
                checksum += built.GetKeyAt(index).Kind == FletValueKind.Null ? 1 : 0;
            double elapsed = Elapsed(start);
            GC.KeepAlive(checksum);
            return elapsed / built.Count;
        });

        // Removal from the front, in insertion order: the order a key list paid the most for, one shift of the
        // whole list per removal. A thousand removals out of a full map, so the large case stays measurable.
        double remove = Fastest(() =>
        {
            TMap map = TMap.Create();
            foreach (FletValue key in keys.Present)
                map.Set(key, key);
            int removals = Math.Min(FrontRemovals, keys.Present.Length);
            long start = Stopwatch.GetTimestamp();
            for (int index = 0; index < removals; index++)
                map.Remove(keys.Present[index]);
            return Elapsed(start) / removals;
        });

        double bytes = RetainedBytesPerEntry<TMap>(keys);
        return string.Create(CultureInfo.InvariantCulture,
            $"| {(keys.AreStrings ? "String" : "Int")} | {keys.Present.Length:N0} | {name} | {insert:F1} | {hit:F1} | " +
            $"{miss:F1} | {iterate:F1} | {remove:F1} | {bytes:F1} |\n");
    }

    /// <summary>What the map itself keeps alive per entry, keys excluded (they exist before and after).</summary>
    private static double RetainedBytesPerEntry<TMap>(Keys keys)
        where TMap : struct, IMapUnderTest<TMap>
    {
        long before = CompactedHeapBytes();
        TMap map = TMap.Create();
        foreach (FletValue key in keys.Present)
            map.Set(key, key);
        long after = CompactedHeapBytes();
        GC.KeepAlive(map.Root);
        return (after - before) / (double)keys.Present.Length;
    }

    private static void Warm(Keys keys)
    {
        // Long enough for .NET's tiering to promote the loops before anything is timed.
        Stopwatch clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 300)
        {
            WarmOne<DictionaryListAdapter>(keys);
            WarmOne<DictionaryTombstoneAdapter>(keys);
            WarmOne<CompactAdapter>(keys);
        }
    }

    private static void WarmOne<TMap>(Keys keys)
        where TMap : struct, IMapUnderTest<TMap>
    {
        TMap map = TMap.Create();
        int limit = Math.Min(keys.Present.Length, 2_000);
        for (int index = 0; index < limit; index++)
            map.Set(keys.Present[index], keys.Present[index]);
        for (int index = 0; index < limit; index++)
            map.TryGetValue(keys.Absent[index], out _);
        for (int index = 0; index < map.Count; index++)
            map.GetKeyAt(index);
        for (int index = 0; index < limit; index += 2)
            map.Remove(keys.Present[index]);
    }

    private static double Fastest(Func<double> sample)
    {
        double best = double.MaxValue;
        for (int index = 0; index < Repeats; index++)
            best = Math.Min(best, sample());
        return best;
    }

    private static double Elapsed(long start) =>
        (Stopwatch.GetTimestamp() - start) * 1_000_000_000.0 / Stopwatch.Frequency;

    private static string LoadAverage()
    {
        try
        {
            ProcessStartInfo info = new("/usr/sbin/sysctl", "-n vm.loadavg")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false
            };
            using Process? process = Process.Start(info);
            string output = process?.StandardOutput.ReadToEnd().Trim() ?? "?";
            process?.WaitForExit();
            return output.Trim('{', '}', ' ');
        }
        catch (Exception)
        {
            return "?";
        }
    }

    private sealed record Keys(FletValue[] Present, FletValue[] Shuffled, FletValue[] Absent, bool AreStrings)
    {
        public static Keys Create(int size, bool strings)
        {
            FletValue Make(int index) => strings
                ? FletValue.FromString($"entity-{index:D7}")
                : FletValue.FromInteger(index * 2_654_435_761L % 1_000_000_007L);
            FletValue[] present = Enumerable.Range(0, size).Select(Make).ToArray();
            FletValue[] absent = Enumerable.Range(size, size).Select(Make).ToArray();
            FletValue[] shuffled = (FletValue[])present.Clone();
            new Random(42).Shuffle(shuffled);
            return new Keys(present, shuffled, absent, strings);
        }
    }
}

/// <summary>One map layout, as a struct so each measured loop is compiled for it and nothing is dispatched.</summary>
internal interface IMapUnderTest<TSelf>
    where TSelf : struct, IMapUnderTest<TSelf>
{
    static abstract TSelf Create();

    object Root { get; }

    int Count { get; }

    void Set(FletValue key, FletValue value);

    bool TryGetValue(FletValue key, out FletValue value);

    bool Remove(FletValue key);

    FletValue GetKeyAt(int index);
}

internal readonly struct DictionaryListAdapter(DictionaryListMap map) : IMapUnderTest<DictionaryListAdapter>
{
    public static DictionaryListAdapter Create() => new(new DictionaryListMap());

    public object Root => map;

    public int Count => map.Count;

    public void Set(FletValue key, FletValue value) => map.Set(key, value);

    public bool TryGetValue(FletValue key, out FletValue value) => map.TryGetValue(key, out value);

    public bool Remove(FletValue key) => map.Remove(key);

    public FletValue GetKeyAt(int index) => map.GetKeyAt(index);
}

internal readonly struct DictionaryTombstoneAdapter(DictionaryTombstoneMap map)
    : IMapUnderTest<DictionaryTombstoneAdapter>
{
    public static DictionaryTombstoneAdapter Create() => new(new DictionaryTombstoneMap());

    public object Root => map;

    public int Count => map.Count;

    public void Set(FletValue key, FletValue value) => map.Set(key, value);

    public bool TryGetValue(FletValue key, out FletValue value) => map.TryGetValue(key, out value);

    public bool Remove(FletValue key) => map.Remove(key);

    public FletValue GetKeyAt(int index) => map.GetKeyAt(index);
}

internal readonly struct CompactAdapter(FletMap map) : IMapUnderTest<CompactAdapter>
{
    public static CompactAdapter Create() => new(new FletMap(1, []));

    public object Root => map;

    public int Count => map.Count;

    public void Set(FletValue key, FletValue value) => map.Set(key, value);

    public bool TryGetValue(FletValue key, out FletValue value) => map.TryGetValue(key, out value);

    public bool Remove(FletValue key) => map.Remove(key);

    public FletValue GetKeyAt(int index) => map.GetKeyAt(index);
}

internal interface IWidth
{
    static abstract int Order { get; }
}

internal readonly struct Width16 : IWidth
{
    public static int Order => 16;
}

internal readonly struct Width32 : IWidth
{
    public static int Order => 32;
}

internal readonly struct Width64 : IWidth
{
    public static int Order => 64;
}

internal readonly struct Width128 : IWidth
{
    public static int Order => 128;
}

internal readonly struct BTreeAdapter<TWidth>(FletSortedMap map) : IMapUnderTest<BTreeAdapter<TWidth>>
    where TWidth : struct, IWidth
{
    public static BTreeAdapter<TWidth> Create() => new(new FletSortedMap(1, TWidth.Order));

    public object Root => map;

    public int Count => map.Count;

    public void Set(FletValue key, FletValue value) => map.Set(key, value);

    public bool TryGetValue(FletValue key, out FletValue value) => map.TryGetValue(key, out value);

    public bool Remove(FletValue key) => map.Remove(key);

    public FletValue GetKeyAt(int index) => map.GetKeyAt(index);
}

/// <summary>.NET's red-black tree, read by position through a cursor the way the B+tree is iterated.</summary>
internal readonly struct SortedDictionaryAdapter(SortedDictionaryAdapter.Holder holder)
    : IMapUnderTest<SortedDictionaryAdapter>
{
    public static SortedDictionaryAdapter Create() => new(new Holder());

    public object Root => holder;

    public int Count => holder.Map.Count;

    public void Set(FletValue key, FletValue value) => holder.Map[key] = value;

    public bool TryGetValue(FletValue key, out FletValue value) => holder.Map.TryGetValue(key, out value);

    public bool Remove(FletValue key) => holder.Map.Remove(key);

    public FletValue GetKeyAt(int index)
    {
        if (index == 0 || index != holder.CursorIndex + 1)
        {
            holder.Cursor = holder.Map.Keys.GetEnumerator();
            for (int skipped = 0; skipped < index; skipped++)
                holder.Cursor.MoveNext();
        }
        holder.Cursor.MoveNext();
        holder.CursorIndex = index;
        return holder.Cursor.Current;
    }

    internal sealed class Holder
    {
        public readonly SortedDictionary<FletValue, FletValue> Map = new(KeyComparer.Instance);
        public SortedDictionary<FletValue, FletValue>.KeyCollection.Enumerator Cursor;
        public int CursorIndex = -1;
    }

    private sealed class KeyComparer : IComparer<FletValue>
    {
        public static readonly KeyComparer Instance = new();

        public int Compare(FletValue left, FletValue right) => FletKeyOrder.Compare(left, right);
    }
}
