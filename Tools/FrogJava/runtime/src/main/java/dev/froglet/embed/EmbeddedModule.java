package dev.froglet.embed;

import dev.froglet.FrogletException;
import dev.froglet.FrogletModule;
import java.io.IOException;
import java.io.InputStream;
import java.io.UncheckedIOException;
import java.nio.file.ClosedWatchServiceException;
import java.nio.file.FileSystems;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.nio.file.StandardWatchEventKinds;
import java.nio.file.WatchEvent;
import java.nio.file.WatchKey;
import java.nio.file.WatchService;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Objects;
import java.util.concurrent.ConcurrentLinkedQueue;
import java.util.concurrent.CopyOnWriteArrayList;
import java.util.concurrent.locks.ReentrantLock;
import java.util.function.Function;

/**
 * A Froglet library run by the embedded FletVm: what a generated class's static {@code M} is. Generated code calls
 * {@link #enter}, the {@code arg} methods, {@link #invoke}, a {@code result} method and {@link #exit}, in that order;
 * nothing else should. Every module of the process shares one lock, FletVm's runtime being one per process.
 */
public final class EmbeddedModule implements FrogletModule {
    /** Held around every call into the native FletVm. */
    static final ReentrantLock LOCK = new ReentrantLock();

    /** Result and element kinds (Embed.flet's). */
    private static final long NULL = 0;
    private static final long BOOL = 1;
    private static final long INT = 2;
    private static final long FLOAT = 3;
    private static final long STRING = 4;
    private static final long LIST = 6;

    private final String name;
    private final String[] functionNames;
    private final long number;
    private volatile long[] functions;
    private volatile int generation;
    private final ConcurrentLinkedQueue<Long> released = new ConcurrentLinkedQueue<>();
    private final List<Runnable> listeners = new CopyOnWriteArrayList<>();
    private Watcher watcher;

    private EmbeddedModule(String name, String[] functionNames, long number) {
        this.name = name;
        this.functionNames = functionNames;
        this.number = number;
        this.functions = resolve();
    }

    /**
     * Loads the library {@code name} whose bytecode is the resource {@code resource} beside {@code owner} (the
     * generated class), its functions looked up by {@code functionNames}, the indexes the generated code passes to
     * {@link #invoke}. With {@code -Dfroglet.reload=<file or folder>} it loads that file instead and watches it.
     */
    public static EmbeddedModule open(Class<?> owner, String resource, String name, String[] functionNames) {
        Path watched = reloadPath(resource);
        Path bytecode = watched != null ? watched : extract(owner, resource);
        LOCK.lock();
        EmbeddedModule module;
        try {
            long number = FletVmNative.load(bytecode.toString());
            if (number == 0) {
                throw FletVmNative.lastFailure();
            }
            module = new EmbeddedModule(name, functionNames.clone(), number);
        } finally {
            LOCK.unlock();
        }
        if (watched != null) {
            module.watch(watched);
        }
        return module;
    }

    /** -Dfroglet.reload: a .fletbc file, or a folder holding {@code resource}'s file name. */
    private static Path reloadPath(String resource) {
        String setting = System.getProperty("froglet.reload");
        if (setting == null || setting.isEmpty()) {
            return null;
        }
        Path path = Path.of(setting).toAbsolutePath();
        String file = Path.of(resource).getFileName().toString();
        if (Files.isDirectory(path)) {
            Path candidate = path.resolve(file);
            return Files.isRegularFile(candidate) ? candidate : null;
        }
        return path.getFileName().toString().equals(file) ? path : null;
    }

    /** The resource copied to a temporary file: FletVm reads a bytecode file by its path. */
    private static Path extract(Class<?> owner, String resource) {
        try (InputStream in = owner.getResourceAsStream(resource)) {
            if (in == null) {
                throw new FrogletException("FLETJ1003", "the bytecode " + resource + " is not beside " + owner.getName()
                    + ": the library's jar is incomplete");
            }
            Path file = Files.createTempFile("froglet-", "-" + Path.of(resource).getFileName());
            file.toFile().deleteOnExit();
            Files.copy(in, file, StandardCopyOption.REPLACE_EXISTING);
            return file;
        } catch (IOException error) {
            throw new UncheckedIOException(error);
        }
    }

