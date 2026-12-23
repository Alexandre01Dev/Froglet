package com.acme.scoring;

import dev.froglet.embed.EmbeddedModule;
import dev.froglet.embed.Handle;

/** An object of the Froglet class, held in the machine (see {@link Scoring}). */
public final class Counter {
    private static final EmbeddedModule M = Scoring.M;
    final Handle handle;

    private Counter(Handle handle) {
        this.handle = handle;
        handle.bind(this);
    }

    public Counter(String name) {
        this(Scoring.call(9, () -> M.arg(name), M::resultHandle));
    }

    static Counter of(Handle handle) {
        return handle == null ? null : new Counter(handle);
    }

    public static Counter withPoints(String name, long points) {
        return of(Scoring.call(10, () -> { M.arg(name); M.arg(points); }, M::resultHandle));
    }

    public long add(long points) {
        return Scoring.call(11, () -> { M.arg(handle); M.arg(points); }, M::resultLong);
    }

    public String getName() {
        return Scoring.call(12, () -> M.arg(handle), M::resultString);
    }

    public long getTotal() {
        return Scoring.call(13, () -> M.arg(handle), M::resultLong);
    }

    public void setTotal(long total) {
        Scoring.call(14, () -> { M.arg(handle); M.arg(total); }, () -> null);
    }
}
