package dev.froglet.rt;

/** A PersistentMap: a value that never changes; a change is made on a copy of its table. */
public final class FDict extends Value implements Indexed, Keyed {
    static final FDict EMPTY = new FDict(new FMap());
    private final FMap table;

    private FDict(FMap table) {
        this.table = table;
    }

    /** {@code PersistentMap(source)}. */
    static FDict from(Object source) {
        if (source instanceof FDict) {
            return (FDict) source;
        }
        if (source instanceof FMap) {
            return new FDict(((FMap) source).copied());
        }
        throw Rt.fail("FLET2503", "A PersistentMap cannot be built from a value of type '" + Rt.typeName(source) + "'.");
    }

    @Override
    protected String $typeName() {
        return "PersistentMap";
    }

    @Override
    public int count() {
        return table.count();
    }

    @Override
    public int version() {
        return 0;
    }

    @Override
    public Object walk(int position) {
        return table.walk(position);
    }

    @Override
    public Object valueAt(int position) {
        return table.valueAt(position);
    }

    public boolean containsKey(Object key) {
        return table.containsKey(key);
    }

    public Object get(Object key, Object otherwise) {
        return table.get(key, otherwise);
    }

    public FDict set(Object key, Object value) {
        FMap copy = table.copied();
        copy.set(key, value);
        return new FDict(copy);
    }

    public FDict remove(Object key) {
        if (!table.containsKey(key)) {
            return this;
        }
        FMap copy = table.copied();
        copy.remove(key);
        copy.settle();
        return new FDict(copy);
    }

    @Override
    public Object at(Object key) {
        return table.found(key, "PersistentMap");
    }

    @Override
    public boolean put(Object key, Object value) {
        return false;
    }

    @Override
    protected boolean $same(Object other) {
        if (!(other instanceof FDict) || ((FDict) other).count() != count()) {
            return false;
        }
        FMap theirs = ((FDict) other).table;
        for (int k = 0; k < count(); k++) {
            Object key = walk(k);
            if (!theirs.containsKey(key) || !Rt.equal(valueAt(k), theirs.get(key))) {
                return false;
            }
        }
        return true;
    }

    @Override
    protected int $hash() {
        int hash = count();
        for (int k = 0; k < count(); k++) {
            hash += Rt.hash(walk(k)) * 31 + Rt.hash(valueAt(k));
        }
        return hash;
    }

    @Override
    protected boolean $isComposite() {
        return true;
    }

    @Override
    protected String $cycle() {
        return "PersistentMap{...}";
    }

    @Override
    protected void $show(Text.Display to, int depth) {
        table.settle();
        to.entries("PersistentMap{", table.keys, table.values, table.count(), "}", depth);
    }

    @Override
    public String toString() {
        return Text.str(this);
    }
}
