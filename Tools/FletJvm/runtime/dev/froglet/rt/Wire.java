package dev.froglet.rt;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;

/**
 * Values on their way to a library compiled for the machine, or from it, as bytes (Docs/froglet/c-abi.md, "Values as bytes").
 * Their shape is in the letters of {@link Bridge}, but for a type of the library: {@code Tn;} is the record or the enum, and
 * {@code On;} the class, that has the number n among them.
 */
public final class Wire {
    private final Library library;
    private ByteBuffer bytes;
    /** The objects written: in use until the call ends, as this is. */
    private List<Object> lent;

    Wire(Library library) {
        this.library = library;
        this.bytes = ByteBuffer.allocate(64).order(ByteOrder.LITTLE_ENDIAN);
    }

    Wire(Library library, byte[] given) {
        this.library = library;
        this.bytes = ByteBuffer.wrap(given).order(ByteOrder.LITTLE_ENDIAN);
    }

    // Writing.

    private ByteBuffer room(int more) {
        if (bytes.remaining() < more) {
            long needed = (long) bytes.position() + more;
            if (needed > Integer.MAX_VALUE - 16) {
                throw new OutOfMemoryError("a value of more than two billion bytes");
            }
            ByteBuffer larger = ByteBuffer.allocate((int) Math.min(Math.max(needed, 2L * bytes.capacity()), Integer.MAX_VALUE - 16));
            larger.order(ByteOrder.LITTLE_ENDIAN).put(bytes.array(), 0, bytes.position());
            bytes = larger;
        }
        return bytes;
    }

    public void whole(long value) {
        room(8).putLong(value);
    }

    public void real(double value) {
        room(8).putDouble(value);
    }

    public void truth(boolean value) {
        room(1).put(value ? (byte) 1 : 0);
    }

    void data(byte[] value) {
        whole(value.length);
        room(value.length).put(value);
    }

    /** Half a character is refused, not changed: the library takes none. */
    private static byte[] utf8(String text, String name) {
        byte[] utf8 = text.getBytes(StandardCharsets.UTF_8);
        for (byte one : utf8) {
            if (one == '?') {
                // Written for a half too.
                for (int k = 0; k < text.length(); k++) {
                    char unit = text.charAt(k);
                    if (Character.isHighSurrogate(unit) && k + 1 < text.length() && Character.isLowSurrogate(text.charAt(k + 1))) {
                        k++;
                    } else if (Character.isSurrogate(unit)) {
                        throw new IllegalArgumentException((name == null ? "a text" : name) + " holds half a character");
                    }
                }
                break;
            }
        }
        return utf8;
    }

    /** Adds an argument, as Java gives it, and says how many bytes it takes; {@code name} is its parameter's, for a refusal. */
    public int put(Object value, String shape, String name) {
        int start = bytes.position();
        write(value, shape, 0, name);
        return bytes.position() - start;
    }

    /** Adds a field of a record, as the program holds it. */
    public void field(Object value, String shape) {
        write(value, shape, 0, null);
    }

    /** Adds an enum: which of its variants it is, then what that one carries, whose shapes follow the bar of its place. */
    public void variant(FEnum value, String shapes) {
        whole(value.$tag);
        int at = variantAt(shapes, value.$tag);
        for (Object carried : value.values) {
            write(carried, shapes, at, null);
            at = Bridge.after(shapes, at);
        }
    }

    private static int variantAt(String shapes, int tag) {
        int at = 0;
        for (int k = 0; k <= tag; k++) {
            at = shapes.indexOf('|', at) + 1;
        }
        return at;
    }

