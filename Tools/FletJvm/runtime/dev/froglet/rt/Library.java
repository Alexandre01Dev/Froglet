package dev.froglet.rt;

import dev.froglet.FrogletException;
import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.lang.ref.Reference;
import java.lang.ref.ReferenceQueue;
import java.lang.ref.WeakReference;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.nio.file.StandardCopyOption;
import java.util.Locale;

/**
 * A library compiled for the machine, as the classes of its jar reach it (frog build --lib --for java): the class that frog
 * writes for one extends this one, and declares its native methods. It knows the objects of the library that Java holds, and
 * lets go of each one that Java holds no more.
 */
public abstract class Library {
    /** What is wrong with an object that the program let go of (bindings/java.template says it too). */
    static final String GONE = "an object is used after Froglet.release let go of it";
    /**
     * Java's collector comes when Java's memory is short, and each of these objects takes little of it, however much it is in the
     * library: when there are so many, twice as many as it left the last time, it is asked to come.
     */
    private static final int MANY = 1 << 20;
    /** The types of the library, by the number they have in a shape (Wire). */
    final Class<?>[] types;
    private final ReferenceQueue<Held> gone = new ReferenceQueue<>();
    /** The objects held, by their identity: a list for each place. */
    private Entry[] table = new Entry[64];
    private int count;
    private int many = MANY;

    protected Library(Class<?>[] types) {
        this.types = types;
    }

    /** Reads a record or an enum. */
    protected abstract Object $read(int type, Wire from);

    /** An instance that holds nothing yet, for an object of the class that the library numbers {@code number}. */
    protected abstract Held $made(int number);

    /** Of what the library knows an object by: the number of its class, which object it is, and the end of it. */
    protected abstract int $number(long handle);

    protected abstract long $identity(long handle);

    protected abstract void $release(long handle);

    // Objects.

    private static final class Entry extends WeakReference<Held> {
        final long handle;
        final long identity;
        Entry next;

        Entry(Held object, long handle, long identity, ReferenceQueue<Held> gone) {
            super(object, gone);
            this.handle = handle;
            this.identity = identity;
        }
    }

    /** {@code object} stands for what the library just made. */
    final void hold(Held object, long handle) {
        letGo();
        if (count > many) {
            collect();
        }
        Entry entry = new Entry(object, handle, $identity(handle), gone);
        object.$handle = handle;
        synchronized (this) {
            add(entry);
        }
    }

    /** The object that the library gave: what stands for it already, or a new one; null for none. */
    public final Held object(long handle) {
        if (handle == 0) {
            return null;
        }
        letGo();
        long identity = $identity(handle);
        Held made;
        synchronized (this) {
            for (Entry entry = table[place(identity)]; entry != null; entry = entry.next) {
                Held known = entry.identity == identity ? entry.get() : null;
                if (known != null) {
                    $release(handle);
                    return known;
                }
            }
            made = $made($number(handle));
            made.$handle = handle;
            add(new Entry(made, handle, identity, gone));
        }
        return made;
    }

    private int place(long identity) {
        long mixed = identity * 0x9E3779B97F4A7C15L;
        return (int) (mixed >>> 32) & (table.length - 1);
    }

    /** First in its list: an object that a function met while its constructor ran is found under its own name from then on. */
    private void add(Entry entry) {
        if (count++ > table.length) {
            Entry[] old = table;
            table = new Entry[old.length * 4];
            for (Entry first : old) {
                for (Entry moved = first; moved != null; ) {
                    Entry next = moved.next;
                    int at = place(moved.identity);
                    moved.next = table[at];
                    table[at] = moved;
                    moved = next;
                }
            }
        }
        int at = place(entry.identity);
        entry.next = table[at];
        table[at] = entry;
    }

    private synchronized void remove(Entry entry) {
        int at = place(entry.identity);
        Entry before = null;
        for (Entry one = table[at]; one != entry; one = one.next) {
            before = one;
        }
        if (before == null) {
            table[at] = entry.next;
        } else {
            before.next = entry.next;
        }
        count--;
    }

    /** Lets go of the objects that nothing in Java holds any more. Out of the table first: the library may use their place again. */
    public final void letGo() {
        for (Reference<?> one = gone.poll(); one != null; one = gone.poll()) {
            letGo((Entry) one);
        }
    }

