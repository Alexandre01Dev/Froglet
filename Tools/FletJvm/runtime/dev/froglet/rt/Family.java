package dev.froglet.rt;

import java.util.ArrayList;
import java.util.List;

/**
 * The threads of a program with workers. What passes between two of them does so under one lock, which makes it plain when all
 * of them wait and nothing can come: a deadlock (FLET2042), told to each instead of hanging. A channel made with
 * {@code closeWhenIdle} is closed then instead.
 */
final class Family {
    static final Object LOCK = new Object();
    private static final List<Loop> MEMBERS = new ArrayList<>();
    private static final List<FChannel> IDLE = new ArrayList<>();
    private static int resting;
    private static boolean isDeadlocked;

    private Family() {
    }

    static void join(Loop loop) {
        synchronized (LOCK) {
            if (!MEMBERS.contains(loop)) {
                MEMBERS.add(loop);
            }
        }
    }

    static void leave(Loop loop) {
        synchronized (LOCK) {
            MEMBERS.remove(loop);
            check();
        }
    }

    static void closeWhenIdle(FChannel channel) {
        synchronized (LOCK) {
            IDLE.add(channel);
        }
    }

    /** Has the thread of {@code loop} run {@code news}, and wakes it. */
    static void post(Loop loop, Runnable news) {
        synchronized (LOCK) {
            loop.posted.add(news);
            LOCK.notifyAll();
        }
    }

    /** Waits until another thread has posted something to {@code loop}, or {@code nanos} have passed when there are any. */
    static void rest(Loop loop, long nanos) {
        synchronized (LOCK) {
            try {
                if (nanos > 0) {
                    if (loop.posted.isEmpty()) {
                        LOCK.wait(nanos / 1000000, (int) (nanos % 1000000));
                    }
                    return;
                }
                resting++;
                try {
                    check();
                    while (loop.posted.isEmpty() && !isDeadlocked) {
                        LOCK.wait();
                    }
                } finally {
                    resting--;
                }
            } catch (InterruptedException stopped) {
                Thread.currentThread().interrupt();
                throw Rt.failure(stopped);
            }
            // The deadlock before the news: that of a thread that gave up would make another failure of the same deadlock.
            if (isDeadlocked) {
                throw Rt.fail("FLET2042", "Deadlock: every runtime of this program waits — for a WorkerChannel value or a worker's end — "
                    + "and none of them can make progress. Close the channels a 'for await' reads once nothing more will be sent, and "
                    + "check that every receive has a sender.");
            }
        }
    }

    /** Whether all of them rest and none has news. */
    private static boolean isStuck() {
        if (MEMBERS.isEmpty() || resting < MEMBERS.size()) {
            return false;
        }
        for (Loop member : MEMBERS) {
            if (!member.posted.isEmpty()) {
                return false;
            }
        }
        return true;
    }

    private static void check() {
        while (!isDeadlocked && isStuck()) {
            List<FChannel> idle = new ArrayList<>(IDLE);
            IDLE.clear();
            for (FChannel channel : idle) {
                channel.close();
            }
            if (idle.isEmpty()) {
                isDeadlocked = true;
                LOCK.notifyAll();
            }
        }
    }
}