    /** {@code name} is null for what the program holds, which was checked when it was made. */
    void write(Object value, String shape, int at, String name) {
        char kind = shape.charAt(at);
        if (kind == '?') {
            if (shape.charAt(at + 1) != 'O') {
                truth(value != null);
            } else if (value == null) {
                whole(0);
            }
            if (value != null) {
                write(value, shape, at + 1, name);
            }
            return;
        }
        if (value == null) {
            throw new NullPointerException(name + " holds a null");
        }
        switch (kind) {
            case 'I':
                whole(name == null ? (Long) value : (long) (Integer) value);
                break;
            case 'F':
                real(name == null ? (Double) value : (double) (Float) value);
                break;
            case 'N':
                whole((Long) Rt.check(value, shape.substring(at + 1, shape.indexOf(';', at))));
                break;
            case 'B':
                if (value instanceof byte[]) {
                    data((byte[]) value);
                } else {
                    FList list = (FList) value;
                    whole(list.size);
                    ByteBuffer to = room(list.size);
                    for (int k = 0; k < list.size; k++) {
                        to.put((byte) (long) (Long) list.items[k]);
                    }
                }
                break;
            case '[':
                // An array first: a List of Java's may change, or make its items, while it is read.
                if (value instanceof FList) {
                    items(((FList) value).items, ((FList) value).size, shape, at + 1, name);
                } else {
                    Object[] items = ((List<?>) value).toArray();
                    items(items, items.length, shape, at + 1, name);
                }
                break;
            case '(':
                if (value instanceof FSet) {
                    FSet set = (FSet) value;
                    whole(set.count());
                    for (int k = 0; k < set.count(); k++) {
                        write(set.walk(k), shape, at + 1, name);
                    }
                } else {
                    Object[] items = ((Set<?>) value).toArray();
                    items(items, items.length, shape, at + 1, name);
                }
                break;
            case '{': {
                int second = Bridge.after(shape, at + 1);
                if (value instanceof FMap) {
                    FMap map = (FMap) value;
                    whole(map.count());
                    for (int k = 0; k < map.count(); k++) {
                        write(map.walk(k), shape, at + 1, name);
                        write(map.valueAt(k), shape, second, name);
                    }
                } else {
                    // Its count is known last, for the same reason.
                    int start = bytes.position();
                    whole(0);
                    long count = 0;
                    for (Map.Entry<?, ?> entry : ((Map<?, ?>) value).entrySet()) {
                        write(entry.getKey(), shape, at + 1, name);
                        write(entry.getValue(), shape, second, name);
                        count++;
                    }
                    bytes.putLong(start, count);
                }
                break;
            }
            case 'T':
                own(value, shape, at);
                if (value instanceof Enum) {
                    whole(((Enum<?>) value).ordinal());
                } else {
                    ((Value) value).$write(this);
                }
                break;
            case 'O': {
                Held object = Library.held(own(value, shape, at));
                if (lent == null) {
                    lent = new ArrayList<>();
                }
                lent.add(object);
                whole(object.$lent());
                break;
            }
            default: {
                Object same = Bridge.instance(value, shape, at);
                if (kind == 'J') {
                    whole((Long) same);
                } else if (kind == 'D') {
                    real((Double) same);
                } else if (kind == 'Z') {
                    truth((Boolean) same);
                } else {
                    data(utf8((String) same, name));
                }
            }
        }
    }

    /** A count, and that many values. A list of a thousand numbers is written as fast as it can be. */
    private void items(Object[] items, int count, String shape, int at, String name) {
        whole(count);
        int k = 0;
        if (shape.charAt(at) == 'J') {
            ByteBuffer to = room((int) Math.min(8L * count, Integer.MAX_VALUE - 16));
            while (k < count && items[k] instanceof Long) {
                to.putLong((Long) items[k++]);
            }
        } else if (shape.charAt(at) == 'D') {
            ByteBuffer to = room((int) Math.min(8L * count, Integer.MAX_VALUE - 16));
            while (k < count && items[k] instanceof Double) {
                to.putDouble((Double) items[k++]);
            }
        }
        for (; k < count; k++) {
            write(items[k], shape, at, name);
        }
    }

    /** The number of a type in a shape. */
    private static int number(String shape, int at) {
        int number = 0;
        for (int k = at + 1; shape.charAt(k) != ';'; k++) {
            number = number * 10 + shape.charAt(k) - '0';
        }
        return number;
    }