    private void letGo(Entry entry) {
        remove(entry);
        $release(entry.handle);
    }

    private void collect() {
        // One thread asks, and the others go on.
        synchronized (gone) {
            if (count <= many) {
                return;
            }
            System.gc();
            try {
                Reference<?> first = gone.remove(100);
                if (first != null) {
                    letGo((Entry) first);
                }
            } catch (InterruptedException stop) {
                Thread.currentThread().interrupt();
            }
            letGo();
            many = Math.max(MANY, (int) Math.min(2L * count, Integer.MAX_VALUE));
        }
    }

    /** Lets go of {@code object} although Java holds it. */
    final void release(Held object) {
        Entry entry;
        synchronized (this) {
            long handle = object.$handle;
            if (handle == 0) {
                return;
            }
            object.$handle = 0;
            entry = table[place($identity(handle))];
            while (entry.handle != handle) {
                entry = entry.next;
            }
        }
        // Not told by the queue any more.
        entry.clear();
        letGo(entry);
    }

    /** How many objects of the library Java holds. */
    public final synchronized int held() {
        return count;
    }

    // What a method of the library's classes needs.

    /** Where its arguments go, that the library is given as bytes. */
    public final Wire wire() {
        letGo();
        return new Wire(this);
    }

    /** What the library answered in bytes. */
    public final Object read(byte[] answer, String shape) {
        return new Wire(this, answer).read(shape, 0, false);
    }

    /** {@code value} when it is within the type {@code name}, FLET2005 when it is not. */
    public static long within(long value, long least, long most, String name) {
        if (value < least || value > most) {
            throw Rt.mismatch(name, value);
        }
        return value;
    }

    /** An object given as an interface, which a class of Java's own may have too. */
    public static Held held(Object value) {
        if (value == null || value instanceof Held) {
            return (Held) value;
        }
        throw new ClassCastException(value.getClass().getName() + " where an object of the library is needed");
    }

    // Called by the library's bridge (Tools/FletLlvm/runtime/bindings/java.template).

    /** Calls a function that Java gave the library: its answer as bytes. */
    static byte[] called(Lent function, byte[] arguments) {
        return function.call(arguments);
    }

    /** What a function threw, as the library is told of it: a code and a message. */
    static byte[] told(Throwable thrown) {
        Wire to = new Wire(null);
        to.data(codeOf(thrown).getBytes(StandardCharsets.UTF_8));
        to.data(messageOf(thrown).getBytes(StandardCharsets.UTF_8));
        return to.toBytes();
    }

    private static String codeOf(Throwable thrown) {
        if (thrown instanceof FrogletException) {
            return ((FrogletException) thrown).code();
        }
        String name = thrown.getClass().getSimpleName();
        return name.isEmpty() ? thrown.getClass().getName() : name;
    }

    private static String messageOf(Throwable thrown) {
        String message = thrown.getMessage();
        return message == null ? thrown.getClass().getName() : message;
    }

    /** What a call that failed throws: what a function threw on the way, when it is that which came through, or the failure. */
    static Throwable failure(String code, String message, Throwable raised) {
        if (raised != null && codeOf(raised).equals(code) && messageOf(raised).equals(message)) {
            return raised;
        }
        // A Result's Err may hold something that is no Error, and has no code: it is what throwing it would be.
        FrogletException failure = new FrogletException(code.isEmpty() ? "FLET4000" : code, message);
        // Its trace starts where the program called the library.
        StackTraceElement[] calls = failure.getStackTrace();
        int first = 0;
        while (first < calls.length && (calls[first].isNativeMethod() || calls[first].getClassName().startsWith("dev.froglet.rt."))) {
            first++;
        }
        StackTraceElement[] shown = new StackTraceElement[calls.length - first];
        System.arraycopy(calls, first, shown, 0, shown.length);
        failure.setStackTrace(shown);
        return failure;
    }

    // Loading.

