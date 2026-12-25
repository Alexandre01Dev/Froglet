package dev.froglet.rt;

import java.util.ArrayDeque;

/** A WorkerChannel: a queue between workers. Who waits is served first come, first served. */
public final class FChannel extends Native {
    private static int numbers;

    /** A receiver, or a sender while the channel is full: a Future of the thread that asked, or that thread itself, blocked. */
    private static final class Waiting {
        final Loop loop;
        final FFuture future;
        /** For {@code for await}: the end is a step too, not a failure. */
        final boolean isStep;
        Object value;
        boolean isServed;
        boolean isRefused;

        Waiting(Loop loop, FFuture future, boolean isStep) {
            this.loop = loop;
            this.future = future;
            this.isStep = isStep;
        }

        /** Under the lock: what it waited for has come, or the channel's end. */
        void serve(final Object value, final boolean isEnd) {
            if (loop == null) {
                this.value = value;
                isRefused = isEnd;
                isServed = true;
                Family.LOCK.notifyAll();
                return;
            }
            Family.post(loop, () -> {
                loop.awaited--;
                future.settle(answer(value, isEnd));
            });
        }

        Object answer(Object value, boolean isEnd) {
            return isStep ? Result.ok(new Step(value, isEnd)) : isEnd ? Result.err(closed(this.value == SENDER)) : Result.ok(value);
        }
    }

    /** What {@code for await} reads. */
    private static final class Step extends Native {
        private final Object value;
        private final boolean isDone;

        Step(Object value, boolean isDone) {
            this.value = value;
            this.isDone = isDone;
        }

        @Override
        protected String $typeName() {
            return "WorkerStep";
        }

        @Override
        Object member(String name, Object[] arguments) {
            return name.equals("value") ? value : name.equals("done") ? (Object) isDone : Members.MISSING;
        }

        @Override
        public String toString() {
            return isDone ? "WorkerStep(done)" : "WorkerStep(" + Text.str(value) + ")";
        }
    }

    private static final Object SENDER = new Object();
    private static final Object NOTHING = new Object();

    /** 0: no bound. */
    private final long capacity;
    private final int number;
    private final ArrayDeque<Object> items = new ArrayDeque<>();
    private final ArrayDeque<Waiting> receivers = new ArrayDeque<>();
    private final ArrayDeque<Object> sent = new ArrayDeque<>();
    private final ArrayDeque<Waiting> senders = new ArrayDeque<>();
    private boolean isClosed;

    FChannel(long capacity, boolean closesWhenIdle) {
        if (capacity < 0) {
            throw Rt.fail("FLET3002", "A WorkerChannel's capacity is 0, for no bound, or more.");
        }
        this.capacity = capacity;
        synchronized (Family.LOCK) {
            number = ++numbers;
        }
        if (closesWhenIdle) {
            Family.closeWhenIdle(this);
        }
    }

    @Override
    protected String $typeName() {
        return "WorkerChannel";
    }

    @Override
    public String toString() {
        return "<WorkerChannel #" + number + ">";
    }

    private static dev.froglet.FrogletException closed(boolean isSend) {
        return Rt.fail("ChannelClosed", isSend ? "This WorkerChannel is closed." : "This WorkerChannel is closed and empty.");
    }

    /** Refuses what cannot cross: {@code moved} is 1 for {@code move x}, 3 when its parts are known, 4 for a worker function. */
    private static void check(Object value, long moved) {
        if (moved % 2 == 1) {
            String problem = Crossing.unmovable(value, moved % 4 == 3);
            if (problem != null) {
                throw Rt.fail("FLET2043", "The value sent on a WorkerChannel cannot move: " + problem + ".");
            }
        } else if (moved == 4 && value instanceof Fn) {
            String problem = FWorker.uncapturable((Fn) value);
            if (problem != null) {
                throw Rt.fail("FLET2046", "The worker function sent on a WorkerChannel cannot cross: it captures " + problem + ".");
            }
        } else {
            String problem = Crossing.unshareable(value);
            if (problem != null) {
                throw Rt.fail("FLET2040", "The value sent on a WorkerChannel is " + problem + ", which cannot cross to another worker: "
                    + "give it up with 'move', or send an immutable value (a record, a PersistentList).");
            }
        }
    }

