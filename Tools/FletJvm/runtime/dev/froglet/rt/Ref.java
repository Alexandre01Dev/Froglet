package dev.froglet.rt;

/** The place a {@code ref} argument names. */
public abstract class Ref implements Named {
    public abstract Object get();

    public abstract void set(Object value);

    @Override
    public String typeName() {
        return "Ref";
    }

    /** {@code ref object.field}. */
    public static Ref field(FObject object, int index) {
        if (object == null) {
            throw Rt.fail("FLET2401", "Field access requires a Froglet object.");
        }
        return new Field(object, index);
    }

    /** {@code ref collection[index]}. */
    public static Ref index(Object collection, Object index) {
        if (!(collection instanceof Indexed)) {
            throw Rt.fail("FLET2503", "Type '" + Rt.typeName(collection) + "' does not support indexed assignment.");
        }
        return new Index(collection, index);
    }

    private static final class Field extends Ref implements Same {
        private final FObject object;
        private final int index;

        Field(FObject object, int index) {
            this.object = object;
            this.index = index;
        }

        @Override
        public Object get() {
            return object.field(index);
        }

        @Override
        public void set(Object value) {
            object.setField(index, value);
        }

        @Override
        public boolean same(Object other) {
            return other instanceof Field && ((Field) other).object == object && ((Field) other).index == index;
        }

        @Override
        public int sameHash() {
            return System.identityHashCode(object) + index;
        }
    }

    private static final class Index extends Ref {
        private final Object collection;
        private final Object index;

        Index(Object collection, Object index) {
            this.collection = collection;
            this.index = index;
        }

        @Override
        public Object get() {
            return Rt.get(collection, index);
        }

        @Override
        public void set(Object value) {
            Rt.set(collection, index, value);
        }
    }
}
