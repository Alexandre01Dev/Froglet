import java.util.*;
import java.util.function.*;

/** A Java file beside a program: every kind of value, once. */
public class Pond {
    public static final int DEPTH = 3;
    public static int count;

    /** Java's own integers are 32 bits wide: a sum that is too large turns round. */
    public static int add(int a, int b) { return a + b; }
    public static String greet(String name) { return "Hello " + name; }
    public static void sort(int[] numbers) { Arrays.sort(numbers); }
    public static Map<String, List<Integer>> lengths(List<String> words) {
        Map<String, List<Integer>> all = new LinkedHashMap<>();
        for (String word : words) all.computeIfAbsent(word.substring(0, 1), k -> new ArrayList<>()).add(word.length());
        return all;
    }
    public static Optional<String> find(String text) { return text.isEmpty() ? Optional.empty() : Optional.of(text.toUpperCase()); }
    public static String missing() { return null; }

    public enum Size { SMALL, LARGE }
    public static Size other(Size size) { return size == Size.SMALL ? Size.LARGE : Size.SMALL; }

    public interface Swimmer { double speed(); default String shown() { return "swims at " + speed(); } }
    public static class Frog implements Swimmer {
        private final String name;
        public int jumps;
        public Frog(String name) { if (name.isEmpty()) throw new IllegalArgumentException("a frog has a name"); this.name = name; count++; }
        public Frog jump() { jumps++; return this; }
        public double speed() { return 1.5; }
        @Override public String toString() { return "Frog " + name; }
        @Override public boolean equals(Object other) { return other instanceof Frog && ((Frog) other).name.equals(name); }
        @Override public int hashCode() { return name.hashCode(); }
    }
    public static class Tadpole extends Frog { public Tadpole() { super("tadpole"); } @Override public double speed() { return 0.5; } }
    public static Swimmer slowest(List<Swimmer> all) { return Collections.min(all, Comparator.comparingDouble(Swimmer::speed)); }

    public static List<String> map(List<String> all, Function<String, String> f) { List<String> out = new ArrayList<>(); for (String one : all) out.add(f.apply(one)); return out; }
    public static List<Integer> down(List<Integer> all, Comparator<Integer> by) { List<Integer> out = new ArrayList<>(all); out.sort(by.reversed()); return out; }
    public static long many(int times, IntUnaryOperator f) { long sum = 0; for (int k = 0; k < times; k++) sum += f.applyAsInt(k); return sum; }
}
