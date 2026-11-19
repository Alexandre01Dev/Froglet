namespace Froglet.StandardLibrary;

/// <summary>
/// What a Froglet backend's memory subsystem is actually able to measure and to do. Every metric of
/// <see cref="FletMemoryStats"/> is gated by one flag here, so a backend never has to invent a number.
/// </summary>
/// <param name="TracksManagedBytes">The backend knows how many bytes of Froglet-owned storage are live.</param>
/// <param name="TracksAllocationsPerFrame">The backend counts bytes allocated since the current frame began.</param>
/// <param name="CountsCollections">The backend runs a collector whose executions can be counted.</param>
/// <param name="ReportsCollectionPauses">The backend measures how long its last collection stopped the program.</param>
/// <param name="HasReclaimingCollector">
/// A collection request can reclaim memory. When this is <see langword="false"/> the backend frees eagerly and
/// <see cref="FletMemoryDiagnostics.Collect"/> has nothing to do.
/// </param>
public readonly record struct FletMemoryCapabilities(
    bool TracksManagedBytes,
    bool TracksAllocationsPerFrame,
    bool CountsCollections,
    bool ReportsCollectionPauses,
    bool HasReclaimingCollector)
{
    /// <summary>The reference .NET host: a tracing collector that measures everything.</summary>
    public static FletMemoryCapabilities DotNet { get; } = new(
        TracksManagedBytes: true,
        TracksAllocationsPerFrame: true,
        CountsCollections: true,
        ReportsCollectionPauses: true,
        HasReclaimingCollector: true);

    /// <summary>
    /// The partitioned heap targeted by the planned native runtime: reference-counted records and enums, a
    /// bump-pointer frame arena, and no cycle collector yet. Nothing is deferred, so nothing is counted or paused.
    /// </summary>
    public static FletMemoryCapabilities ReferenceCounted { get; } = new(
        TracksManagedBytes: true,
        TracksAllocationsPerFrame: true,
        CountsCollections: false,
        ReportsCollectionPauses: false,
        HasReclaimingCollector: false);

    /// <summary>
    /// The same partitioned heap once the cyclic half (class <c>var</c> fields, mutable containers, capture cells)
    /// has a cycle collector. Its runs are counted; it is incremental, so it reports no stop-the-world pause.
    /// </summary>
    public static FletMemoryCapabilities ReferenceCountedWithCycleCollector { get; } = new(
        TracksManagedBytes: true,
        TracksAllocationsPerFrame: true,
        CountsCollections: true,
        ReportsCollectionPauses: false,
        HasReclaimingCollector: true);
}

/// <summary>
/// One reading of the backend's memory subsystem. A metric the backend cannot measure is <see langword="null"/>;
/// it is never replaced by a plausible-looking zero.
/// </summary>
public readonly record struct FletMemoryStats(
    long? ManagedBytes,
    long? AllocatedThisFrame,
    long? CollectionCount,
    TimeSpan? LastPause);

/// <summary>The outcome of a collection request.</summary>
public enum FletMemoryCollectStatus
{
    /// <summary>The backend ran a collection.</summary>
    Collected,

    /// <summary>
    /// The request succeeded and did nothing, because this backend has no collector to run. This is the normal
    /// answer on an eagerly freeing backend, not an error.
    /// </summary>
    NothingToCollect,

    /// <summary>The request was refused: collection is not allowed from a real-time callback.</summary>
    RealtimeViolation
}

/// <summary>The result of <see cref="FletMemoryDiagnostics.Collect"/>.</summary>
/// <param name="Status">Why the call ended the way it did.</param>
/// <param name="Pause">How long the collection stopped the program, when the backend measures that.</param>
public readonly record struct FletMemoryCollectResult(FletMemoryCollectStatus Status, TimeSpan? Pause)
{
    /// <summary>
    /// Whether the request succeeded. Doing nothing on a backend with no collector is a success; only
    /// <see cref="FletMemoryCollectStatus.RealtimeViolation"/> is a failure, reported to Froglet as
    /// <c>Err(RealtimeViolation(...))</c>.
    /// </summary>
    public bool IsSuccess => Status != FletMemoryCollectStatus.RealtimeViolation;
}

/// <summary>
/// The backend-conditional memory diagnostics contract behind the <c>Memory</c> namespace of the specification.
/// </summary>
/// <remarks>
/// <para>
/// Froglet's surface must not promise a garbage collector. The strategy of the planned native runtime partitions
/// the heap by type: records and enums are reference counted without weak references because that half of the heap
/// is acyclic, frame-local values live in a bump-pointer arena reset at the end of the frame, and only the cyclic
/// half (class <c>var</c> fields, mutable <c>List</c>/<c>Map</c>, capture cells) needs a collector. On such a
/// backend "bytes collected", "collection count" and "last pause" have no meaning, so they are reported as
/// <see langword="null"/> rather than fabricated.
/// </para>
/// <para>
/// This type is the .NET-side specification of that contract: the native runtime has to answer the same questions,
/// with the same nullability, from its own counters. It changes nothing about how Froglet is written.
/// </para>
/// </remarks>
public sealed class FletMemoryDiagnostics
{
    private readonly Func<long> _liveBytes;
    private readonly Func<long> _allocatedBytes;
    private readonly Func<long> _collectionCount;
    private readonly Func<TimeSpan> _totalPause;
    private readonly Dictionary<string, FletMemoryStats> _snapshots = [];

    private long _frameAllocationBaseline;
    private long _observedCollectionCount;
    private TimeSpan _observedTotalPause;
    private TimeSpan? _lastPause;

