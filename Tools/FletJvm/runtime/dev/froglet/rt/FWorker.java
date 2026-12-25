package dev.froglet.rt;

import dev.froglet.FrogletException;
import java.util.ArrayList;
import java.util.List;

/**
 * A Worker: a thread that runs one function of the program, with an event loop of its own. It shares the program's classes and
 * their static fields with the thread that made it: the compiler has refused every worker whose code reaches one that changes
 * (FLET1983).
 */
public final class FWorker extends Native {
    private static final long STACK = 256L << 20;
    private static int numbers;

    private final int number;
    private final String name;
    private boolean hasEnded;
    private boolean isObserved;
    private Object result;
    private FrogletException failure;
    /** The one that took a mutable result: it has one owner. */
    private Object owner;
    private final List<Runnable> joiners = new ArrayList<>();

    private FWorker(String name) {
        synchronized (Family.LOCK) {
            number = ++numbers;
        }
        this.name = name;
    }

    @Override
    protected String $typeName() {
        return "Worker";
    }

    @Override
    public String toString() {
        return "<Worker #" + number + ">";
    }

    /** What a function captured that cannot cross, or null. */
    static String uncapturable(Fn function) {
        for (Cell cell : function.$cells()) {
            String problem = Crossing.unshareable(cell.v);
            if (problem != null) {
                return problem;
            }
        }
        return null;
    }

    /** {@code Worker.spawn}, as the compiler calls it: a bit of {@code moved} and of {@code known} for each argument. */
    public static Object spawn(Object entry, Object affinity, long moved, long known, Object arguments) {
        if (!(entry instanceof Fn)) {
            throw Rt.fail("FLET2028", "Worker.spawn needs a function of this runtime to run.");
        }
        final Fn function = (Fn) entry;
        final Object[] given = ((FList) arguments).toArray();
        if (given.length != function.parameters()) {
            throw Rt.fail("FLET2029", "The worker's function expects " + function.parameters() + " argument(s), but received "
                + given.length + ".");
        }
        if (affinity instanceof FEnum && ((FEnum) affinity).variant().equals("Core")) {
            throw Rt.fail("WorkerAffinity", "Java offers no way to pin a thread to a core; ask for Affinity.Performance or Efficiency.");
        }
        for (int k = 0; k < given.length; k++) {
            boolean isMoved = k < 63 && (moved >> k & 1) != 0;
            boolean isKnown = k < 63 && (known >> k & 1) != 0;
            if (!isMoved && isKnown && given[k] instanceof Fn) {
                String problem = uncapturable((Fn) given[k]);
                if (problem != null) {
                    throw Rt.fail("FLET2046", "Argument " + (k + 1) + " of Worker.spawn is a worker function that cannot cross: it captures "
                        + problem + ".");
                }
                continue;
            }
            String problem = isMoved ? Crossing.unmovable(given[k], isKnown) : Crossing.unshareable(given[k]);
            if (problem != null && isMoved) {
                throw Rt.fail("FLET2043", "Argument " + (k + 1) + " of Worker.spawn cannot move to a worker: " + problem + ".");
            }
            if (problem != null) {
                throw Rt.fail("FLET2040", "Argument " + (k + 1) + " of Worker.spawn is " + problem + ", which cannot cross to a worker: "
                    + "give it up with 'move', or pass an immutable value (a record, a PersistentList).");
            }
        }
        String captured = uncapturable(function);
        if (captured != null) {
            throw Rt.fail("FLET2040", "The function given to Worker.spawn captures " + captured + ", which cannot cross to a worker.");
        }
        final Loop parent = Loop.current();
        final Loop loop = new Loop();
        final FWorker worker = new FWorker(function.$name());
        // Before its thread runs: until then this one, waiting alone, would look like a deadlock.
        Family.join(parent);
        Family.join(loop);
        parent.awaited++;
        parent.workers.add(worker);
        Thread thread = new Thread(null, () -> worker.run(function, given, loop, parent), "Froglet worker #" + worker.number, STACK);
        // The program waits for its workers itself; a Java program that uses a library ends when it wants to.
        thread.setDaemon(true);
        thread.start();
        return worker;
    }

    public static Object channel() {
        return new FChannel(0, false);
    }

