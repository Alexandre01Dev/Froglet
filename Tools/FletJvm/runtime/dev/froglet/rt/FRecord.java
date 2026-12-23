package dev.froglet.rt;

/** A record of the program: the class compiled for it holds its fields, which never change. */
public abstract class FRecord extends Value {
    @Override
    protected abstract String $typeName();

    protected abstract int $fieldCount();

    protected abstract Object $field(int index);

    /** The names of its fields, in their order, a comma between two. */
    protected abstract String $fieldNames();

    private Object[] values() {
        Object[] values = new Object[$fieldCount()];
        for (int k = 0; k < values.length; k++) {
            values[k] = $field(k);
        }
        return values;
    }

    @Override
    protected final boolean $same(Object other) {
        return this == other || (other != null && other.getClass() == getClass()
            && FObject.allEqual(values(), ((FRecord) other).values()));
    }

    @Override
    protected final int $hash() {
        return FObject.hashOf(values());
    }

    @Override
    protected final boolean $isComposite() {
        return true;
    }

    @Override
    protected final void $show(Text.Display to, int depth) {
        to.sequence($typeName() + "(", values(), $fieldCount(), ")", depth);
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
