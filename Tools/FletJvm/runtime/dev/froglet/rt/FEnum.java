package dev.froglet.rt;

/** A value of an enum of the program: which of its variants it is, and the values that variant carries. */
public abstract class FEnum extends Value {
    protected static final Object[] NONE = {};
    /** The variant's place in the enum. */
    public final int $tag;
    private final String variant;
    final Object[] values;

    protected FEnum(int tag, String variant, Object[] values) {
        this.$tag = tag;
        this.variant = variant;
        this.values = values;
    }

    @Override
    protected abstract String $typeName();

    /** The constant of the library's Java enum that it is, when none of its variants carries anything. */
    protected Object $shown() {
        return this;
    }

    /** The variant's name. */
    public final String variant() {
        return variant;
    }

    /** The place of its variant, for the classes compiled from a program. */
    public static long $tagOf(FEnum value) {
        return value.$tag;
    }

    /** What a value carries at {@code index} when its variant is the one at {@code tag}. */
    public static Object $valueOf(FEnum value, int tag, int index) {
        if (value.$tag != tag) {
            throw Rt.fail("FLET2001", "Enum payload access does not match the selected variant.");
        }
        return value.values[index];
    }

    /** GetEnumPayload of a value whose variant the program has just tested. */
    public static Object payload(Object value, int index) {
        if (value instanceof FEnum && index < ((FEnum) value).values.length) {
            return ((FEnum) value).values[index];
        }
        throw Rt.fail("FLET2001", "Enum payload access does not match the selected variant.");
    }

    @Override
    protected final boolean $same(Object other) {
        return this == other || (other != null && other.getClass() == getClass() && ((FEnum) other).$tag == $tag
            && FObject.allEqual(values, ((FEnum) other).values));
    }

    @Override
    protected final int $hash() {
        return variant.hashCode() * 31 + FObject.hashOf(values);
    }

    @Override
    protected final boolean $isComposite() {
        return values.length > 0;
    }

    @Override
    protected final void $show(Text.Display to, int depth) {
        if (values.length == 0) {
            to.text(variant);
        } else {
            to.sequence(variant + "(", values, values.length, ")", depth);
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
