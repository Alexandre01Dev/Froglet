import java.util.List;
import java.util.function.IntUnaryOperator;

/** Many calls, and long values. */
public class Load {
    public record Pair(String name, List<Integer> numbers) { }
    public static class Held {
        private final byte[] held = new byte[1000];
        public int size() { return held.length; }
    }

    public static String shout(String text) { return text.toUpperCase(); }
    public static Pair pair(Pair given) { return new Pair(given.name() + "!", given.numbers()); }
    public static Held held() { return new Held(); }
    public static int applied(IntUnaryOperator f, int x) { return f.applyAsInt(x); }
    public static void fail(int k) { throw new IllegalStateException("no " + k); }
    /** Work that takes a while. */
    public static int hashed(String text, int times) {
        int made = 0;
        for (int k = 0; k < times; k++) made = made * 31 + (text + k).hashCode();
        return made;
    }

    public static String echo(String text) { return text; }
    public static int characters(String text) { return text.codePointCount(0, text.length()); }
    /** Half of a character that Java writes in two: no text of Froglet has one. */
    public static String half() { return "a" + "🐸".charAt(0) + "b"; }
    public static List<Integer> counted(int n) { return java.util.stream.IntStream.range(0, n).boxed().toList(); }
    public static long summed(List<Integer> numbers) { long sum = 0; for (int one : numbers) sum += one; return sum; }
    public static double[] doubles(double[] given) { double[] made = given.clone(); for (int k = 0; k < made.length; k++) made[k] /= 2; return made; }
}
