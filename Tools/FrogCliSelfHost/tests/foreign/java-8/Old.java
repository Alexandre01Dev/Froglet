import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.function.Function;

/** Written in what Java 8 has. */
public class Old {
    public enum Season { SPRING, SUMMER }

    public interface Named { String name(); default String greeting() { return "hello " + name(); } }

    public static class Frog implements Named, AutoCloseable {
        private final String name;
        private int jumps;
        public Frog(String name) { this.name = name; }
        @Override public String name() { return name; }
        public int jump(int times) { jumps += times; return jumps; }
        @Override public void close() { System.out.println(name + " leaves"); System.out.flush(); }
        @Override public String toString() { return "Frog(" + name + ")"; }
    }

    public static String version() { return System.getProperty("java.specification.version"); }
    public static long add(long a, int b) { return a + b; }
    public static Map<String, Integer> lengths(List<String> words) {
        Map<String, Integer> found = new HashMap<>();
        for (String word : words) found.put(word, word.length());
        return found;
    }
    public static List<String> each(List<String> words, Function<String, String> change) {
        List<String> out = new ArrayList<>();
        for (String word : words) out.add(change.apply(word));
        return out;
    }
    public static Season next(Season season) { return season == Season.SPRING ? Season.SUMMER : Season.SPRING; }
    public static Optional<String> first(List<String> words) { return words.isEmpty() ? Optional.empty() : Optional.of(words.get(0)); }
    public static int fails(String why) { throw new IllegalStateException(why); }
    public static int down(int n) { return down(n + 1) + 1; }
}
