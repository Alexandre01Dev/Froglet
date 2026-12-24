package dev.froglet.rt;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.List;
import java.util.PriorityQueue;

/** What a thread has left to run once its code has ended: the continuations of its futures, and its timers. */
public final class Loop {
    private static final class Task {
        final Fn callback;
        final Object result;

        Task(Fn callback, Object result) {
            this.callback = callback;
            this.result = result;
        }
    }

    static final class Timer implements Comparable<Timer> {
        final long due;
        final long turn;
        final FFuture future;
        private final Loop loop;

        Timer(Loop loop, long due, long turn, FFuture future) {
            this.loop = loop;
            this.due = due;
            this.turn = turn;
            this.future = future;
        }

        @Override
        public int compareTo(Timer other) {
            long gap = due - other.due;
            return gap != 0 ? Long.signum(gap) : Long.compare(turn, other.turn);
        }

        boolean stop() {
            return loop.timers.remove(this);
        }
    }

    private static final ThreadLocal<Loop> CURRENT = new ThreadLocal<>();

    private final ArrayDeque<Task> tasks = new ArrayDeque<>();
    private final PriorityQueue<Timer> timers = new PriorityQueue<>();
    private final List<FFuture> failed = new ArrayList<>();
    private long turns;
    /** What other threads tell this one, under Family.LOCK. */
    final ArrayDeque<Runnable> posted = new ArrayDeque<>();
    /** How many of them have something to tell it yet, and the workers it made. */
    int awaited;
    final List<FWorker> workers = new ArrayList<>();

    Loop() {
    }

    /** Makes it the loop of this thread. */
    void enter() {
        CURRENT.set(this);
    }

    static Loop current() {
        Loop loop = CURRENT.get();
        if (loop == null) {
            loop = new Loop();
            CURRENT.set(loop);
        }
        return loop;
    }

    static void schedule(Fn callback, Object result) {
        current().tasks.add(new Task(callback, result));
    }

    static void failed(FFuture future) {
        current().failed.add(future);
    }

    /** {@code sleep(duration)}. */
    public static FFuture sleep(Object duration) {
        double seconds = Rt.isNumber(duration) ? Rt.number(duration) : Double.NaN;
        if (!Rt.isNumber(duration)) {
            throw Rt.fail("FLET3002", "sleep needs a Duration such as 250ms.");
        }
        if (seconds != seconds || seconds > 461168601842.73879 || seconds == Double.NEGATIVE_INFINITY) {
            throw Rt.fail("FLET3002", "sleep needs a finite Duration.");
        }
        FFuture future = new FFuture();
        Loop loop = current();
        future.timer = new Timer(loop, System.nanoTime() + (long) (Math.max(seconds, 0) * 1e9), loop.turns++, future);
        loop.timers.add(future.timer);
        return future;
    }

    /** Runs what is scheduled until nothing is left, then fails when a future failed and nothing read it. */
    public static void run() {
        Loop loop = current();
        loop.runUntil(null);
        for (FFuture future : loop.failed) {
            Object error = future.unreadError();
            if (error != null) {
                loop.failed.clear();
                RuntimeException cause = Rt.thrown(error);
                throw Rt.fail("FLET2032", "A Future failed and nothing awaited it: " + Rt.failure(cause).code() + ": "
                    + cause.getMessage());
            }
        }
        loop.failed.clear();
        List<FWorker> ended = new ArrayList<>(loop.workers);
        loop.workers.clear();
        for (FWorker worker : ended) {
            RuntimeException unread = worker.unread();
            if (unread != null) {
                throw unread;
            }
        }
    }

    /** Runs what is scheduled until {@code wanted} is complete, or with null until nothing is left. */
    void runUntil(FFuture wanted) {
        while (wanted == null || !wanted.isComplete()) {
            if (awaited > 0) {
                hear();
            }
            Task task = tasks.poll();
            if (task != null) {
                task.callback.call(task.result);
                continue;
            }
            Timer timer = timers.peek();
            if (timer == null && awaited == 0) {
                if (wanted != null) {
                    throw Rt.fail("FLET3112", "The function waits for a Future that nothing is left to complete.");
                }
                return;
            }
            long wait = timer == null ? 0 : timer.due - System.nanoTime();
            if (awaited > 0 && (timer == null || wait > 0)) {
                Family.rest(this, wait);
                continue;
            }
            if (wait > 0) {
                try {
                    Thread.sleep(wait / 1000000, (int) (wait % 1000000));
                } catch (InterruptedException stopped) {
                    Thread.currentThread().interrupt();
                    throw Rt.failure(stopped);
                }
                continue;
            }
            timers.remove(timer);
            timer.future.settle(Result.ok(null));
        }
    }

    /** Runs what other threads have posted. */
    private void hear() {
        while (true) {
            Runnable news;
            synchronized (Family.LOCK) {
                news = posted.poll();
            }
            if (news == null) {
                return;
            }
            news.run();
        }
    }
}
