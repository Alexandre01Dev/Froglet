package dev.froglet.rt;

/** A value of an enum of the program: which of its variants it is, and the values that variant carries. */
public abstract class FEnum implements Named, Shown, Same {
    protected static final Object[] NONE = {};
    /** The variant's place in the enum. */
    public final int tag;
    private final String variant;
    final Object[] values;

    protected FEnum(int tag, String variant, Object[] values) {
        this.tag = tag;
        this.variant = variant;
        this.values = values;
    }

    @Override
    public abstract String typeName();

    /** The variant's name. */
    public final String variant() {
        return variant;
    }

    /** What the variant carries at {@code index}. */
    public final Object value(int index) {
        return values[index];
    }

    /** GetEnumPayload of a value whose variant the program has just tested. */
    public static Object payload(Object value, int index) {
        if (value instanceof FEnum && index < ((FEnum) value).values.length) {
            return ((FEnum) value).values[index];
        }
        throw Rt.fail("FLET2001", "Enum payload access does not match the selected variant.");
    }

    @Override
    public final boolean same(Object other) {
        return this == other || (other != null && other.getClass() == getClass() && ((FEnum) other).tag == tag
            && FObject.allEqual(values, ((FEnum) other).values));
    }

    @Override
    public final int sameHash() {
        return variant.hashCode() * 31 + FObject.hashOf(values);
    }

    @Override
    public final boolean isComposite() {
        return values.length > 0;
    }

    @Override
    public final void show(Text.Display to, int depth) {
        if (values.length == 0) {
            to.text(variant);
        } else {
            to.sequence(variant + "(", values, values.length, ")", depth);
        }
    }

    @Override
    public final boolean equals(Object other) {
        return same(other);
    }

    @Override
    public final int hashCode() {
        return sameHash();
    }

    @Override
    public final String toString() {
        return Text.str(this);
    }
}
