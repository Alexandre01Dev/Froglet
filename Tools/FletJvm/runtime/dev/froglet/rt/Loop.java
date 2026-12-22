package dev.froglet.rt;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.List;
import java.util.PriorityQueue;

/** What a program has left to run once its code has ended: the continuations of its futures, and its timers. */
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

        Timer(long due, long turn, FFuture future) {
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
            return TIMERS.remove(this);
        }
    }

    private static final ArrayDeque<Task> TASKS = new ArrayDeque<>();
    private static final PriorityQueue<Timer> TIMERS = new PriorityQueue<>();
    private static final List<FFuture> FAILED = new ArrayList<>();
    private static long turns;

    private Loop() {
    }

    static void schedule(Fn callback, Object result) {
        TASKS.add(new Task(callback, result));
    }

    static void failed(FFuture future) {
        FAILED.add(future);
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
        future.timer = new Timer(System.nanoTime() + (long) (Math.max(seconds, 0) * 1e9), turns++, future);
        TIMERS.add(future.timer);
        return future;
    }

    /** Runs what is scheduled until nothing is left, then fails when a future failed and nothing read it. */
    public static void run() {
        while (true) {
            Task task = TASKS.poll();
            if (task != null) {
                task.callback.call(task.result);
                continue;
            }
            Timer timer = TIMERS.peek();
            if (timer == null) {
                break;
            }
            long wait = timer.due - System.nanoTime();
            if (wait > 0) {
                try {
                    Thread.sleep(wait / 1000000, (int) (wait % 1000000));
                } catch (InterruptedException stopped) {
                    Thread.currentThread().interrupt();
                    throw Rt.failure(stopped);
                }
                continue;
            }
            TIMERS.remove(timer);
            timer.future.settle(Result.ok(null));
        }
        for (FFuture future : FAILED) {
            Object error = future.unreadError();
            if (error != null) {
                FAILED.clear();
                RuntimeException cause = Rt.thrown(error);
                throw Rt.fail("FLET2032", "A Future failed and nothing awaited it: " + Rt.failure(cause).code() + ": "
                    + cause.getMessage());
            }
        }
        FAILED.clear();
    }
}
