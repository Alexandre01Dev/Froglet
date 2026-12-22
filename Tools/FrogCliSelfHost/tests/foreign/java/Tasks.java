import java.io.IOException;
import java.util.*;
import java.util.concurrent.*;
import java.util.function.*;

/** Functions of the program that Java calls, errors, and what is to be closed. */
public class Tasks {
    // ── Functions ──

    public static List<String> map(List<String> names, Function<String, String> f) { List<String> all = new ArrayList<>(); for (String name : names) all.add(f.apply(name)); return all; }
    public static List<Integer> sorted(List<Integer> numbers, Comparator<Integer> by) { List<Integer> all = new ArrayList<>(numbers); all.sort(by.reversed()); return all; }
    public static int count(int times, IntPredicate test) { int n = 0; for (int k = 0; k < times; k++) if (test.test(k)) n++; return n; }
    public static void run(Runnable task) { task.run(); }
    public static double apply(double x, DoubleUnaryOperator f) { return f.applyAsDouble(x); }
    public static Shapes.Shape visit(Shapes.Shape shape, UnaryOperator<Shapes.Shape> f) { return f.apply(shape); }
    /** One of the file's own. */
    public interface Listener { void heard(String what, int times); }
    private static final List<Listener> listeners = new ArrayList<>();
    public static void listen(Listener listener) { listeners.add(listener); }
    public static void say(String what) { for (Listener listener : listeners) listener.heard(what, listeners.size()); }
    public static void forget() { listeners.clear(); }
    /** Goes on when the function fails. */
    public static String attempt(Runnable task) { try { task.run(); return "fine"; } catch (RuntimeException e) { return "caught " + e.getMessage(); } }
    public static void onThread(Runnable task) throws Exception {
        ExecutorService other = Executors.newSingleThreadExecutor();
        try { other.submit(task).get(); } catch (ExecutionException e) { throw (Exception) e.getCause(); } finally { other.shutdown(); }
    }
    public static @Nullable String maybe(@Nullable Supplier<String> supplier) { return supplier == null ? null : supplier.get(); }

    // ── Errors ──

    public static class TooBigException extends Exception { public TooBigException(String message) { super(message); } }
    public static void check(int n) throws TooBigException { if (n > 10) throw new TooBigException(n + " is too big 🐸"); }
    public static int divide(int a, int b) { return a / b; }
    public static void read(String path) throws IOException { throw new IOException(); }
    public static int deep(int n) { return deep(n + 1) + 1; }

    // ── Resources ──

    public static class Door implements AutoCloseable {
        private boolean open = true;
        public static int closed;
        public boolean isOpen() { return open; }
        @Override public void close() { if (open) closed++; open = false; }
    }
    public static int doorsClosed() { return Door.closed; }
}
