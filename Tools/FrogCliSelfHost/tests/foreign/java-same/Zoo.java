import java.util.*;
import java.util.function.IntConsumer;

public class Zoo {
    /** Its price with the tax: made once. */
    public record Price(double amount) {
        public Price { amount = amount * 1.2; }
    }
    /** Checked, and kept as it is given. */
    public record Mark(int points, String by) {
        public Mark {
            if (points < 0 || points >= 100) throw new IllegalArgumentException("points: " + points);
        }
    }
    public record Pair(String first, String second) {
        public Pair(String first, String second) { this.first = second; this.second = first; }
    }
    public static Price price(double amount) { return new Price(amount); }
    public static String show(Price price) { return String.format(Locale.ROOT, "%.2f", price.amount()); }
    public static Pair pair(String a, String b) { return new Pair(a, b); }
    public static String said(Pair pair) { return pair.first() + " " + pair.second(); }

    public static class Shape {
        public String over(Object o) { return "object"; }
        public String near(long n) { return "long"; }
        public String only() { return "only"; }
    }
    public static class Big extends Shape {
        public String over(int o) { return "int in Big"; }
        public String over(String s) { return "text in Big"; }
        public String near(int n) { return "int in Big"; }
    }
    public static Shape give() { return new Big(); }

    public static String quote(char c) { return "the character '" + c + "'"; }
    public static String quote(String s) { return "the text \"" + s + "\""; }

    /** What is kept under a key. */
    public static class Cache<K, V> {
        private final Map<K, V> kept = new TreeMap<>();
        public Cache<K, V> put(K key, V value) { kept.put(key, value); return this; }
        public boolean has(K key) { return kept.containsKey(key); }
        public int size() { return kept.size(); }
        public <T> String type(T other) { return other.getClass().getSimpleName(); }
    }
    public static class Box<T> {
        private T value;
        public Box(T value) { this.value = value; }
        public T get() { return value; }
        public void set(T value) { this.value = value; }
    }
    public static Cache<Integer, String> frogs() { return new Cache<Integer, String>().put(1, "ana").put(2, "bo"); }
    public static Cache<Long, Double> ponds() { return new Cache<Long, Double>().put(1L, 1.5); }
    public static Box<Integer> three() { return new Box<>(3); }
    public static int doubled(Box<Integer> box) { return box.get() * 2; }
    public static Box<Long> large() { return new Box<>(3L); }
    public static long half(Box<Long> box) { return box.get() / 2; }
    public static String type(Object o) { return o.getClass().getSimpleName(); }

    public static byte[] frame() { return new byte[]{1, -1}; }
    public static byte last() { return -1; }
    public static int sum(byte[] bytes) { int s = 0; for (byte b : bytes) s += b; return s; }
    public static Object several() { return new Object[]{1, "one", new int[]{2, 3}}; }

    private static IntConsumer watch;
    /** Calls `watch` for each point that is made. */
    public static void onPoint(IntConsumer watch) { Zoo.watch = watch; }
    public record Point(int x, int y) {
        public Point { if (watch != null) watch.accept(x); }
    }
    public static int total(List<Point> points) { int sum = 0; for (Point point : points) sum += point.x(); return sum; }
}
