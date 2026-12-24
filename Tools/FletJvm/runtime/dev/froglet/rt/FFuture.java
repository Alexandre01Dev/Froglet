package dev.froglet.rt;

import java.util.ArrayList;
import java.util.List;

/** A Future: completes once with a Result. */
public final class FFuture extends Value {
    private Object result;
    private boolean isRead;
    private final List<Fn> waiting = new ArrayList<>();
    /** The timer it waits on, which cancel() stops. */
    Loop.Timer timer;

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
            throw Rt.fail("FLET2031", "This Future is already complete; its completer can complete it only once.");
        }
        if (!(result instanceof Result)) {
            throw Rt.fail("FLET2033", "A Future is completed with a Result, but received " + Rt.typeName(result) + ".");
        }
        of(future).settle(result);
    }

    void settle(Object result) {
        this.result = result;
        for (Fn callback : waiting) {
            Loop.schedule(callback, result);
        }
        waiting.clear();
        if (((Result) result).$tag != Result.OK) {
            Loop.failed(this);
        }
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

    public static void then(Object future, Object callback) {
        if (!(callback instanceof Fn)) {
            throw Rt.fail("FLET2028", "then needs a function of the runtime that runs it.");
        }
        FFuture source = of(future);
        source.isRead = true;
        if (source.result == null) {
            source.waiting.add((Fn) callback);
        } else {
            Loop.schedule((Fn) callback, source.result);
        }
    }

    public void detach() {
        isRead = true;
    }

    /** Stops the timer it waits on: true once, false for any other Future. */
    public boolean cancel() {
        return timer != null && result == null && timer.stop();
    }

    @Override
    public String toString() {
        return "<future>";
    }
}
