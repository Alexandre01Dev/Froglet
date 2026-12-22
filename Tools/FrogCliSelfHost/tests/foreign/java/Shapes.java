import java.util.*;

/** Shapes of the plane, and every kind of value that crosses. */
public class Shapes {
    /** How many sides a square has. */
    public static final int SIDES = 4;
    public static final long FAR = 60L * 60 * 24 * 365;
    public static final double HALF = 0.5;
    public static final String TITLE = "shapes \"$x\" " + SIDES;
    public static final boolean READY = true;
    /** Where the plane starts: a value that Java makes. */
    public static final Point ORIGIN = new Point(0, 0);
    /** How many shapes were made. */
    public static int made;

    // ── Numbers, texts ──

    public static long add(int a, long b) { return a + b; }
    public static byte small(byte b, short s) { return (byte) (b + s); }
    public static float third(float x) { return x / 3; }
    public static boolean not(boolean b) { return !b; }
    public static char next(char c) { return (char) (c + 1); }
    public static String greet(String name) { return "Hello " + name + "!"; }
    public static int lengthOf(String text) { return text.length(); }
    public static CharSequence builder(CharSequence text) { return new StringBuilder(text).reverse(); }
    public static Integer boxed(Integer a, @Nullable Integer b) { return b == null ? a : a + b; }

    // ── Overloads ──

    public static int abs(int x) { return Math.abs(x); }
    public static long abs(long x) { return Math.abs(x); }
    public static float abs(float x) { return Math.abs(x); }
    public static double abs(double x) { return Math.abs(x); }
    public static String kind(String text) { return "text"; }
    public static String kind(List<String> texts) { return "list of " + texts.size(); }
    public static String kind(boolean b) { return "bool"; }
    public static String kind(Object any) { return "any " + any.getClass().getSimpleName(); }
    public static String kind(int a, int b) { return "two"; }

    // ── Several values ──

    public static double mean(double... values) { return Arrays.stream(values).average().orElse(0); }
    public static void sort(int[] numbers) { Arrays.sort(numbers); }
    public static void sortNames(String[] names) { Arrays.sort(names); }
    public static List<Integer> squares(int count) { List<Integer> all = new ArrayList<>(); for (int k = 0; k < count; k++) all.add(k * k); return all; }
    public static long total(Collection<Integer> numbers) { long sum = 0; for (int n : numbers) sum += n; return sum; }
    public static void addLast(List<String> names, String name) { names.add(name); }
    public static Map<String, List<Point>> byName(Map<String, Point> points) {
        Map<String, List<Point>> all = new LinkedHashMap<>();
        points.forEach((name, point) -> all.put(name.toUpperCase(Locale.ROOT), Arrays.asList(point, ORIGIN)));
        return all;
    }
    public static Set<String> letters(String text) { Set<String> all = new TreeSet<>(); for (char c : text.toCharArray()) all.add("" + c); return all; }
    public static byte[] bytes(byte[] given) { byte[] all = given.clone(); for (int k = 0; k < all.length; k++) all[k] ^= (byte) 0xFF; return all; }
    public static char[] shout(char[] text) { return new String(text).toUpperCase(Locale.ROOT).toCharArray(); }
    public static int[][] table(int rows, int columns) { int[][] all = new int[rows][columns]; for (int r = 0; r < rows; r++) for (int c = 0; c < columns; c++) all[r][c] = r * c; return all; }
    public static boolean[] flip(boolean[] flags) { for (int k = 0; k < flags.length; k++) flags[k] = !flags[k]; return flags; }
    public static String format(String format, Object... values) { return String.format(Locale.ROOT, format, values); }
    public static <T> T first(List<T> all) { return all.get(0); }
    public static <T extends Comparable<T>> T largest(Collection<T> all) { return Collections.max(all); }

    // ── Values that may not be there ──

    public static Optional<String> find(String name) { return name.isEmpty() ? Optional.empty() : Optional.of(name.toLowerCase(Locale.ROOT)); }
    public static @Nullable Point near(@Nullable Point point) { return point == null ? null : new Point(point.x() + 1, point.y()); }
    public static OptionalInt indexOf(String text, String part) { int at = text.indexOf(part); return at < 0 ? OptionalInt.empty() : OptionalInt.of(at); }
    public static String none() { return null; }
    public static List<String> holes() { return Arrays.asList("a", null); }

    // ── Records and enums ──

    /** A point of the plane.
     *  @param x to the right */
    public record Point(double x, double y) {
        /** How far it is from the start. */
        public double length() { return Math.hypot(x, y); }
        public Point plus(Point other) { return new Point(x + other.x, y + other.y); }
        public static Point polar(double radius, double degrees) { return new Point(radius * Math.cos(Math.toRadians(degrees)), radius * Math.sin(Math.toRadians(degrees))); }
    }
    public record Label(String text, @Nullable Color color, List<Point> at) { }

    public enum Color {
        RED("#f00"), GREEN("#0f0") { @Override public String shown() { return "grass"; } }, BLUE("#00f");
        private final String code;
        Color(String code) { this.code = code; }
        /** How it is written on the web. */
        public String code() { return code; }
        public String shown() { return name().toLowerCase(Locale.ROOT); }
    }
    public static Color opposite(Color color) { return color == Color.RED ? Color.GREEN : Color.RED; }
    public static List<Label> labels() { return Arrays.asList(new Label("a", Color.BLUE, Arrays.asList(ORIGIN)), new Label("b", null, new ArrayList<>())); }

    // ── Objects ──

    /** Something that has an area. */
    public interface Shape {
        double area();
        /** What to say of it. */
        default String label() { return "a shape of " + area(); }
    }
    public static class Circle implements Shape {
        /** How large it is. */
        public double radius;
        public final Point center;
        public Circle(double radius) { this(radius, ORIGIN); }
        public Circle(double radius, Point center) { if (radius < 0) throw new IllegalArgumentException("a circle of " + radius); this.radius = radius; this.center = center; made++; }
        public double area() { return Math.PI * radius * radius; }
        public Circle scaled(double by) { return new Circle(radius * by, center); }
        @Override public String toString() { return "Circle(" + radius + ")"; }
        @Override public boolean equals(Object other) { return other instanceof Circle && ((Circle) other).radius == radius; }
        @Override public int hashCode() { return Double.hashCode(radius); }
    }
    public static class Ring extends Circle {
        private final double hole;
        public Ring(double radius, double hole) { super(radius); this.hole = hole; }
        @Override public double area() { return super.area() - Math.PI * hole * hole; }
        public double hole() { return hole; }
        @Override public String toString() { return "Ring(" + radius + ", " + hole + ")"; }
    }
    public static Shape biggest(List<Shape> shapes) { return Collections.max(shapes, Comparator.comparingDouble(Shape::area)); }
    public static String describe(Shape shape) { return shape.label(); }
    public static List<Shape> all() { return Arrays.asList(new Circle(1), new Ring(2, 1), () -> 7); }
    public static Object something(int which) {
        switch (which) {
            case 0: return 5; case 1: return "five"; case 2: return 5.5; case 3: return Arrays.asList(1, "two", Arrays.asList(3)); case 4: return new Circle(5);
            case 5: return Color.BLUE; case 6: return new Point(5, 5); case 7: return Collections.singletonMap("five", 5L); case 8: return new StringBuilder("built"); case 9: return 'c';
            default: return null;
        }
    }
    public static String typeOf(Object any) { return any == null ? "null" : any.getClass().getName(); }

    // ── Names ──

    public static int include(int on) { return on; }
    public static String match(String var) { return var; }
    static int secret() { return 1; }
}