    public static Object channel(Object capacity) {
        return new FChannel(capacity == null ? 0 : Rt.toInt(capacity), false);
    }

    public static Object channel(Object capacity, Object closesWhenIdle) {
        return new FChannel(capacity == null ? 0 : Rt.toInt(capacity), closesWhenIdle != null && Rt.toBool(closesWhenIdle));
    }

    private void run(Fn function, Object[] arguments, final Loop loop, final Loop parent) {
        loop.enter();
        Object given = null;
        FrogletException wrong = null;
        try {
            given = function.callAll(arguments);
            if (given instanceof FFuture) {
                ((FFuture) given).detach();
            }
            Loop.run();
            if (given instanceof FFuture) {
                if (!((FFuture) given).isComplete()) {
                    throw Rt.fail("FLET2042", "The worker's async function never completed: it waits for something no runtime will produce.");
                }
                given = Bridge.result(((FFuture) given).result());
            }
            String problem = Crossing.unreturnable(given);
            if (problem != null) {
                throw Rt.fail("FLET2040", "The worker returned " + problem + ", which cannot cross back to the runtime that joins it.");
            }
        } catch (Throwable thrown) {
            FrogletException first = Rt.failure(thrown);
            // The code and the message cross, not an instance of a class of the program.
            wrong = new FrogletException(first.code(), first.getMessage());
            wrong.setStackTrace(first.getStackTrace());
        }
        synchronized (Family.LOCK) {
            result = given;
            failure = wrong;
            hasEnded = true;
            for (Runnable joiner : joiners) {
                joiner.run();
            }
            joiners.clear();
            Family.post(parent, () -> parent.awaited--);
            Family.leave(loop);
        }
    }

    /** Under the lock, once it has ended: its result for {@code who}, or its failure thrown. */
    private Object taken(Object who) {
        if (failure != null) {
            throw failure;
        }
        if (owner != who && Crossing.unshareable(result) != null) {
            if (owner != null) {
                throw Rt.fail("FLET2044", "Worker #" + number + " returned a mutable value, and another runtime already took it: a mutable "
                    + "value has one owner. Join the worker from one runtime, or return an immutable value (a record, a PersistentList) "
                    + "that every joiner can share.");
            }
            owner = who;
        }
        return result;
    }

    private Object join() {
        final Loop loop = Loop.current();
        final FFuture future = new FFuture();
        future.isHost = true;
        Runnable joiner = () -> Family.post(loop, () -> {
            loop.awaited--;
            Object answer;
            synchronized (Family.LOCK) {
                try {
                    answer = Result.ok(taken(loop));
                } catch (FrogletException wrong) {
                    answer = Result.err(wrong);
                }
            }
            future.settle(answer);
        });
        Family.join(loop);
        loop.awaited++;
        synchronized (Family.LOCK) {
            isObserved = true;
            if (hasEnded) {
                joiner.run();
            } else {
                joiners.add(joiner);
            }
        }
        return future;
    }

    private Object joinBlocking() {
        if (Thread.currentThread().getName().equals("Froglet worker #" + number)) {
            throw Rt.fail("FLET2045", "A worker cannot join itself: it would wait for its own end.");
        }
        synchronized (Family.LOCK) {
            isObserved = true;
            try {
                while (!hasEnded) {
                    Family.LOCK.wait();
                }
            } catch (InterruptedException stopped) {
                Thread.currentThread().interrupt();
                throw Rt.failure(stopped);
            }
            return taken(Loop.current());
        }
    }

    /** The failure of a worker that has ended and that nothing joined, or null. */
    FrogletException unread() {
        synchronized (Family.LOCK) {
            return !hasEnded || failure == null || isObserved ? null : Rt.fail("FLET2041", "Worker #" + number + " (" + name
                + ") failed and nothing joined it: " + failure.code() + ": " + failure.getMessage());
        }
    }

    @Override
    Object member(String called, Object[] arguments) {
        if (arguments == null) {
            return Members.MISSING;
        }
        switch (called) {
            case "join":
                return join();
            case "joinBlocking":
                return joinBlocking();
            case "isRunning":
                synchronized (Family.LOCK) {
                    return !hasEnded;
                }
            case "placement":
                return "any core (Java offers no placement)";
            case "tier":
                return "jvm";
            default:
                return Members.MISSING;
        }
    }
}