    /**
     * The file of the library that the jar of {@code owner} holds for this machine, for System.load. A machine loads a file
     * once for each class loader, so each one that has the library's classes is given a copy of its own.
     */
    public static String unpacked(Class<?> owner, String name) {
        String system = System.getProperty("os.name", "").toLowerCase(Locale.ROOT);
        String processor = System.getProperty("os.arch", "").toLowerCase(Locale.ROOT);
        String machine = (system.startsWith("mac") ? "macos" : system.startsWith("windows") ? "windows" : system.replace(' ', '-')) + "-"
            + (processor.equals("aarch64") ? "arm64" : processor.equals("amd64") ? "x86_64" : processor);
        String file = machine.startsWith("windows") ? name + ".dll" : machine.startsWith("macos") ? "lib" + name + ".dylib" : "lib" + name + ".so";
        String inside = "native/" + machine + "/";
        String mark;
        long size;
        try (InputStream in = owner.getResourceAsStream(inside + file + ".id")) {
            if (in == null) {
                throw new UnsatisfiedLinkError("The jar of '" + name + "' holds no library for this machine, " + machine
                    + ": build it there with 'frog build --lib --for java', and put its folder " + inside + " in this jar.");
            }
            String[] words = new BufferedReader(new InputStreamReader(in, StandardCharsets.UTF_8)).readLine().split(" ");
            mark = words[0];
            size = Long.parseLong(words[1]);
        } catch (IOException wrong) {
            throw failed(name, wrong);
        }
        IOException first;
        try {
            return unpacked(owner, inside + file, folder(system).resolve(name + "-" + mark), file, size);
        } catch (IOException wrong) {
            first = wrong;
        }
        // Nothing can be written there: a folder of this process alone.
        try {
            Path own = Files.createTempDirectory("froglet");
            Path made = Paths.get(unpacked(owner, inside + file, own, file, size));
            own.toFile().deleteOnExit();
            made.toFile().deleteOnExit();
            return made.toString();
        } catch (IOException wrong) {
            throw failed(name, first);
        }
    }

    private static UnsatisfiedLinkError failed(String name, IOException wrong) {
        UnsatisfiedLinkError error = new UnsatisfiedLinkError("The library of '" + name + "' cannot be unpacked (" + wrong
            + "): name a folder that can be written with -Dfroglet.native=<folder>.");
        error.initCause(wrong);
        return error;
    }

    /** The user's folder of files that can be made again, as each system has it. */
    private static Path folder(String system) {
        String asked = System.getProperty("froglet.native");
        if (asked != null) {
            return Paths.get(asked).toAbsolutePath();
        }
        String home = System.getProperty("user.home", "");
        if (system.startsWith("mac")) {
            return Paths.get(home, "Library", "Caches", "froglet").toAbsolutePath();
        }
        String own = System.getenv(system.startsWith("windows") ? "LOCALAPPDATA" : "XDG_CACHE_HOME");
        return (own != null && !own.isEmpty() ? Paths.get(own, "froglet") : Paths.get(home, ".cache", "froglet")).toAbsolutePath();
    }

    private static String unpacked(Class<?> owner, String resource, Path folder, String file, long size) throws IOException {
        Files.createDirectories(folder);
        for (int copy = 0; ; copy++) {
            Path path = folder.resolve(copy == 0 ? file : copy + "-" + file);
            // Of the whole machine, which the classes of two class loaders are not.
            if (System.getProperties().putIfAbsent("dev.froglet.loaded:" + path, "") != null) {
                continue;
            }
            if (!isThere(path, size)) {
                Path part = Files.createTempFile(folder, file, null);
                try (InputStream in = owner.getResourceAsStream(resource)) {
                    if (in == null) {
                        throw new IOException("the jar has no " + resource);
                    }
                    Files.copy(in, part, StandardCopyOption.REPLACE_EXISTING);
                    Files.move(part, path, StandardCopyOption.ATOMIC_MOVE, StandardCopyOption.REPLACE_EXISTING);
                } catch (IOException wrong) {
                    Files.deleteIfExists(part);
                    // Another process was first.
                    if (!isThere(path, size)) {
                        throw wrong;
                    }
                }
            }
            return path.toString();
        }
    }

    private static boolean isThere(Path path, long size) throws IOException {
        return Files.isRegularFile(path) && Files.size(path) == size;
    }
}
