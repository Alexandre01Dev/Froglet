package dev.froglet.rt;

/** A Deque: a ring that grows at both ends. */
public final class FDeque extends Value implements Indexed, Walked {
    private Object[] items = new Object[8];
    private int head;
    private int size;
    private int version;

    @Override
    protected String $typeName() {
        return "Deque";
    }

    @Override
    public int count() {
        return size;
    }

    @Override
    public int version() {
        return version;
    }

    private int slot(int position) {
        return (head + position) & (items.length - 1);
    }

    @Override
    public Object walk(int position) {
        return items[slot(position)];
    }

    Object[] toArray(int room) {
        Object[] all = new Object[room];
        for (int k = 0; k < size; k++) {
            all[k] = walk(k);
        }
        return all;
    }

    private void grow() {
        if (size == items.length) {
            items = toArray(size * 2);
            head = 0;
        }
        version++;
    }

    public void pushFront(Object value) {
        grow();
        head = (head - 1) & (items.length - 1);
        items[head] = value;
        size++;
    }

    public void pushBack(Object value) {
        grow();
        items[slot(size++)] = value;
    }

    private void needed(String member) {
        if (size == 0) {
            throw Rt.fail("FLET2507", member + " requires a non-empty Deque.");
        }
    }

    public Object front() {
        needed("front");
        return walk(0);
    }

    public Object back() {
        needed("back");
        return walk(size - 1);
    }

    public Object popFront() {
        needed("popFront()");
        Object value = items[head];
        items[head] = null;
        head = slot(1);
        size--;
        version++;
        return value;
    }

    public Object popBack() {
        needed("popBack()");
        int at = slot(--size);
        Object value = items[at];
        items[at] = null;
        version++;
        return value;
    }

    public void clear() {
        if (size > 0) {
            items = new Object[8];
            head = 0;
            size = 0;
            version++;
        }
    }

    private int place(Object index) {
        int at = Rt.place(index, size);
        if (at < 0) {
            throw Rt.outside("Deque");
        }
        return slot(at);
    }

    @Override
    public Object at(Object index) {
        return items[place(index)];
    }

    @Override
    public boolean put(Object index, Object value) {
        items[place(index)] = value;
        version++;
        return true;
    }

    @Override
    protected boolean $isComposite() {
        return true;
    }

    @Override
    protected String $cycle() {
        return "Deque[...]";
    }

    @Override
    protected void $show(Text.Display to, int depth) {
        to.sequence("Deque[", toArray(size), size, "]", depth);
    }

    @Override
    public String toString() {
        return Text.str(this);
    }
}
