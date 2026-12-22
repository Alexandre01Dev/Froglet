package dev.froglet.rt;

import dev.froglet.FrogletException;
import java.io.PrintStream;
import java.math.BigDecimal;
import java.math.BigInteger;
import java.math.RoundingMode;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;

/** The text of every value, as print and interpolation write it, and the members of String. */
public final class Text {
    private Text() {
    }

    // The text of a value.

    public static String str(long value) {
        return Long.toString(value);
    }

    public static String str(boolean value) {
        return value ? "true" : "false";
    }

    public static String str(Object value) {
        if (value instanceof String) {
            return (String) value;
        }
        if (value instanceof Long) {
            return value.toString();
        }
        Display display = new Display();
        display.value(value, 0);
        return display.out.toString();
    }

    /** {@code +} of two Strings. */
    public static String join(Object a, Object b) {
        return ((String) a).concat((String) b);
    }

    /** One rendering: at most 16384 characters, 4096 values and 256 levels, and a value inside itself said as such. */
    static final class Display {
        private static final String LIMIT = "<output-limit>";
        final StringBuilder out = new StringBuilder();
        private int characters = 16384 - LIMIT.length();
        private int values = 4096;
        private boolean limited;
        private final ArrayList<Object> open = new ArrayList<>();

        boolean isLimited() {
            return limited;
        }

        Display text(String text) {
            if (limited || text.isEmpty()) {
                return this;
            }
            if (text.length() <= characters) {
                characters -= text.length();
                out.append(text);
                return this;
            }
            int end = characters;
            if (end > 0 && Character.isHighSurrogate(text.charAt(end - 1))) {
                end--;
            }
            out.append(text, 0, end).append(LIMIT);
            limited = true;
            return this;
        }

        private boolean enter(Object value) {
            for (Object other : open) {
                if (other == value) {
                    return false;
                }
            }
            open.add(value);
            return true;
        }

        private void leave() {
            open.remove(open.size() - 1);
        }

        void value(Object value, int depth) {
            if (limited) {
                return;
            }
            if (depth >= 256 || values == 0) {
                out.append(LIMIT);
                limited = true;
                return;
            }
            values--;
            if (value == null) {
                text("null");
            } else if (value instanceof String) {
                text((String) value);
            } else if (value instanceof Double) {
                text(str((double) (Double) value));
            } else if (value instanceof Shown) {
                Shown shown = (Shown) value;
                if (!shown.isComposite()) {
                    shown.show(this, depth);
                } else if (enter(value)) {
                    shown.show(this, depth);
                    leave();
                } else {
                    text(shown.cycle());
                }
            } else if (value instanceof FrogletException) {
                FrogletException error = (FrogletException) value;
                text("Error(").text(error.code()).text("): ").text(String.valueOf(error.getMessage()));
            } else if (value instanceof Ref) {
                text("<ref>");
            } else {
                text(value.toString());
            }
        }

        /** {@code open}, the items with commas between, {@code close}. */
        void sequence(String open, Object[] items, int count, String close, int depth) {
            text(open);
            for (int k = 0; k < count && !limited; k++) {
                if (k > 0) {
                    text(", ");
                }
                value(items[k], depth + 1);
            }
            text(close);
        }

        void entries(String open, Object[] keys, Object[] values, int count, String close, int depth) {
            text(open);
            for (int k = 0; k < count && !limited; k++) {
                if (k > 0) {
                    text(", ");
                }
                value(keys[k], depth + 1);
                text(": ");
                value(values[k], depth + 1);
            }
            text(close);
        }
    }

    // Floats: the shortest digits that read back as the same number.

    public static String str(double value) {
        if (value != value) {
            return "NaN";
        }
        if (Double.isInfinite(value)) {
            return value > 0 ? "Infinity" : "-Infinity";
        }
        if (value == 0) {
            return 1 / value < 0 ? "-0" : "0";
        }
        double size = Math.abs(value);
        String sign = value < 0 ? "-" : "";
        if (size >= 1e-3 && size < 1e15) {
            // A decimal of at most 15 digits that reads back is the shortest: no other so short does.
            long power = 1;
            for (int places = 0; places < 15; places++) {
                double scaled = size * power;
                if (scaled >= 1e15) {
                    break;
                }
                long whole = Math.round(scaled);
                if ((double) whole / power == size) {
                    return sign + plain(Long.toString(whole), places);
                }
                power *= 10;
            }
        }
        int[] exponent = new int[1];
        String digits = shortest(size, exponent);
        int point = exponent[0] + 1;
        if (point > Math.max(17, digits.length()) || point < -3) {
            int shown = point - 1;
            StringBuilder out = new StringBuilder(sign).append(digits.charAt(0));
            if (digits.length() > 1) {
                out.append('.').append(digits, 1, digits.length());
            }
            out.append('E').append(shown < 0 ? '-' : '+');
            shown = Math.abs(shown);
            return (shown < 10 ? out.append('0') : out).append(shown).toString();
        }
        return sign + (digits.length() <= point ? digits + zeros(point - digits.length()) : plain(digits, digits.length() - point));
    }

