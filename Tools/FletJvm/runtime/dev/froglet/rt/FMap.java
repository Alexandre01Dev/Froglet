package dev.froglet.rt;

import java.util.Arrays;

/** A Map: its entries in the order they were added, found through a table of their hashes. */
public final class FMap extends Value implements Indexed, Keyed {
    Object[] keys = new Object[8];
    Object[] values = new Object[8];
    private int[] hashes = new int[8];
    /** Open addressing: an entry's place plus one, 0 for a free slot, -1 for the slot of a removed entry. */
    private int[] table = new int[16];
    /** The places used, those of removed entries too (GONE is their key), and how many of them are live. */
    private int used;
    private int live;
    private int version;
    private static final Object GONE = new Object();

    @Override
    protected String $typeName() {
        return "Map";
    }

    @Override
    public int count() {
        return live;
    }

    @Override
    public int version() {
        return version;
    }

    private int find(Object key, int hash) {
        int mask = table.length - 1;
        for (int slot = hash & mask; table[slot] != 0; slot = (slot + 1) & mask) {
            int place = table[slot] - 1;
            if (place >= 0 && hashes[place] == hash && Rt.equal(keys[place], key)) {
                return place;
            }
        }
        return -1;
    }

    private static int spread(Object key) {
        int hash = Rt.hash(key);
        return hash ^ (hash >>> 16);
    }

    public boolean containsKey(Object key) {
        return find(key, spread(key)) >= 0;
    }

    public Object get(Object key) {
        return get(key, null);
    }

    public Object get(Object key, Object otherwise) {
        int place = find(key, spread(key));
        return place < 0 ? otherwise : values[place];
    }

    public void set(Object key, Object value) {
        int hash = spread(key);
        int place = find(key, hash);
        if (place >= 0) {
            values[place] = value;
        } else {
            append(key, value, hash);
        }
        version++;
    }

    /** Adds {@code key} when it is not there: a Set's add. */
    boolean addKey(Object key) {
        int hash = spread(key);
        if (find(key, hash) >= 0) {
            return false;
        }
        append(key, null, hash);
        version++;
        return true;
    }

    private void append(Object key, Object value, int hash) {
        if (used == keys.length) {
            settle(room(live + 1));
        }
        keys[used] = key;
        values[used] = value;
        hashes[used] = hash;
        used++;
        live++;
        file(used - 1);
    }

    private void file(int place) {
        int mask = table.length - 1;
        int slot = hashes[place] & mask;
        while (table[slot] > 0) {
            slot = (slot + 1) & mask;
        }
        table[slot] = place + 1;
    }

    /** A power of two with a quarter of it free for {@code entries}. */
    private static int room(int entries) {
        int room = 8;
        while (entries * 4L > room * 3L) {
            room *= 2;
        }
        return room;
    }

    /** Drops the places of removed entries, with room for {@code capacity} entries, and files the others again. */
    private void settle(int capacity) {
        int next = 0;
        for (int place = 0; place < used; place++) {
            if (keys[place] != GONE) {
                keys[next] = keys[place];
                values[next] = values[place];
                hashes[next++] = hashes[place];
            }
        }
        Arrays.fill(keys, next, used, null);
        Arrays.fill(values, next, used, null);
        used = next;
        if (capacity != keys.length) {
            keys = Arrays.copyOf(keys, capacity);
            values = Arrays.copyOf(values, capacity);
            hashes = Arrays.copyOf(hashes, capacity);
        }
        table = new int[capacity * 2];
        for (int place = 0; place < used; place++) {
            file(place);
        }
    }

    public boolean remove(Object key) {
        int place = find(key, spread(key));
        if (place < 0) {
            return false;
        }
        int mask = table.length - 1;
        int slot = hashes[place] & mask;
        while (table[slot] != place + 1) {
            slot = (slot + 1) & mask;
        }
        table[slot] = -1;
        keys[place] = GONE;
        values[place] = null;
        live--;
        version++;
        if (used - live > keys.length / 2) {
            settle(room(live));
        }
        return true;
    }

    public void clear() {
        if (live > 0) {
            keys = new Object[8];
            values = new Object[8];
            hashes = new int[8];
            table = new int[16];
            used = 0;
            live = 0;
            version++;
        }
    }

    /** Before the entries are read by their place. */
    void settle() {
        if (used != live) {
            settle(room(live));
        }
    }

    /** A Map with the same entries. */
    FMap copied() {
        settle();
        FMap copy = new FMap();
        copy.keys = keys.clone();
        copy.values = values.clone();
        copy.hashes = hashes.clone();
        copy.table = table.clone();
        copy.used = used;
        copy.live = live;
        return copy;
    }

    @Override
    public Object walk(int position) {
        settle();
        return keys[position];
    }

    @Override
    public Object valueAt(int position) {
        settle();
        return values[position];
    }

    @Override
    public Object at(Object key) {
        return found(key, "Map");
    }

    Object found(Object key, String collection) {
        int place = find(key, spread(key));
        if (place < 0) {
            throw Rt.fail("FLET2502", collection + " does not contain key '" + Text.str(key) + "'.");
        }
        return values[place];
    }

    @Override
    public boolean put(Object key, Object value) {
        set(key, value);
        return true;
    }

    @Override
    protected boolean $isComposite() {
        return true;
    }

    @Override
    protected String $cycle() {
        return "{...}";
    }

    @Override
    protected void $show(Text.Display to, int depth) {
        settle();
        to.entries("{", keys, values, live, "}", depth);
    }

    @Override
    public String toString() {
        return Text.str(this);
    }
}
