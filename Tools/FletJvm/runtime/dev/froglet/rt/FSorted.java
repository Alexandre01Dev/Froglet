package dev.froglet.rt;

import java.util.Arrays;

/** A SortedSet, or a SortedMap: its keys in order, numbers or Strings, never both. */
public final class FSorted extends Value implements Indexed, Keyed {
    private final boolean isMap;
    private Object[] keys = new Object[8];
    private Object[] values;
    private int size;
    private int version;

    public FSorted(boolean isMap) {
        this.isMap = isMap;
        this.values = new Object[isMap ? 8 : 0];
    }

    @Override
    protected String $typeName() {
        return isMap ? "SortedMap" : "SortedSet";
    }

    @Override
    public int count() {
        return size;
    }

    @Override
    public int version() {
        return version;
    }

    @Override
    public Object walk(int position) {
        return keys[position];
    }

    @Override
    public Object valueAt(int position) {
        if (!isMap) {
            throw Rt.fail("FLET2503", "Type 'SortedSet' has no values to iterate: for (key, value in …) takes a Map, SortedMap or PersistentMap.");
        }
        return values[position];
    }

    private boolean takes(Object key) {
        return Order.isKey(key) && (size == 0 || Order.sameKind(keys[0], key));
    }

    /** The place of the first key that is not below {@code key}. */
    private int from(Object key) {
        int low = 0;
        int high = size;
        while (low < high) {
            int middle = (low + high) >>> 1;
            if (Order.order(keys[middle], key) < 0) {
                low = middle + 1;
            } else {
                high = middle;
            }
        }
        return low;
    }

    /** The place of {@code key}, or -1. */
    private int find(Object key) {
        if (size == 0 || !takes(key)) {
            return -1;
        }
        int at = from(key);
        return at < size && Order.order(keys[at], key) == 0 ? at : -1;
    }

    private void insert(int at, Object key, Object value) {
        if (size == keys.length) {
            keys = Arrays.copyOf(keys, size * 2);
            values = isMap ? Arrays.copyOf(values, size * 2) : values;
        }
        System.arraycopy(keys, at, keys, at + 1, size - at);
        keys[at] = key;
        if (isMap) {
            System.arraycopy(values, at, values, at + 1, size - at);
            values[at] = value;
        }
        size++;
    }

    private RuntimeException unordered(Object key) {
        return Rt.fail("FLET2508", "A " + $typeName() + " orders numbers or Strings, one kind per collection, and cannot hold '"
            + Rt.typeName(key) + "' " + Text.str(key) + " here.");
    }

    public boolean add(Object key) {
        if (!takes(key)) {
            throw unordered(key);
        }
        int at = from(key);
        if (at < size && Order.order(keys[at], key) == 0) {
            return false;
        }
        insert(at, key, null);
        version++;
        return true;
    }

    public void set(Object key, Object value) {
        if (!takes(key)) {
            throw unordered(key);
        }
        int at = from(key);
        if (at < size && Order.order(keys[at], key) == 0) {
            values[at] = value;
        } else {
            insert(at, key, value);
        }
        version++;
    }

    public boolean containsKey(Object key) {
        return find(key) >= 0;
    }

    public Object get(Object key, Object otherwise) {
        int at = find(key);
        return at < 0 ? otherwise : values[at];
    }

    public boolean remove(Object key) {
        int at = find(key);
        if (at < 0) {
            return false;
        }
        size--;
        System.arraycopy(keys, at + 1, keys, at, size - at);
        keys[size] = null;
        if (isMap) {
            System.arraycopy(values, at + 1, values, at, size - at);
            values[size] = null;
        }
        version++;
        return true;
    }

    private void needed(String member) {
        if (size == 0) {
            throw Rt.fail("FLET2507", member + " requires a non-empty " + $typeName() + ".");
        }
    }

    public Object first() {
        needed("first");
        return keys[0];
    }

    public Object last() {
        needed("last");
        return keys[size - 1];
    }

    /** The last key at or below {@code key}, or null. */
    public Object floor(Object key) {
        if (size == 0 || !takes(key)) {
            return null;
        }
        int at = from(key);
        if (at < size && Order.order(keys[at], key) == 0) {
            return keys[at];
        }
        return at > 0 ? keys[at - 1] : null;
    }

    /** The first key at or above {@code key}, or null. */
    public Object ceiling(Object key) {
        if (size == 0 || !takes(key)) {
            return null;
        }
        int at = from(key);
        return at < size ? keys[at] : null;
    }

    /** The keys from {@code low} to before {@code high}. */
    public FVector range(Object low, Object high) {
        if (!Order.isKey(low) || !Order.isKey(high) || !Order.sameKind(low, high) || !takes(low)) {
            throw Rt.fail("FLET2508", "A " + $typeName() + " range needs two bounds of its own key kind, all numbers or all Strings.");
        }
        if (size == 0 || Order.order(low, high) >= 0) {
            return FVector.EMPTY;
        }
        return FVector.of(Arrays.copyOfRange(keys, from(low), from(high)));
    }

    public void clear() {
        if (size > 0) {
            Arrays.fill(keys, null);
            Arrays.fill(values, null);
            size = 0;
            version++;
        }
    }

    @Override
    public Object at(Object key) {
        if (!isMap) {
            throw Rt.fail("FLET2503", "Type 'SortedSet' does not support indexing.");
        }
        int at = find(key);
        if (at < 0) {
            throw Rt.fail("FLET2502", "SortedMap does not contain key '" + Text.str(key) + "'.");
        }
        return values[at];
    }

    @Override
    public boolean put(Object key, Object value) {
        if (isMap) {
            set(key, value);
        }
        return isMap;
    }

    @Override
    protected boolean $isComposite() {
        return true;
    }

    @Override
    protected String $cycle() {
        return $typeName() + "{...}";
    }

    @Override
    protected void $show(Text.Display to, int depth) {
        if (isMap) {
            to.entries("SortedMap{", keys, values, size, "}", depth);
        } else {
            to.sequence("SortedSet{", keys, size, "}", depth);
        }
    }

    @Override
    public String toString() {
        return Text.str(this);
    }
}
