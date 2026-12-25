package dev.froglet.rt;

import java.util.ArrayDeque;
import java.util.ArrayList;

/** A Future: completes once with a Result. */
public final class FFuture extends Value {
    /** Where a request to cancel is: for the next Future its async function waits for, on its way as the Error Cancelled, made
     *  to the Future it waits for, or the end of a Future that is not an async function's, whose completer may still come. */
    private static final byte NEXT = 1;
    private static final byte TOLD = 2;
    private static final byte BELOW = 3;
    private static final byte ENDED = 4;

    private Object result;
    private boolean isRead;
    /** The first function that waits, most often the only one, and the Future of the async function it is of, or null. */
    private Fn reader;
    private FFuture readerTask;
    /** The others, each followed by its Future or null; null when there is none. */
    private ArrayList<Object> readers;
    /** The timer it waits on, which cancel() stops. */
    Loop.Timer timer;
    /** For cancel(), as Froglet/Native/froglet-rt.h says it: null; TRUE, an async function that runs; the Future it waits for;
     *  the list of those it is made of; a function to call. */
    private Object wait;
    private byte asked;
    /** The program cancelled it, and nothing may ever read it. */
    private boolean isCancelled;
    /** Another thread completes it: it cannot be interrupted. */
    boolean isHost;

    @Override
    protected String $typeName() {
        return "Future";
    }

    static FFuture ok(Object value) {
        FFuture future = new FFuture();
        future.settle(Result.ok(value));
        return future;
    }

    /** {@code Future.completed(value)}, or {@code Future.failed(error)}. */
    public static FFuture completed(Object value, boolean isError) {
        if (isError && !Rt.is(value, "Error")) {
            throw Rt.fail("FLET2033", "Future.failed needs an Error, but received " + Rt.typeName(value) + ".");
        }
        FFuture future = new FFuture();
        future.settle(isError ? Result.err(value) : Result.ok(value));
        return future;
    }

    static FFuture of(Object value) {
        if (value instanceof FFuture) {
            return (FFuture) value;
        }
        throw Rt.fail("FLET2033", "await and then need a Future, but found " + Rt.typeName(value) + ".");
    }

    public static void complete(Object future, Object result) {
        if (of(future).result != null) {
            if (of(future).asked == ENDED) {
                return;
            }
            throw Rt.fail("FLET2031", "This Future is already complete; its completer can complete it only once.");
        }
        if (!(result instanceof Result)) {
            throw Rt.fail("FLET2033", "A Future is completed with a Result, but received " + Rt.typeName(result) + ".");
        }
        of(future).settle(result);
    }

    /** The Future, once it holds what the executor of Future.from returned, for cancel() (froglet_future_waits). */
    public static FFuture waits(Object value, Object what, int how) {
        FFuture future = (FFuture) value;
        if (future.result == null && (what instanceof Fn || how == 2 && what instanceof FList)) {
            future.wait = what;
        }
        return future;
    }

    void settle(Object result) {
        this.result = result;
        wait = null;
        isRead |= isCancelled && isCancelled(result);
        if (reader != null) {
            wake(reader, readerTask);
            reader = null;
            readerTask = null;
        }
        if (readers != null) {
            for (int i = 0; i < readers.size(); i += 2) {
                wake((Fn) readers.get(i), (FFuture) readers.get(i + 1));
            }
            readers = null;
        }
        if (((Result) result).$tag != Result.OK) {
            Loop.failed(this);
        }
    }

    private void wake(Fn callback, FFuture task) {
        Loop.schedule(callback, result);
        if (task != null) {
            task.wait = Boolean.TRUE;
            if (task.asked == BELOW) {
                task.asked = isCancelled(result) ? TOLD : asked == NEXT ? NEXT : 0;
            }
        }
    }

    /** How many functions wait. */
    private int waits() {
        return (reader == null ? 0 : 1) + (readers == null ? 0 : readers.size() / 2);
    }

    /** Takes off the function that waits here for {@code task}, which gets this result; what is awaited goes on. */
    private void detach(FFuture task, Object result) {
        if (reader != null && readerTask == task) {
            Loop.schedule(reader, result);
            reader = null;
            readerTask = null;
            return;
        }
        int at = 1;
        while (readers.get(at) != task) {
            at += 2;
        }
        Loop.schedule((Fn) readers.get(at - 1), result);
        readers.subList(at - 1, at + 1).clear();
    }

    boolean isComplete() {
        return result != null;
    }

    Object result() {
        return result;
    }

