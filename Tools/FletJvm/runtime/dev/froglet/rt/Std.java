package dev.froglet.rt;

/** The functions every program has without an include, and those of std.math. */
public final class Std {
    private Std() {
    }

    public static long len(Object value) {
        if (value instanceof String) {
            return ((String) value).length();
        }
        if (value instanceof Counted) {
            return ((Counted) value).count();
        }
        throw Rt.fail("FLET3002", "len expects a String or a collection, but received '" + Rt.typeName(value) + "'.");
    }

    public static long toInt(double value) {
        // -2^63 and 2^63 are Floats exactly; NaN fails both tests.
        if (value >= -9223372036854775808.0 && value < 9223372036854775808.0) {
            return (long) value;
        }
        throw Rt.fail("FLET2009", "Cannot convert " + Text.str(value) + " to Int" + (value - value != 0 ? "."
            : ": it is outside the Int range " + Long.MIN_VALUE + ".." + Long.MAX_VALUE + "."));
    }

    public static long toInt(Object value) {
        if (value instanceof Long) {
            return (Long) value;
        }
        if (value instanceof Double) {
            return toInt((double) (Double) value);
        }
        throw Rt.fail("FLET3002", "Int expects a number, but received '" + Rt.typeName(value) + "'.");
    }

    public static double toFloat(Object value) {
        if (Rt.isNumber(value)) {
            return Rt.number(value);
        }
        throw Rt.fail("FLET3002", "Float expects a number, but received '" + Rt.typeName(value) + "'.");
    }

    public static FList range(Object start, Object end) {
        return range(start, end, 1L);
    }

    public static FList range(Object start, Object end, Object step) {
        long first = Rt.toInt(start);
        long limit = Rt.toInt(end);
        long by = Rt.step(Rt.toInt(step));
        if (by > 0 ? first >= limit : first <= limit) {
            return new FList();
        }
        // The distance fits an unsigned 64-bit number whatever the bounds.
        long distance = by > 0 ? limit - first : first - limit;
        long size = by == Long.MIN_VALUE ? by : Math.abs(by);
        long count = Long.divideUnsigned(distance - 1, size) + 1;
        if (count < 0 || count > FList.LONGEST) {
            throw Rt.fail("FLET3002", "range(" + first + ", " + limit + ", " + by + ") would hold "
                + Long.toUnsignedString(count) + " values, more than a List can.");
        }
        Object[] values = new Object[(int) count];
        long at = first;
        for (int k = 0; k < values.length; k++) {
            values[k] = at;
            at += by;
        }
        return new FList(values);
    }

    // min, max, clamp. Java's own agree with .NET's on NaN and on -0.

    private static Object extreme(String name, Object a, Object b, boolean isMax) {
        if (!Rt.isNumber(a) || !Rt.isNumber(b)) {
            throw Rt.fail("FLET3002", name + " expects two numbers or one List, Set or Deque of numbers, but received '"
                + Rt.typeName(a) + "' and '" + Rt.typeName(b) + "'.");
        }
        if (a instanceof Long && b instanceof Long) {
            return isMax ? Math.max((Long) a, (Long) b) : Math.min((Long) a, (Long) b);
        }
        return isMax ? Math.max(Rt.number(a), Rt.number(b)) : Math.min(Rt.number(a), Rt.number(b));
    }

    private static Object extreme(String name, Object values, boolean isMax) {
        if (!(values instanceof Walked) || values instanceof Keyed && !Rt.typeName(values).equals("SortedSet") || values instanceof FSlots) {
            throw Rt.fail("FLET3002", name + " with one argument expects a List, Set or Deque of numbers, but received '"
                + Rt.typeName(values) + "'.");
        }
        Walked walked = (Walked) values;
        if (walked.count() == 0) {
            throw Rt.fail("FLET2507", name + "() requires a non-empty collection.");
        }
        Object best = null;
        for (int k = 0; k < walked.count(); k++) {
            Object value = walked.walk(k);
            if (!Rt.isNumber(value)) {
                throw Rt.fail("FLET3002", name + " expects a collection of numbers, but it holds a '" + Rt.typeName(value) + "'.");
            }
            best = k == 0 ? value : extreme(name, best, value, isMax);
        }
        return best;
    }

    public static Object min(Object values) {
        return extreme("min", values, false);
    }

    public static Object max(Object values) {
        return extreme("max", values, true);
    }

    public static Object min(Object a, Object b) {
        return extreme("min", a, b, false);
    }

    public static Object max(Object a, Object b) {
        return extreme("max", a, b, true);
    }

    public static Object clamp(Object value, Object low, Object high) {
        if (!Rt.isNumber(value) || !Rt.isNumber(low) || !Rt.isNumber(high)) {
            throw Rt.fail("FLET3002", "clamp expects three numbers, but received '" + Rt.typeName(value) + "', '"
                + Rt.typeName(low) + "' and '" + Rt.typeName(high) + "'.");
        }
        boolean isInt = value instanceof Long && low instanceof Long && high instanceof Long;
        double least = Rt.number(low);
        double most = Rt.number(high);
        if (isInt ? (Long) low > (Long) high : !(least <= most)) {
            throw Rt.fail("FLET3002", "clamp requires minimum <= maximum, neither of them NaN, but received "
                + Text.str(low) + " and " + Text.str(high) + ".");
        }
        if (isInt) {
            return Math.min(Math.max((Long) value, (Long) low), (Long) high);
        }
        return Math.min(Math.max(Rt.number(value), least), most);
    }

