package dev.froglet.rt;

import java.util.Arrays;

/**
 * A PersistentList: a value that never changes. Its items sit in leaves of 32, every leaf full but the last, under a list of
 * leaves: a change copies that list and one leaf.
 */
public final class FVector extends Value implements Indexed, Walked {
    static final FVector EMPTY = new FVector(new Object[0][], 0);
    private final Object[][] leaves;
    private final int size;

    private FVector(Object[][] leaves, int size) {
        this.leaves = leaves;
        this.size = size;
    }

    static FVector of(Object[] items) {
        Object[][] leaves = new Object[(items.length + 31) / 32][];
        for (int k = 0; k < leaves.length; k++) {
            leaves[k] = Arrays.copyOfRange(items, k * 32, Math.min(items.length, k * 32 + 32));
        }
        return new FVector(leaves, items.length);
    }

    /** {@code PersistentList(source)}. */
    static FVector from(Object source) {
        if (source instanceof FVector) {
            return (FVector) source;
        }
        if (source instanceof FList || source instanceof FSet || source instanceof FDeque) {
            Walked walked = (Walked) source;
            Object[] items = new Object[walked.count()];
            for (int k = 0; k < items.length; k++) {
                items[k] = walked.walk(k);
            }
            return of(items);
        }
        throw Rt.fail("FLET2503", "A PersistentList cannot be built from a value of type '" + Rt.typeName(source) + "'.");
    }

    @Override
    protected String $typeName() {
        return "PersistentList";
    }

    @Override
    public int count() {
        return size;
    }

    @Override
    public int version() {
        return 0;
    }

    @Override
    public Object walk(int position) {
        return leaves[position >> 5][position & 31];
    }

    public FVector add(Object value) {
        int last = leaves.length - 1;
        Object[][] grown = Arrays.copyOf(leaves, (size + 32) / 32);
        if ((size & 31) == 0) {
            grown[last + 1] = new Object[] {value};
        } else {
            grown[last] = Arrays.copyOf(leaves[last], leaves[last].length + 1);
            grown[last][size & 31] = value;
        }
        return new FVector(grown, size + 1);
    }

    public FVector set(Object index, Object value) {
        int at = Rt.place(index, size);
        if (at < 0) {
            throw Rt.outside("PersistentList");
        }
        Object[][] changed = leaves.clone();
        changed[at >> 5] = leaves[at >> 5].clone();
        changed[at >> 5][at & 31] = value;
        return new FVector(changed, size);
    }

    private void needed(String member) {
        if (size == 0) {
            throw Rt.fail("FLET2507", member + " requires a non-empty PersistentList.");
        }
    }

    public Object last() {
        needed("last");
        return walk(size - 1);
    }

    public FVector removeLast() {
        needed("removeLast()");
        int last = leaves.length - 1;
        if (leaves[last].length == 1) {
            return new FVector(Arrays.copyOf(leaves, last), size - 1);
        }
        Object[][] shorter = leaves.clone();
        shorter[last] = Arrays.copyOf(leaves[last], leaves[last].length - 1);
        return new FVector(shorter, size - 1);
    }

    public boolean contains(Object value) {
        for (int k = 0; k < size; k++) {
            if (Rt.equal(walk(k), value)) {
                return true;
            }
        }
        return false;
    }

    Object[] toArray() {
        Object[] all = new Object[size];
        for (int k = 0; k < leaves.length; k++) {
            System.arraycopy(leaves[k], 0, all, k * 32, leaves[k].length);
        }
        return all;
    }

    @Override
    public Object at(Object index) {
        int at = Rt.place(index, size);
        if (at < 0) {
            throw Rt.outside("PersistentList");
        }
        return walk(at);
    }

    @Override
    public boolean put(Object index, Object value) {
        return false;
    }

    @Override
    protected boolean $same(Object other) {
        if (!(other instanceof FVector) || ((FVector) other).size != size) {
            return false;
        }
        for (int k = 0; k < size; k++) {
            if (!Rt.equal(walk(k), ((FVector) other).walk(k))) {
                return false;
            }
        }
        return true;
    }

    @Override
    protected int $hash() {
        int hash = size;
        for (int k = 0; k < size; k++) {
            hash = hash * 31 + Rt.hash(walk(k));
        }
        return hash;
    }

    @Override
    protected boolean $isComposite() {
        return true;
    }

    @Override
    protected String $cycle() {
        return "PersistentList[...]";
    }

    @Override
    protected void $show(Text.Display to, int depth) {
        to.sequence("PersistentList[", toArray(), size, "]", depth);
    }

    @Override
    public String toString() {
        return Text.str(this);
    }
}