    /** The error it completed with when nothing ever read it, or null. */
    Object unreadError() {
        return isRead ? null : ((Result) result).values[0];
    }

    private static boolean isCancelled(Object result) {
        return ((Result) result).$tag != Result.OK
            && "Cancelled".equals(Rt.failure(Rt.thrown(((Result) result).values[0])).code());
    }

    public static void then(Object future, Object callback) {
        await(null, future, callback);
    }

    /** {@code then} for the async function whose Future is {@code function}, which cancel() finds there. */
    public static void await(Object function, Object future, Object callback) {
        FFuture task = (FFuture) function;
        if (!(callback instanceof Fn)) {
            throw Rt.fail("FLET2028", "then needs a function of the runtime that runs it.");
        }
        FFuture source = of(future);
        source.isRead = true;
        if (task != null) {
            task.wait = Boolean.TRUE;
            if (task.asked == TOLD) {
                task.asked = 0;
            }
        }
        if (source.result != null) {
            Loop.schedule((Fn) callback, source.result);
            return;
        }
        if (source.waits() == 0) {
            source.reader = (Fn) callback;
            source.readerTask = task;
        } else {
            if (source.readers == null) {
                source.readers = new ArrayList<>(4);
            }
            source.readers.add(callback);
            source.readers.add(task);
        }
        if (task != null) {
            task.wait = source;
            if (task.asked == NEXT) {
                task.asked = 0;
                task.stop();
            }
        }
    }

    public void detach() {
        isRead = true;
    }

    /** Stops the timer it waits on, which then never completes, or ends any other pending Future with the Error Cancelled. */
    public boolean cancel() {
        if (timer != null && result == null && timer.stop()) {
            return true;
        }
        if (result != null || timer != null || isHost || asked == NEXT || asked == TOLD) {
            return false;
        }
        isCancelled = true;
        if (readerTask != null && readerTask.asked == BELOW) {
            readerTask.asked = 0;
        }
        for (int i = 1; readers != null && i < readers.size(); i += 2) {
            FFuture task = (FFuture) readers.get(i);
            if (task != null && task.asked == BELOW) {
                task.asked = 0;
            }
        }
        stop();
        return true;
    }

    /** Stops what it waits for, or itself: froglet_future_stop of froglet-rt.c, in its order. */
    private void stop() {
        Object cancelled = Result.err(Rt.error("Cancelled", "This Future was cancelled."));
        ArrayDeque<FFuture> stops = new ArrayDeque<>();
        stops.push(this);
        while (!stops.isEmpty()) {
            FFuture future = stops.pop();
            Object wait = future.wait;
            if (future.result != null) {
                continue;
            }
            if (wait instanceof FFuture) {
                FFuture below = (FFuture) wait;
                if (below.isHost) {
                    future.asked = NEXT;
                } else if (below != this && below.waits() == 1) {
                    future.asked = BELOW;
                    stops.push(below);
                } else {
                    below.detach(future, cancelled);
                    future.wait = Boolean.TRUE;
                    future.asked = TOLD;
                }
                continue;
            }
            if (wait == Boolean.TRUE) {
                if (future.asked != TOLD) {
                    future.asked = NEXT;
                }
                continue;
            }
            if (wait instanceof FList) {
                future.asked = NEXT;
                if (addAll(stops, (FList) wait)) {
                    continue;
                }
            }
            if (future.timer != null) {
                future.timer.stop();
            }
            future.asked = ENDED;
            future.settle(cancelled);
            if (wait instanceof Fn) {
                ((Fn) wait).call();
            }
        }
    }

    /** Adds the pending Futures of the list that only the Future made of them waits for, the first one last. False when another is
     *  pending: that Future then has to end without it. */
    private boolean addAll(ArrayDeque<FFuture> stops, FList children) {
        boolean alone = true;
        for (int i = children.size - 1; i >= 0; i--) {
            Object child = children.items[i];
            if (!(child instanceof FFuture) || ((FFuture) child).result != null) {
                continue;
            }
            FFuture future = (FFuture) child;
            int waits = future.waits();
            int first = i;
            for (int j = 0; waits > 1 && j < children.size; j++) {
                if (children.items[j] == child) {
                    first = Math.min(first, j);
                    waits -= j == i ? 0 : 1;
                }
            }
            if (first < i) {
                continue;
            }
            if (waits > 1 || future.isHost || future == this) {
                alone = false;
            } else {
                stops.push(future);
            }
        }
        return alone;
    }

    @Override
    public String toString() {
        return "<future>";
    }
}