    /** {@code value} when it is of the type of the library that the shape numbers: a raw List can hold anything. */
    private Object own(Object value, String shape, int at) {
        Class<?> type = library.types[number(shape, at)];
        if (!type.isInstance(value)) {
            throw new ClassCastException(value.getClass().getName() + " where a " + type.getName() + " is needed");
        }
        return value;
    }

    /** All that was written, in an array that may be longer. */
    public byte[] written() {
        return bytes.array();
    }

    byte[] toBytes() {
        return Arrays.copyOf(bytes.array(), bytes.position());
    }

    // Reading.

    public long whole() {
        return bytes.getLong();
    }

    public double real() {
        return bytes.getDouble();
    }

    public boolean truth() {
        return bytes.get() != 0;
    }

    private byte[] data() {
        byte[] data = new byte[(int) whole()];
        bytes.get(data);
        return data;
    }

    private String text() {
        int count = (int) whole();
        String text = new String(bytes.array(), bytes.position(), count, StandardCharsets.UTF_8);
        bytes.position(bytes.position() + count);
        return text;
    }

    /** A field of a record, as the program holds it. */
    public Object field(String shape) {
        return read(shape, 0, true);
    }

    /** What the variant {@code tag} of an enum carries. */
    public Object[] carried(String shapes, int tag) {
        List<Object> carried = new ArrayList<>();
        for (int at = variantAt(shapes, tag); at < shapes.length() && shapes.charAt(at) != '|'; at = Bridge.after(shapes, at)) {
            carried.add(read(shapes, at, true));
        }
        return carried.isEmpty() ? FEnum.NONE : carried.toArray();
    }

    /** The next value: as the program holds it when it is {@code inside} a record or an enum, or as Java gets it. */
    Object read(String shape, int at, boolean inside) {
        switch (shape.charAt(at)) {
            case '?':
                return shape.charAt(at + 1) == 'O' || truth() ? read(shape, at + 1, inside) : null;
            case 'I': {
                long whole = whole();
                return inside ? (Object) whole : (Object) (int) whole;
            }
            case 'F': {
                double real = real();
                return inside ? (Object) real : (Object) (float) real;
            }
            case 'D':
                return real();
            case 'Z':
                return truth();
            case 'S':
                return text();
            case 'B': {
                byte[] data = data();
                if (!inside) {
                    return data;
                }
                Object[] items = new Object[data.length];
                for (int k = 0; k < items.length; k++) {
                    items[k] = (long) (data[k] & 255);
                }
                return new FList(items);
            }
            case '[': {
                Object[] items = new Object[(int) whole()];
                char item = shape.charAt(at + 1);
                for (int k = 0; k < items.length; k++) {
                    items[k] = item == 'J' ? (Object) bytes.getLong() : item == 'D' ? (Object) bytes.getDouble() : read(shape, at + 1, inside);
                }
                return inside ? new FList(items) : new ArrayList<>(Arrays.asList(items));
            }
            case '(': {
                int count = (int) whole();
                FSet own = inside ? new FSet() : null;
                Set<Object> set = inside ? null : new LinkedHashSet<>();
                for (int k = 0; k < count; k++) {
                    Object item = read(shape, at + 1, inside);
                    if (inside) {
                        own.add(item);
                    } else {
                        set.add(item);
                    }
                }
                return inside ? own : set;
            }
            case '{': {
                int count = (int) whole();
                int second = Bridge.after(shape, at + 1);
                FMap own = inside ? new FMap() : null;
                Map<Object, Object> map = inside ? null : new LinkedHashMap<>();
                for (int k = 0; k < count; k++) {
                    Object key = read(shape, at + 1, inside);
                    Object value = read(shape, second, inside);
                    if (inside) {
                        own.set(key, value);
                    } else {
                        map.put(key, value);
                    }
                }
                return inside ? own : map;
            }
            case 'T':
                return library.$read(number(shape, at), this);
            case 'O':
                return library.object(whole());
            default:
                return whole();
        }
    }
}