    private static String zeros(int count) {
        return repeated("0", count);
    }

    /** {@code digits} with a point before its last {@code places}. */
    private static String plain(String digits, int places) {
        if (places == 0) {
            return digits;
        }
        String full = digits.length() > places ? digits : zeros(places + 1 - digits.length()) + digits;
        int point = full.length() - places;
        return full.substring(0, point) + "." + full.substring(point);
    }

    /** Steele and White's digits, with exact integers: size is d.ddd times ten to the exponent. */
    private static String shortest(double size, int[] exponent) {
        long bits = Double.doubleToLongBits(size);
        long mantissa = bits & ((1L << 52) - 1);
        int biased = (int) (bits >> 52) & 0x7ff;
        boolean narrowBelow = mantissa == 0 && biased > 1;
        int binary = biased == 0 ? -1074 : biased - 1075;
        if (biased != 0) {
            mantissa |= 1L << 52;
        }
        boolean even = (mantissa & 1) == 0;
        int extra = narrowBelow ? 2 : 1;
        BigInteger number = BigInteger.valueOf(mantissa).shiftLeft(Math.max(binary, 0) + extra);
        BigInteger unit = BigInteger.ONE.shiftLeft(Math.max(-binary, 0) + extra);
        BigInteger below = BigInteger.ONE.shiftLeft(Math.max(binary, 0));
        BigInteger above = narrowBelow ? below.shiftLeft(1) : below;
        int k = (int) Math.ceil(Math.log10(size) - 1e-10);
        if (k >= 0) {
            unit = unit.multiply(BigInteger.TEN.pow(k));
        } else {
            BigInteger scale = BigInteger.TEN.pow(-k);
            number = number.multiply(scale);
            above = above.multiply(scale);
            below = below.multiply(scale);
        }
        while (number.add(above).compareTo(unit) >= (even ? 0 : 1)) {
            unit = unit.multiply(BigInteger.TEN);
            k++;
        }
        while (number.add(above).multiply(BigInteger.TEN).compareTo(unit) < (even ? 0 : 1)) {
            number = number.multiply(BigInteger.TEN);
            above = above.multiply(BigInteger.TEN);
            below = below.multiply(BigInteger.TEN);
            k--;
        }
        StringBuilder digits = new StringBuilder();
        while (true) {
            BigInteger[] parts = number.multiply(BigInteger.TEN).divideAndRemainder(unit);
            above = above.multiply(BigInteger.TEN);
            below = below.multiply(BigInteger.TEN);
            int digit = parts[0].intValue();
            number = parts[1];
            int left = number.compareTo(below);
            boolean low = even ? left <= 0 : left < 0;
            boolean high = number.add(above).compareTo(unit) >= (even ? 0 : 1);
            if (low || high) {
                if (low && high) {
                    int twice = number.shiftLeft(1).compareTo(unit);
                    if (twice > 0 || (twice == 0 && (digit & 1) != 0)) {
                        digit++;
                    }
                } else if (high) {
                    digit++;
                }
                exponent[0] = k - 1;
                return carried(digits, digit, exponent);
            }
            digits.append((char) ('0' + digit));
        }
    }

    /** The digits with the last one added, which rounding may have made a ten. */
    private static String carried(StringBuilder digits, int last, int[] exponent) {
        int digit = last;
        while (digit == 10) {
            if (digits.length() == 0) {
                exponent[0]++;
                return "1";
            }
            digit = digits.charAt(digits.length() - 1) - '0' + 1;
            digits.setLength(digits.length() - 1);
        }
        digits.append((char) ('0' + digit));
        int end = digits.length();
        while (end > 1 && digits.charAt(end - 1) == '0') {
            end--;
        }
        return digits.substring(0, end);
    }

    /** {@code number.toFixed(digits)}, as JavaScript writes it below 1e21: the exact number, half away from zero. */
    public static String toFixed(Object number, Object digits) {
        if (!(digits instanceof Long) || (Long) digits < 0 || (Long) digits > 20) {
            throw Rt.fail("FLET3002", "toFixed expects a digit count from 0 to 20.");
        }
        double value = Rt.number(number);
        if (value != value || Double.isInfinite(value)) {
            return str(value);
        }
        String text = new BigDecimal(Math.abs(value)).setScale((int) (long) (Long) digits, RoundingMode.HALF_UP).toPlainString();
        return value < 0 ? "-" + text : text;
    }

    // print.

    public static void print(String line) {
        byte[] bytes = (line + System.lineSeparator()).getBytes(StandardCharsets.UTF_8);
        PrintStream out = System.out;
        out.write(bytes, 0, bytes.length);
    }

    public static void print(long value) {
        print(Long.toString(value));
    }

    public static void print(Object value) {
        print(str(value));
    }

    public static void print(Object[] values) {
        StringBuilder line = new StringBuilder();
        for (int k = 0; k < values.length; k++) {
            if (k > 0) {
                line.append(' ');
            }
            line.append(str(values[k]));
        }
        print(line.toString());
    }

    // The members of String.

