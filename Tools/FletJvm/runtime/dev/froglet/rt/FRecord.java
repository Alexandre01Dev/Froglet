package dev.froglet.rt;

/** A record of the program: the class compiled for it holds its fields, which never change. */
public abstract class FRecord implements Named, Shown, Same {
    @Override
    public abstract String typeName();

    public abstract int fieldCount();

    public abstract Object field(int index);

    private Object[] values() {
        Object[] values = new Object[fieldCount()];
        for (int k = 0; k < values.length; k++) {
            values[k] = field(k);
        }
        return values;
    }

    @Override
    public final boolean same(Object other) {
        return this == other || (other != null && other.getClass() == getClass()
            && FObject.allEqual(values(), ((FRecord) other).values()));
    }

    @Override
    public final int sameHash() {
        return FObject.hashOf(values());
    }

    @Override
    public final boolean isComposite() {
        return true;
    }

    @Override
    public final void show(Text.Display to, int depth) {
        to.sequence(typeName() + "(", values(), fieldCount(), ")", depth);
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