    public static long clamp(long value, long low, long high) {
        return low <= high ? Math.min(Math.max(value, low), high) : (Long) clamp((Object) value, (Object) low, (Object) high);
    }

    public static double clamp(double value, double low, double high) {
        return low <= high ? Math.min(Math.max(value, low), high) : (Double) clamp((Object) value, (Object) low, (Object) high);
    }

    public static Object panic(Object message) {
        throw Rt.fail("FLET2010", Rt.toText(message));
    }

    public static void check(Object condition) {
        check(condition, "Assertion failed");
    }

    public static void check(Object condition, Object message) {
        if (!Rt.toBool(condition)) {
            throw Rt.fail("FLET2011", Rt.toText(message));
        }
    }

    private static final long START = System.nanoTime();

    /** The clock, in seconds since the program started. */
    public static double now() {
        return (System.nanoTime() - START) / 1e9;
    }

    public static long cpuCount() {
        return Runtime.getRuntime().availableProcessors();
    }

    public static FList toUtf8(Object text) {
        if (!(text instanceof String)) {
            throw Rt.fail("FLET2005", "toUtf8 expects a String, found '" + Rt.typeName(text) + "'.");
        }
        return bytes(Text.utf8((String) text));
    }

    static FList bytes(byte[] bytes) {
        Object[] values = new Object[bytes.length];
        for (int k = 0; k < values.length; k++) {
            values[k] = (long) (bytes[k] & 0xFF);
        }
        return new FList(values);
    }

    public static String fromUtf8(Object bytes) {
        if (!(bytes instanceof FList)) {
            throw Rt.fail("FLET2005", "fromUtf8 expects a List<UInt8>, found '" + Rt.typeName(bytes) + "'.");
        }
        return Sys.text(bytesOf((FList) bytes, "FLET2005", "fromUtf8 expects bytes from 0 to 255; element ", " is not one."));
    }

    static byte[] bytesOf(FList list, String code, String before, String after) {
        byte[] bytes = new byte[list.size];
        for (int k = 0; k < bytes.length; k++) {
            Object value = list.items[k];
            if (!(value instanceof Long) || (Long) value < 0 || (Long) value > 255) {
                throw Rt.fail(code, before + k + after);
            }
            bytes[k] = (byte) (long) (Long) value;
        }
        return bytes;
    }

    // Collections made by name: Set(), PersistentList(source)...

    public static Object collection(int kind) {
        switch (kind) {
            case 17:
                return new FSet();
            case 18:
                return new FDeque();
            case 19:
                return new FQueue();
            case 20:
                return FVector.EMPTY;
            case 21:
                return FDict.EMPTY;
            case 22:
                return new FSorted(false);
            case 23:
                return new FSorted(true);
            default:
                return new FSlots();
        }
    }

    public static Object collection(Object source, int kind) {
        return kind == 20 ? FVector.from(source) : FDict.from(source);
    }

    // std.math, where Java's own function differs.

    /** Half away from zero. */
    public static double round(double value) {
        double whole = Math.rint(value);
        if (Math.abs(value - whole) == 0.5) {
            whole = value + Math.copySign(0.5, value);
        }
        return whole == 0 ? Math.copySign(0.0, value) : whole;
    }

    /** As C: 1 to any power, and -1 to an infinite one, is 1. */
    public static double pow(double x, double y) {
        if (x == 1 || (x == -1 && Double.isInfinite(y))) {
            return 1;
        }
        int whole = (int) y;
        if (whole == y && whole != 0 && whole >= -512 && whole <= 512) {
            double power = power(Math.abs(x), Math.abs(whole), whole < 0);
            if (power == power) {
                return x < 0 && whole % 2 != 0 ? -power : power;
            }
        }
        return StrictMath.pow(x, y);
    }

    /**
     * {@code x} to the {@code n}, in pairs of doubles whose sum has twice the digits: the last digit is right, which Java's own
     * power does not promise ({@code pow(10, -30)} is not 1E-30 there). NaN when a step is too large or too small for it.
     */
    private static double power(double x, int n, boolean isInverse) {
        double high = 1;
        double low = 0;
        double baseHigh = x;
        double baseLow = 0;
        for (int left = n; ; ) {
            if ((left & 1) != 0) {
                double product = high * baseHigh;
                double rest = rest(high, baseHigh, product) + (high * baseLow + low * baseHigh);
                high = product + rest;
                low = rest - (high - product);
            }
            left >>= 1;
            if (left == 0) {
                break;
            }
            double square = baseHigh * baseHigh;
            double rest = rest(baseHigh, baseHigh, square) + 2 * baseHigh * baseLow;
            baseHigh = square + rest;
            baseLow = rest - (baseHigh - square);
            if (!(baseHigh > 1e-140 && baseHigh < 1e290)) {
                return Double.NaN;
            }
        }
        if (!(high > 1e-140 && high < 1e290)) {
            return Double.NaN;
        }
        if (!isInverse) {
            return high + low;
        }
        double first = 1 / high;
        double off = -rest(first, high, first * high) - (first * high - 1) - first * low;
        return first + off / high;
    }

    /** What the product {@code p} of {@code a} and {@code b} left out. */
    private static double rest(double a, double b, double p) {
        double cut = 134217729 * a;
        double aHigh = cut - (cut - a);
        double aLow = a - aHigh;
        cut = 134217729 * b;
        double bHigh = cut - (cut - b);
        double bLow = b - bHigh;
        return ((aHigh * bHigh - p) + aHigh * bLow + aLow * bHigh) + aLow * bLow;
    }
}
