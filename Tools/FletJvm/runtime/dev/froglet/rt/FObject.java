package dev.froglet.rt;

import java.util.Arrays;
import java.util.List;

/** An instance of a class of the program: the class compiled for it extends this one, or the class it extends. */
public abstract class FObject extends Value {
    /** What a hook gives when the class has no such method. */
    public static final Object NO_HOOK = new Object();
    private static int numbers;
    /** What is known of the types of the generic Java object it holds: {@code Cache:ij} for a {@code Cache<Integer, Long>}. */
    String $note;
    /** The number its text shows, given the first time it is shown. */
    private int number;
    private boolean isShowing;

    @Override
    protected abstract String $typeName();

    /** The names of the class, of what it extends and of what it implements, a comma between two. */
    protected abstract String $kinds();

    /** The names of its fields, in their order, a comma between two. */
    protected abstract String $fieldNames();

    protected abstract Object $field(int index);

    protected abstract void $setField(int index, Object value);

    protected boolean $isStruct() {
        return false;
    }

    /** The class's own toString, equals and hashCode, for the values the runtime shows, compares and files. */
    protected Object $text() {
        return NO_HOOK;
    }

    protected Object $equals(Object other) {
        return NO_HOOK;
    }

    protected Object $hashCode() {
        return NO_HOOK;
    }

    /** A new instance with the same fields: what a struct is copied with. */
    protected FObject $copied() {
        throw new IllegalStateException($typeName());
    }

    /** Froglet.release: an object of Java's own has nothing to let go of. */
    void $letGo() {
    }

    private static List<String> names(String joined) {
        return Arrays.asList(joined.isEmpty() ? new String[0] : joined.split(","));
    }

    final boolean isKindOf(String name) {
        return names($kinds()).contains(name);
    }

    /** The value of the field {@code name}, or null when there is none. */
    final Object fieldNamed(String name) {
        int index = names($fieldNames()).indexOf(name);
        return index < 0 ? null : $field(index);
    }

    final Object[] values() {
        Object[] values = new Object[names($fieldNames()).size()];
        for (int k = 0; k < values.length; k++) {
            values[k] = $field(k);
        }
        return values;
    }

    @Override
    protected final boolean $same(Object other) {
        if (this == other) {
            return true;
        }
        if (other == null || other.getClass() != getClass()) {
            return false;
        }
        Object answer = $equals(other);
        if (answer != NO_HOOK) {
            return Rt.toBool(answer);
        }
        return $isStruct() && allEqual(values(), ((FObject) other).values());
    }

    static boolean allEqual(Object[] mine, Object[] theirs) {
        for (int k = 0; k < mine.length; k++) {
            if (!Rt.equal(mine[k], theirs[k])) {
                return false;
            }
        }
        return true;
    }

    @Override
    protected final int $hash() {
        Object answer = $hashCode();
        if (answer != NO_HOOK) {
            return Long.valueOf(Rt.toInt(answer)).hashCode();
        }
        return $isStruct() ? hashOf(values()) : System.identityHashCode(this);
    }

    static int hashOf(Object[] values) {
        int hash = 1;
        for (Object value : values) {
            hash = hash * 31 + Rt.hash(value);
        }
        return hash;
    }

    @Override
    protected final boolean $isComposite() {
        return true;
    }

    @Override
    protected final void $show(Text.Display to, int depth) {
        if (isShowing) {
            to.text($cycle());
            return;
        }
        isShowing = true;
        try {
            Object text = $text();
            if (text != NO_HOOK) {
                to.value(text, depth + 1);
            } else if ($isStruct()) {
                Object[] values = values();
                to.sequence($typeName() + "(", values, values.length, ")", depth + 1);
            } else {
                if (number == 0) {
                    number = ++numbers;
                }
                to.text("<" + $typeName() + " #" + number + ">");
            }
        } finally {
            isShowing = false;
        }
    }

    @Override
    public final boolean equals(Object other) {
        return $same(other);
    }

    @Override
    public final int hashCode() {
        return $hash();
    }

    @Override
    public final String toString() {
        return Text.str(this);
    }
}