    private long[] resolve() {
        long[] resolved = new long[functionNames.length];
        for (int index = 0; index < functionNames.length; index++) {
            resolved[index] = FletVmNative.lookup(number, functionNames[index]);
        }
        return resolved;
    }

    // ── FrogletModule ─────────────────────────────────────────────────────────────────────────────────────────────

    @Override
    public String name() {
        return name;
    }

    @Override
    public String engine() {
        return "embedded";
    }

    @Override
    public int generation() {
        return generation;
    }

    @Override
    public void reload(Path bytecode) {
        Objects.requireNonNull(bytecode, "bytecode");
        LOCK.lock();
        try {
            if (FletVmNative.reload(number, bytecode.toAbsolutePath().toString()) == 0) {
                throw FletVmNative.lastFailure();
            }
            functions = resolve();
            generation++;
        } finally {
            LOCK.unlock();
        }
        for (Runnable listener : listeners) {
            listener.run();
        }
    }

    @Override
    public synchronized void watch(Path bytecode) {
        stopWatching();
        watcher = new Watcher(bytecode.toAbsolutePath());
        watcher.start();
    }

    @Override
    public synchronized void stopWatching() {
        if (watcher != null) {
            watcher.close();
            watcher = null;
        }
    }

    @Override
    public void onReload(Runnable listener) {
        listeners.add(Objects.requireNonNull(listener, "listener"));
    }

    /** Reloads when the watched file is written; a burst of writes is one reload, once the file stops changing. */
    private final class Watcher extends Thread {
        private final Path file;
        private final WatchService service;

        Watcher(Path file) {
            super("froglet-reload-" + name);
            setDaemon(true);
            this.file = file;
            try {
                this.service = FileSystems.getDefault().newWatchService();
                file.getParent().register(service, StandardWatchEventKinds.ENTRY_CREATE, StandardWatchEventKinds.ENTRY_MODIFY);
            } catch (IOException error) {
                throw new UncheckedIOException(error);
            }
        }

        @Override
        public void run() {
            long lastSize = -1;
            long lastModified = -1;
            try {
                for (;;) {
                    WatchKey key = service.take();
                    boolean ours = false;
                    for (WatchEvent<?> event : key.pollEvents()) {
                        if (event.context() instanceof Path changed && changed.getFileName().equals(file.getFileName())) {
                            ours = true;
                        }
                    }
                    key.reset();
                    if (!ours || !Files.isRegularFile(file)) {
                        continue;
                    }
                    // The writer is done when the size and the time are the same twice, 50 ms apart.
                    long size;
                    long modified;
                    do {
                        Thread.sleep(50);
                        size = Files.size(file);
                        modified = Files.getLastModifiedTime(file).toMillis();
                        Thread.sleep(50);
                    } while (size != Files.size(file) || modified != Files.getLastModifiedTime(file).toMillis());
                    if (size == lastSize && modified == lastModified) {
                        continue;
                    }
                    lastSize = size;
                    lastModified = modified;
                    try {
                        reload(file);
                        System.err.println("[froglet] " + name + " reloaded from " + file);
                    } catch (RuntimeException failure) {
                        System.err.println("[froglet] " + name + " was not reloaded, the old code stays: " + failure.getMessage());
                    }
                }
            } catch (InterruptedException | ClosedWatchServiceException stopped) {
                // stopWatching
            } catch (IOException error) {
                System.err.println("[froglet] " + name + " stopped watching " + file + ": " + error);
            }
        }

        void close() {
            try {
                service.close();
            } catch (IOException ignored) {
                // closing anyway
            }
            interrupt();
        }
    }

    // ── What generated code calls ─────────────────────────────────────────────────────────────────────────────────

