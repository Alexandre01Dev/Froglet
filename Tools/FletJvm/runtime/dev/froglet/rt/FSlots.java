package dev.froglet.rt;

import java.util.Arrays;

/** A SlotMap: values side by side, each found by a handle that dies with it. */
public final class FSlots extends Value implements Indexed, Walked {
    private Object[] values = new Object[8];
    /** The slot of each value, and per slot: its generation, its value's place (-1 when free), the next free slot. */
    private int[] slots = new int[8];
    private int[] generations = new int[8];
    private int[] places = new int[8];
    private int[] nextFree = new int[8];
    private int size;
    private int slotCount;
    private int free = -1;
    private int version;

    @Override
    protected String $typeName() {
        return "SlotMap";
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
        return values[position];
    }

    /** The place of the value a handle names, or -1. */
    private int found(Object handle) {
        if (!(handle instanceof Long) || (Long) handle <= 0) {
            return -1;
        }
        long slot = (Long) handle & 0xFFFFFFFFL;
        long generation = (Long) handle >>> 32;
        return slot < slotCount && generations[(int) slot] == generation ? places[(int) slot] : -1;
    }

    private long handle(int slot) {
        return ((long) generations[slot] << 32) + slot;
    }

    public long insert(Object value) {
        int slot = free;
        if (slot >= 0) {
            free = nextFree[slot];
        } else {
            slot = slotCount++;
            if (slot == generations.length) {
                generations = Arrays.copyOf(generations, slot * 2);
                places = Arrays.copyOf(places, slot * 2);
                nextFree = Arrays.copyOf(nextFree, slot * 2);
            }
            generations[slot] = 1;
        }
        if (size == values.length) {
            values = Arrays.copyOf(values, size * 2);
            slots = Arrays.copyOf(slots, size * 2);
        }
        values[size] = value;
        slots[size] = slot;
        places[slot] = size++;
        version++;
        return handle(slot);
    }

    public Object get(Object handle) {
        int place = found(handle);
        return place < 0 ? null : values[place];
    }

    public boolean contains(Object handle) {
        return found(handle) >= 0;
    }

    public boolean set(Object handle, Object value) {
        int place = found(handle);
        if (place < 0) {
            return false;
        }
        values[place] = value;
        version++;
        return true;
    }

    private void release(int slot) {
        places[slot] = -1;
        // A slot whose generations are used up is never given again.
        if (generations[slot] != Integer.MAX_VALUE) {
            generations[slot]++;
            nextFree[slot] = free;
            free = slot;
        }
    }

    public boolean remove(Object handle) {
        int place = found(handle);
        if (place < 0) {
            return false;
        }
        int slot = slots[place];
        size--;
        values[place] = values[size];
        slots[place] = slots[size];
        places[slots[place]] = place;
        values[size] = null;
        release(slot);
        version++;
        return true;
    }

    public long handleAt(Object position) {
        if (!(position instanceof Long) || (Long) position < 0 || (Long) position >= size) {
            throw Rt.fail("FLET2501", "handleAt index must be an Int within the SlotMap's length.");
        }
        return handle(slots[(int) (long) (Long) position]);
    }

    public void clear() {
        if (size > 0) {
            for (int place = 0; place < size; place++) {
                release(slots[place]);
            }
            Arrays.fill(values, null);
            size = 0;
            version++;
        }
    }

    private static RuntimeException dead(Object handle) {
        return Rt.fail("FLET2509", "SlotMap has no live value for handle '" + Text.str(handle)
            + "': it was removed, or never issued.");
    }

    @Override
    public Object at(Object handle) {
        int place = found(handle);
        if (place < 0) {
            throw dead(handle);
        }
        return values[place];
    }

    @Override
    public boolean put(Object handle, Object value) {
        if (!set(handle, value)) {
            throw dead(handle);
        }
        return true;
    }

    @Override
    protected boolean $isComposite() {
        return true;
    }

    @Override
    protected String $cycle() {
        return "SlotMap[...]";
    }

    @Override
    protected void $show(Text.Display to, int depth) {
        to.sequence("SlotMap[", values, size, "]", depth);
    }

    @Override
    public String toString() {
        return Text.str(this);
    }
}
