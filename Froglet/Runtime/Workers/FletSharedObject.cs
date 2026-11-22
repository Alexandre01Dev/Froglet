namespace Froglet.Runtime.Workers;

/// <summary>
/// A host object that several workers may hold at once: a <c>WorkerChannel</c> or a <c>Worker</c> handle
/// (FROGLET_SPEC.md §10.6). It is the one exception to "nothing mutable is shared", and it is safe because it guards
/// its own state with a lock and hands values over only through <see cref="FletWorkerTransfer"/>, never by sharing a
/// heap object.
/// </summary>
internal abstract class FletSharedObject
{
    private static long _nextIdentity;

    protected FletSharedObject()
    {
        Identity = Interlocked.Increment(ref _nextIdentity);
    }

    /// <summary>A process-wide identity: two workers holding the same channel see the same number.</summary>
    public long Identity { get; }

    /// <summary>The unparameterised type name a runtime value reports (<c>Worker</c>, <c>WorkerChannel</c>).</summary>
    public abstract string TypeName { get; }

    /// <summary>What <c>print</c> shows.</summary>
    public abstract string DisplayText { get; }
}