    /** Starts a call: takes the lock and forgets stale arguments; handles let go since the last call are released. */
    public void enter() {
        LOCK.lock();
        try {
            Long handle;
            while ((handle = released.poll()) != null) {
                FletVmNative.release(handle);
            }
            FletVmNative.argClear();
        } catch (RuntimeException error) {
            LOCK.unlock();
            throw error;
        }
    }

    /** Ends a call, successful or not. */
    public void exit() {
        LOCK.unlock();
    }

    void releaseLater(long handle) {
        released.add(handle);
    }

    public void arg(long value) {
        FletVmNative.argInt(value);
    }

    public void arg(int value) {
        FletVmNative.argInt(value);
    }

    public void arg(double value) {
        FletVmNative.argFloat(value);
    }

    public void arg(float value) {
        FletVmNative.argFloat(value);
    }

    public void arg(boolean value) {
        FletVmNative.argBool(value);
    }

    /** A String, or null for a {@code String?}. */
    public void arg(String value) {
        if (value == null) {
            FletVmNative.argNull();
        } else {
            FletVmNative.argString(value);
        }
    }

    /** A boxed scalar for a {@code T?}: Long, Integer, Double, Float, Boolean, or null. */
    public void argBoxed(Object value) {
        switch (value) {
            case null -> FletVmNative.argNull();
            case Long number -> FletVmNative.argInt(number);
            case Integer number -> FletVmNative.argInt(number);
            case Double real -> FletVmNative.argFloat(real);
            case Float real -> FletVmNative.argFloat(real);
            case Boolean flag -> FletVmNative.argBool(flag);
            case String text -> FletVmNative.argString(text);
            default -> throw new IllegalArgumentException("not a Froglet scalar: " + value.getClass().getName());
        }
    }

    /** An object of a generated class, by its handle; null for an object that may be null. */
    public void arg(Handle handle) {
        if (handle == null) {
            FletVmNative.argNull();
            return;
        }
        if (FletVmNative.argHandle(number, handle.number) == 0) {
            throw FletVmNative.lastFailure();
        }
    }

    /** A list of scalars or Strings, copied into a new Froglet list; {@code null} for a {@code List<…>?} that is null. */
    public void argList(List<?> items) {
        argList(items, null);
    }

    /** A list, its objects turned into handles by {@code handles} (a generated class's own field). */
    public <T> void argList(List<T> items, Function<T, Handle> handles) {
        if (items == null) {
            FletVmNative.argNull();
            return;
        }
        long list = FletVmNative.listNew(number);
        if (list == 0) {
            throw FletVmNative.lastFailure();
        }
        try {
            for (T item : items) {
                long added = switch (item) {
                    case null -> FletVmNative.listAddNull(number, list);
                    case Long value -> FletVmNative.listAddInt(number, list, value);
                    case Integer value -> FletVmNative.listAddInt(number, list, value);
                    case Double value -> FletVmNative.listAddFloat(number, list, value);
                    case Float value -> FletVmNative.listAddFloat(number, list, value);
                    case Boolean value -> FletVmNative.listAddBool(number, list, value);
                    case String value -> FletVmNative.listAddString(number, list, value);
                    default -> {
                        if (handles == null) {
                            throw new IllegalArgumentException("not a Froglet value: " + item.getClass().getName());
                        }
                        yield FletVmNative.listAddHandle(number, list, handles.apply(item).number);
                    }
                };
                if (added == 0) {
                    throw FletVmNative.lastFailure();
                }
            }
            if (FletVmNative.argHandle(number, list) == 0) {
                throw FletVmNative.lastFailure();
            }
        } finally {
            FletVmNative.release(list);
        }
    }