    private static Object held(Object value) {
        return value == null ? NOTHING : value;
    }

    private static Object given(Object held) {
        return held == NOTHING ? null : held;
    }

    /** Under the lock: puts the value in when there is room, or gives it to who waits for one. */
    private boolean put(Object value) {
        if (!receivers.isEmpty()) {
            receivers.poll().serve(value, false);
            return true;
        }
        if (capacity == 0 || items.size() < capacity) {
            items.add(held(value));
            return true;
        }
        return false;
    }

    /** Under the lock: the next value, whose place the first sender that waits takes. */
    private Object take() {
        Object value = given(items.poll());
        if (!senders.isEmpty()) {
            items.add(sent.poll());
            senders.poll().serve(null, false);
        }
        return value;
    }

    private Object send(Object value, long moved) {
        check(value, moved);
        Loop loop = Loop.current();
        FFuture future = new FFuture();
        synchronized (Family.LOCK) {
            if (isClosed) {
                future.settle(Result.err(closed(true)));
            } else if (put(value)) {
                future.settle(Result.ok(null));
            } else {
                Waiting waiting = new Waiting(loop, future, false);
                future.isHost = true;
                waiting.value = SENDER;
                wait(loop);
                sent.add(held(value));
                senders.add(waiting);
            }
        }
        return future;
    }

    private Object receive(boolean isStep) {
        Loop loop = Loop.current();
        Waiting waiting = new Waiting(loop, new FFuture(), isStep);
        synchronized (Family.LOCK) {
            if (!items.isEmpty()) {
                waiting.future.settle(waiting.answer(take(), false));
            } else if (isClosed) {
                waiting.future.settle(waiting.answer(null, true));
            } else {
                waiting.future.isHost = true;
                wait(loop);
                receivers.add(waiting);
            }
        }
        return waiting.future;
    }

    private static void wait(Loop loop) {
        Family.join(loop);
        loop.awaited++;
    }

    private Object sendBlocking(Object value, long moved) {
        check(value, moved);
        synchronized (Family.LOCK) {
            if (!isClosed && !put(value)) {
                Waiting waiting = new Waiting(null, null, false);
                sent.add(held(value));
                senders.add(waiting);
                block(waiting);
                if (!waiting.isRefused) {
                    return null;
                }
            }
            if (isClosed) {
                throw closed(true);
            }
        }
        return null;
    }

    private Object receiveBlocking() {
        synchronized (Family.LOCK) {
            if (!items.isEmpty()) {
                return take();
            }
            Waiting waiting = new Waiting(null, null, false);
            if (!isClosed) {
                receivers.add(waiting);
                block(waiting);
                if (!waiting.isRefused) {
                    return waiting.value;
                }
            }
            throw closed(false);
        }
    }

    private static void block(Waiting waiting) {
        try {
            while (!waiting.isServed) {
                Family.LOCK.wait();
            }
        } catch (InterruptedException stopped) {
            Thread.currentThread().interrupt();
            throw Rt.failure(stopped);
        }
    }

    /** Receivers see the end once it is empty; senders that wait fail, and what they held is dropped. */
    void close() {
        synchronized (Family.LOCK) {
            isClosed = true;
            while (!receivers.isEmpty()) {
                receivers.poll().serve(null, true);
            }
            while (!senders.isEmpty()) {
                senders.poll().serve(null, true);
            }
            sent.clear();
        }
    }

    @Override
    Object member(String name, Object[] a) {
        if (a == null) {
            return Members.MISSING;
        }
        switch (name) {
            case "send":
                return send(a[0], a.length > 1 ? Rt.toInt(a[1]) : 0);
            case "sendBlocking":
                return sendBlocking(a[0], a.length > 1 ? Rt.toInt(a[1]) : 0);
            case "trySend":
                check(a[0], 0);
                synchronized (Family.LOCK) {
                    return !isClosed && put(a[0]);
                }
            case "receive":
                return receive(false);
            case "next":
                return receive(true);
            case "receiveBlocking":
                return receiveBlocking();
            case "close":
                close();
                return null;
            case "isClosed":
                synchronized (Family.LOCK) {
                    return isClosed;
                }
            case "size":
                synchronized (Family.LOCK) {
                    return (long) items.size();
                }
            default:
                return Members.MISSING;
        }
    }
}
