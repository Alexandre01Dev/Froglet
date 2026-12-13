using Froglet.Hosting;

namespace Froglet.Runtime.Workers;

/// <summary>
/// The runtimes of one program: the one that spawned the first worker and every worker spawned since, transitively.
/// It exists to notice a deadlock, which shared-nothing message passing still allows — every runtime waiting for a
/// channel value or a worker that none of them will ever produce — and to end it with an error instead of a hang.
/// </summary>
/// <remarks>
/// A runtime counts as blocked only while it waits, with nothing runnable and no timer, inside its own settle loop.
/// The family is deadlocked when every member is blocked and no member's queue holds work: then nothing in the program
/// can post anything again. A member whose scheduler belongs to its host (a game frame, an editor) is never counted
/// as blocked, since the host may call it again, so such a family never reports one. A thread blocked in
/// <c>receiveBlocking</c> or <c>joinBlocking</c> is not counted either: the detector may miss such a deadlock, but it
/// never reports one that is not real.
/// </remarks>
internal sealed class FletWorkerFamily
{
    private readonly object _gate = new();
    private readonly List<FletQueueScheduler> _members = [];
    private readonly List<FletWorkerChannel> _idleChannels = [];
    private int _hostDrivenMembers;
    private int _blocked;
    private int _closing;
    private bool _deadlocked;

    /// <summary>Adds a runtime that owns its queue and waits on it.</summary>
    public void Join(FletQueueScheduler scheduler)
    {
        lock (_gate)
        {
            _members.Add(scheduler);
        }
    }

    /// <summary>Adds a runtime whose host drains its scheduler: the family can then never be sure it is stuck.</summary>
    public void JoinHostDriven()
    {
        lock (_gate)
        {
            _hostDrivenMembers++;
        }
    }

    /// <summary>
    /// Adds a channel made with <c>closeWhenIdle: true</c>: when the family would be deadlocked, it is closed instead,
    /// so that the workers reading it see its end and finish, as a pool's workers do once the program has nothing
    /// left to give them.
    /// </summary>
    public void AddIdleChannel(FletWorkerChannel channel)
    {
        lock (_gate)
        {
            _idleChannels.Add(channel);
        }
    }

    /// <summary>Removes a runtime that has ended; the ones left may now be stuck.</summary>
    public void Leave(FletQueueScheduler scheduler)
    {
        List<FletWorkerChannel>? idle;
        lock (_gate)
        {
            _members.Remove(scheduler);
            idle = CheckDeadlock();
        }
        CloseIdleChannels(idle);
    }

    /// <summary>Whether the family found itself deadlocked. Stays true: a deadlock does not undo itself.</summary>
    public bool IsDeadlocked
    {
        get
        {
            lock (_gate)
            {
                return _deadlocked;
            }
        }
    }

    /// <summary>
    /// Waits until <paramref name="scheduler"/> has work. False when the family deadlocked instead.
    /// </summary>
    public bool WaitForWork(FletQueueScheduler scheduler)
    {
        List<FletWorkerChannel>? idle;
        lock (_gate)
        {
            if (_deadlocked)
                return false;
            if (scheduler.PendingCount > 0)
                return true;
            _blocked++;
            idle = CheckDeadlock();
        }
        try
        {
            CloseIdleChannels(idle);
            while (true)
            {
                // The deadlock first: a member that gave up posts its failure to the others (a joiner, its parent),
                // and running that news would turn one deadlock into a different error depending on timing.
                lock (_gate)
                {
                    if (_deadlocked)
                        return false;
                }
                if (scheduler.PendingCount > 0)
                    return true;
                // Woken by a post or by the deadlock; the timeout only bounds a missed wake.
                scheduler.WaitForPost(TimeSpan.FromMilliseconds(200));
            }
        }
        finally
        {
            lock (_gate)
            {
                _blocked--;
            }
        }
    }

    // Under the lock. A post that happened before this check is in a queue and seen; one after it would need a running
    // member, and there is none. Returns the idle channels to close, outside the lock, instead of a deadlock.
    private List<FletWorkerChannel>? CheckDeadlock()
    {
        // While idle channels are being closed, the members they will wake still look blocked: no verdict until the
        // closer has finished and looks again.
        if (_deadlocked || _closing > 0 || _hostDrivenMembers > 0 || _members.Count == 0 || _blocked < _members.Count)
            return null;
        foreach (FletQueueScheduler member in _members)
        {
            if (member.PendingCount > 0)
                return null;
        }

        _idleChannels.RemoveAll(channel => channel.IsClosed);
        if (_idleChannels.Count > 0)
        {
            List<FletWorkerChannel> idle = [.. _idleChannels];
            _idleChannels.Clear();
            _closing++;
            return idle;
        }

        _deadlocked = true;
        foreach (FletQueueScheduler member in _members)
            member.Wake();
        return null;
    }

    // Closing wakes the runtimes waiting on the channels; when none was waiting, nothing would ever check again, so the
    // family looks once more, now without them.
    private void CloseIdleChannels(List<FletWorkerChannel>? idle)
    {
        while (idle is not null)
        {
            try
            {
                foreach (FletWorkerChannel channel in idle)
                    channel.Close();
            }
            finally
            {
                lock (_gate)
                {
                    _closing--;
                    idle = CheckDeadlock();
                }
            }
        }
    }
}