    /**
     * Calls function {@code index} (of the generated {@code functionNames}) with the arguments given since
     * {@link #enter}.
     *
     * @throws FrogletException what the Froglet code threw, or FLETJ2002 when the reloaded code no longer has it
     */
    public void invoke(int index) {
        long function = functions[index];
        if (function < 0) {
            throw new FrogletException("FLETJ2002", name + " no longer has " + functionNames[index]
                + " (generation " + generation + "): regenerate the Java classes, or put it back");
        }
        if (FletVmNative.invoke(number, function) == 0) {
            throw FletVmNative.lastFailure();
        }
    }

    public long resultLong() {
        return FletVmNative.resultInt();
    }

    public int resultInt() {
        return (int) FletVmNative.resultInt();
    }

    public double resultDouble() {
        return FletVmNative.resultFloat();
    }

    public float resultFloat() {
        return (float) FletVmNative.resultFloat();
    }

    public boolean resultBoolean() {
        return FletVmNative.resultBool();
    }

    /** A String result; null when the Froglet code answered null (a {@code String?}). */
    public String resultString() {
        return FletVmNative.resultKind() == NULL ? null : FletVmNative.resultString();
    }

    public Long resultBoxedLong() {
        return FletVmNative.resultKind() == NULL ? null : FletVmNative.resultInt();
    }

    public Integer resultBoxedInt() {
        return FletVmNative.resultKind() == NULL ? null : (int) FletVmNative.resultInt();
    }

    public Double resultBoxedDouble() {
        return FletVmNative.resultKind() == NULL ? null : FletVmNative.resultFloat();
    }

    public Float resultBoxedFloat() {
        return FletVmNative.resultKind() == NULL ? null : (float) FletVmNative.resultFloat();
    }

    public Boolean resultBoxedBoolean() {
        return FletVmNative.resultKind() == NULL ? null : FletVmNative.resultBool();
    }

    /** An object result as a handle a generated class wraps; null for null. */
    public Handle resultHandle() {
        long handle = FletVmNative.resultHandle(number);
        return handle == 0 ? null : new Handle(this, handle);
    }

    /**
     * A list result copied into an unmodifiable Java list; null for null. Scalars and Strings become Long, Double,
     * Boolean, String; {@code narrow} is the element's kind (J long, I int, D double, F float, Z, S, L an object):
     * an Int item of a {@code List<Float>} becomes a Double, as Froglet lets a Float list hold Ints. Objects go
     * through {@code wrap}.
     */
    public <T> List<T> resultList(Function<Handle, T> wrap, char narrow) {
        if (FletVmNative.resultKind() != LIST) {
            return null;
        }
        long list = FletVmNative.resultHandle(number);
        try {
            long length = FletVmNative.listLength(number, list);
            List<Object> items = new ArrayList<>((int) Math.max(0, length));
            for (long index = 0; index < length; index++) {
                long kind = FletVmNative.listKind(number, list, index);
                Object item;
                if (kind == NULL) {
                    item = null;
                } else if (kind == BOOL) {
                    item = FletVmNative.listBool(number, list, index);
                } else if (kind == INT) {
                    long value = FletVmNative.listInt(number, list, index);
                    item = switch (narrow) {
                        case 'I' -> (Object) (int) value;
                        case 'D' -> (Object) (double) value;
                        case 'F' -> (Object) (float) value;
                        default -> (Object) value;
                    };
                } else if (kind == FLOAT) {
                    double value = FletVmNative.listFloat(number, list, index);
                    item = narrow == 'F' ? (Object) (float) value : (Object) value;
                } else if (kind == STRING) {
                    item = FletVmNative.listString(number, list, index);
                } else {
                    long handle = FletVmNative.listHandle(number, list, index);
                    if (wrap == null) {
                        FletVmNative.release(handle);
                        throw new FrogletException("FLETJ2005", "a list item of kind " + kind + " has no Java type here");
                    }
                    item = wrap.apply(new Handle(this, handle));
                }
                items.add(item);
            }
            @SuppressWarnings("unchecked")
            List<T> typed = (List<T>) Collections.unmodifiableList(items);
            return typed;
        } finally {
            FletVmNative.release(list);
        }
    }
}