    private static String argument(String method, Object value) {
        if (value instanceof String) {
            return (String) value;
        }
        throw Rt.fail("FLET3002", method + " expects a String argument.");
    }

    static String at(String text, Object index) {
        int at = Rt.place(index, text.length());
        if (at < 0) {
            throw Rt.outside("String");
        }
        return text.substring(at, at + 1);
    }

    public static boolean contains(String text, Object part) {
        return text.contains(argument("contains", part));
    }

    public static boolean startsWith(String text, Object part) {
        return text.startsWith(argument("startsWith", part));
    }

    public static boolean endsWith(String text, Object part) {
        return text.endsWith(argument("endsWith", part));
    }

    public static long indexOf(String text, Object part) {
        return text.indexOf(argument("indexOf", part));
    }

    public static String substring(String text, long start) {
        return substring(text, start, text.length() - start, true);
    }

    public static String substring(String text, long start, long length) {
        return substring(text, start, length, false);
    }

    private static String substring(String text, long start, long length, boolean rest) {
        if (start < 0 || start > text.length()) {
            throw Rt.fail("FLET3002", "substring start must be within the String bounds.");
        }
        if (!rest && (length < 0 || length > text.length() - start)) {
            throw Rt.fail("FLET3002", "substring length must remain within the String bounds.");
        }
        return text.substring((int) start, (int) (start + length));
    }

    public static String replace(String text, Object old, Object with) {
        if (!(old instanceof String) || !(with instanceof String) || ((String) old).isEmpty()) {
            throw Rt.fail("FLET3002", "replace expects two Strings and a non-empty search value.");
        }
        return text.replace((String) old, (String) with);
    }

    private static boolean isSpace(char unit) {
        return unit == ' ' || (unit >= 9 && unit <= 13) || unit == 0x85 || unit == 0xA0 || unit == 0x1680
            || (unit >= 0x2000 && unit <= 0x200A) || unit == 0x2028 || unit == 0x2029 || unit == 0x202F || unit == 0x205F
            || unit == 0x3000;
    }

    public static String trim(String text) {
        int start = 0;
        int end = text.length();
        while (start < end && isSpace(text.charAt(start))) {
            start++;
        }
        while (end > start && isSpace(text.charAt(end - 1))) {
            end--;
        }
        return text.substring(start, end);
    }

    /** Each code point alone, in no language: "ß" stays itself, where Java's toUpperCase writes "SS". */
    private static String cased(String text, boolean upper) {
        StringBuilder out = null;
        for (int at = 0; at < text.length(); ) {
            int point = text.codePointAt(at);
            int mapped = upper ? Character.toUpperCase(point) : Character.toLowerCase(point);
            if (point == 0x131 || point == 0x130 || point == 0x17F || point == 0x212A) {
                mapped = point;
            }
            if (mapped != point && out == null) {
                out = new StringBuilder(text.length()).append(text, 0, at);
            }
            if (out != null) {
                out.appendCodePoint(mapped);
            }
            at += Character.charCount(point);
        }
        return out == null ? text : out.toString();
    }

    public static String toUpper(String text) {
        return cased(text, true);
    }

    public static String toLower(String text) {
        return cased(text, false);
    }

    public static long utf8Length(String text) {
        return utf8(text).length;
    }

    static byte[] utf8(String text) {
        return text.getBytes(StandardCharsets.UTF_8);
    }

    /** The longest String: .NET's, whatever Java allows. */
    private static final long LONGEST = 1073741791;

    static String repeated(String text, int count) {
        StringBuilder out = new StringBuilder(text.length() * Math.max(count, 0));
        for (int k = 0; k < count; k++) {
            out.append(text);
        }
        return out.toString();
    }

    public static String repeat(String text, Object count) {
        if (!(count instanceof Long)) {
            throw Rt.fail("FLET3002", "repeat expects an Int count.");
        }
        long times = (Long) count;
        if (times < 0) {
            throw Rt.fail("FLET3002", "repeat expects a count of zero or more.");
        }
        if (times == 0 || text.isEmpty()) {
            return "";
        }
        if (times > LONGEST / text.length()) {
            throw Rt.fail("FLET3002", "repeat would make a String longer than the longest String.");
        }
        return repeated(text, (int) times);
    }

    static String pad(String text, Object width, Object fill, boolean atStart) {
        String name = atStart ? "padStart" : "padEnd";
        if (!(width instanceof Long)) {
            throw Rt.fail("FLET3002", name + " expects an Int width.");
        }
        if (!(fill instanceof String)) {
            throw Rt.fail("FLET3002", name + " expects a String fill.");
        }
        long wanted = (Long) width;
        String with = (String) fill;
        if (wanted <= text.length() || with.isEmpty()) {
            return text;
        }
        if (wanted > LONGEST) {
            throw Rt.fail("FLET3002", name + " would make a String longer than the longest String.");
        }
        StringBuilder pad = new StringBuilder((int) wanted);
        int need = (int) wanted - text.length();
        while (pad.length() < need) {
            pad.append(with);
        }
        pad.setLength(need);
        return atStart ? pad.append(text).toString() : pad.insert(0, text).toString();
    }
}
