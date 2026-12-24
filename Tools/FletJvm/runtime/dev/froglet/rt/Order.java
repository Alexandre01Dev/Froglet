package dev.froglet.rt;

import java.util.Comparator;

/** The order of the keys of a sorted collection and of {@code list.sort()}: numbers by value, Strings by their units. */
final class Order {
    static final Comparator<Object> KEYS = new Comparator<Object>() {
        @Override
        public int compare(Object a, Object b) {
            return order(a, b);
        }
    };

    private Order() {
    }

    static boolean isKey(Object value) {
        return value instanceof Long || value instanceof String || (value instanceof Double && !((Double) value).isNaN());
    }

    static boolean sameKind(Object a, Object b) {
        return a instanceof String == b instanceof String;
    }

    static int order(Object a, Object b) {
        if (a instanceof String) {
            return ((String) a).compareTo((String) b);
        }
        if (a instanceof Long) {
            return b instanceof Long ? Long.compare((Long) a, (Long) b) : exact((Long) a, (Double) b);
        }
        if (b instanceof Long) {
            return -exact((Long) b, (Double) a);
        }
        double x = (Double) a;
        double y = (Double) b;
        return x < y ? -1 : x > y ? 1 : 0;
    }

    /** An Int against a Float without rounding the Int. */
    private static int exact(long a, double b) {
        if (b >= 9223372036854775808.0) {
            return -1;
        }
        if (b < -9223372036854775808.0) {
            return 1;
        }
        long whole = (long) b;
        if (a != whole) {
            return a < whole ? -1 : 1;
        }
        double rest = b - (double) whole;
        return rest > 0 ? -1 : rest < 0 ? 1 : 0;
    }
}