    /// <summary>Creates diagnostics over an explicit backend description and its counters.</summary>
    /// <param name="capabilities">What the backend can measure.</param>
    /// <param name="liveBytes">Live Froglet-owned bytes.</param>
    /// <param name="allocatedBytes">Monotonic count of bytes ever allocated.</param>
    /// <param name="collectionCount">Monotonic count of collections ever run.</param>
    /// <param name="totalPause">Monotonic total time collections stopped the program.</param>
    public FletMemoryDiagnostics(
        FletMemoryCapabilities capabilities,
        Func<long> liveBytes,
        Func<long> allocatedBytes,
        Func<long> collectionCount,
        Func<TimeSpan> totalPause)
    {
        ArgumentNullException.ThrowIfNull(liveBytes);
        ArgumentNullException.ThrowIfNull(allocatedBytes);
        ArgumentNullException.ThrowIfNull(collectionCount);
        ArgumentNullException.ThrowIfNull(totalPause);

        Capabilities = capabilities;
        _liveBytes = liveBytes;
        _allocatedBytes = allocatedBytes;
        _collectionCount = collectionCount;
        _totalPause = totalPause;
        _frameAllocationBaseline = allocatedBytes();
        _observedCollectionCount = collectionCount();
        _observedTotalPause = totalPause();
    }

    /// <summary>
    /// Creates diagnostics backed by the .NET garbage collector, which measures every metric. Per-frame
    /// allocation is measured on the thread that calls <see cref="BeginFrame"/> and <see cref="Stats"/>, which is
    /// the frame thread; a diagnostics instance therefore belongs to one frame thread.
    /// </summary>
    public static FletMemoryDiagnostics ForDotNet() => new(
        FletMemoryCapabilities.DotNet,
        static () => GC.GetTotalMemory(forceFullCollection: false),
        static () => GC.GetAllocatedBytesForCurrentThread(),
        static () => GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2),
        static () => GC.GetTotalPauseDuration());

    /// <summary>
    /// Creates diagnostics for a backend that measures only what its capabilities claim. The counters are still
    /// consulted, so a backend that keeps a counter it does not advertise simply does not publish it.
    /// </summary>
    public static FletMemoryDiagnostics ForBackend(
        FletMemoryCapabilities capabilities,
        Func<long>? liveBytes = null,
        Func<long>? allocatedBytes = null,
        Func<long>? collectionCount = null,
        Func<TimeSpan>? totalPause = null) => new(
        capabilities,
        liveBytes ?? (static () => 0),
        allocatedBytes ?? (static () => 0),
        collectionCount ?? (static () => 0),
        totalPause ?? (static () => TimeSpan.Zero));

    /// <summary>Gets what this backend can measure.</summary>
    public FletMemoryCapabilities Capabilities { get; }

    /// <summary>Gets the labelled snapshots taken so far, most useful when comparing two points of a level.</summary>
    public IReadOnlyDictionary<string, FletMemoryStats> Snapshots => _snapshots;

    /// <summary>Resets the per-frame allocation baseline. The host calls this once per frame.</summary>
    public void BeginFrame() => _frameAllocationBaseline = _allocatedBytes();

    /// <summary>
    /// Reads the backend's counters. Every metric the backend does not measure comes back
    /// <see langword="null"/>.
    /// </summary>
    public FletMemoryStats Stats()
    {
        ObserveCollections();
        return new FletMemoryStats(
            Capabilities.TracksManagedBytes ? _liveBytes() : null,
            Capabilities.TracksAllocationsPerFrame
                ? Math.Max(0, _allocatedBytes() - _frameAllocationBaseline)
                : null,
            Capabilities.CountsCollections ? _collectionCount() : null,
            Capabilities.ReportsCollectionPauses ? _lastPause : null);
    }

    /// <summary>Records a labelled reading under <paramref name="label"/> and returns it.</summary>
    public FletMemoryStats Snapshot(string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        FletMemoryStats stats = Stats();
        _snapshots[label] = stats;
        return stats;
    }

    /// <summary>
    /// Requests a collection. Inside a real-time callback the request is refused. On a backend with no collector
    /// the request succeeds and does nothing, reporting
    /// <see cref="FletMemoryCollectStatus.NothingToCollect"/>.
    /// </summary>
    /// <param name="insideRealTimeCallback">Whether the caller is running inside a real-time callback.</param>
    /// <param name="collect">The backend's collection routine; omitted, the .NET collector is used.</param>
    public FletMemoryCollectResult Collect(bool insideRealTimeCallback, Action? collect = null)
    {
        if (insideRealTimeCallback)
            return new FletMemoryCollectResult(FletMemoryCollectStatus.RealtimeViolation, null);
        if (!Capabilities.HasReclaimingCollector)
            return new FletMemoryCollectResult(FletMemoryCollectStatus.NothingToCollect, null);

        TimeSpan pauseBefore = _totalPause();
        (collect ?? DefaultCollect)();
        ObserveCollections();
        TimeSpan? pause = Capabilities.ReportsCollectionPauses ? _totalPause() - pauseBefore : null;
        return new FletMemoryCollectResult(FletMemoryCollectStatus.Collected, pause);
    }

    private static void DefaultCollect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // The last pause can only be attributed to a collection this instance has actually seen happen, so the pause
    // delta is kept across readings instead of being recomputed from a cumulative total at an arbitrary moment.
    private void ObserveCollections()
    {
        if (!Capabilities.ReportsCollectionPauses && !Capabilities.CountsCollections)
            return;

        long collections = _collectionCount();
        if (collections <= _observedCollectionCount)
            return;

        TimeSpan total = _totalPause();
        _lastPause = total - _observedTotalPause;
        _observedCollectionCount = collections;
        _observedTotalPause = total;
    }
}
