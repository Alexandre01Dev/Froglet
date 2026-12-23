package dev.froglet.rt;

import java.util.Arrays;

/** A List. */
public final class FList extends Value implements Indexed, Walked {
    private static final Object[] NONE = {};
    /** The longest List: .NET's. */
    static final long LONGEST = 2147483591;

    Object[] items;
    int size;
    int version;

    public FList() {
        this.items = NONE;
    }

    /** A List of these items: the array becomes its own. */
    public FList(Object[] items) {
        this.items = items;
        this.size = items.length;
    }

    @Override
    protected String $typeName() {
        return "List";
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
        return items[position];
    }

    /** The items, in an array of their own. */
    public Object[] toArray() {
        return Arrays.copyOf(items, size);
    }

    public void add(Object value) {
        if (size == items.length) {
            items = Arrays.copyOf(items, Math.max(8, size + (size >> 1)));
        }
        items[size++] = value;
        version++;
    }

    @Override
    public Object at(Object index) {
        int at = Rt.place(index, size);
        if (at < 0) {
            throw Rt.outside("List");
        }
        return items[at];
    }

    @Override
    public boolean put(Object index, Object value) {
        int at = Rt.place(index, size);
        if (at < 0) {
            throw Rt.outside("List");
        }
        items[at] = value;
        version++;
        return true;
    }

    private Object removed(int at) {
        Object value = items[at];
        System.arraycopy(items, at + 1, items, at, size - at - 1);
        items[--size] = null;
        version++;
        return value;
    }

    public Object removeAt(Object index) {
        int at = Rt.place(index, size);
        if (at < 0) {
            throw Rt.fail("FLET3002", "removeAt index must be within the List bounds.");
        }
        return removed(at);
    }

    public Object pop() {
        if (size == 0) {
            throw Rt.fail("FLET2507", "pop() requires a non-empty List.");
        }
        return removed(size - 1);
    }

    public Object last() {
        if (size == 0) {
            throw Rt.fail("FLET2507", "last requires a non-empty List.");
        }
        return items[size - 1];
    }

    public long indexOf(Object value) {
        for (int k = 0; k < size; k++) {
            if (Rt.equal(items[k], value)) {
                return k;
            }
        }
        return -1;
    }

    public boolean contains(Object value) {
        return indexOf(value) >= 0;
    }

    public void clear() {
        if (size > 0) {
            items = NONE;
            size = 0;
            version++;
        }
    }

    private static int length(String method, Object length) {
        if (length instanceof Long && (Long) length >= 0 && (Long) length <= LONGEST) {
            return (int) (long) (Long) length;
        }
        throw Rt.fail("FLET3002", method + " expects a length from 0 to 2147483591.");
    }

    public void truncate(Object length) {
        cut(length("truncate", length));
    }

    private void cut(int length) {
        if (length < size) {
            Arrays.fill(items, length, size, null);
            size = length;
            version++;
        }
    }

    public void resize(Object length, Object fill) {
        int wanted = length("resize", length);
        cut(wanted);
        if (wanted > size) {
            if (wanted > items.length) {
                items = Arrays.copyOf(items, wanted);
            }
            Arrays.fill(items, size, wanted, fill);
            version += wanted - size;
            size = wanted;
        }
    }

    public String join(Object separator) {
        if (!(separator instanceof String)) {
            throw Rt.fail("FLET3002", "join expects a String separator.");
        }
        StringBuilder out = new StringBuilder();
        for (int k = 0; k < size; k++) {
            if (!(items[k] instanceof String)) {
                throw Rt.fail("FLET3002", "join expects a List of Strings.");
            }
            if (k > 0) {
                out.append((String) separator);
            }
            out.append((String) items[k]);
        }
        return out.toString();
    }

    /** {@code list.sort()}: numbers or Strings. */
    public void sort() {
        for (int k = 0; k < size; k++) {
            if (!Order.isKey(items[k]) || !Order.sameKind(items[k], items[0])) {
                throw Rt.fail("FLET2508", "sort() orders numbers or Strings, one kind per List, and cannot order '"
                    + Rt.typeName(items[k]) + "' " + Text.str(items[k]) + " here; give sort a comparator.");
            }
        }
        Arrays.sort(items, 0, size, Order.KEYS);
        version++;
    }

    /**
     * {@code list.sort(compare)}: merges runs of doubling length, so that the comparator is asked the same questions in the
     * same order as in every other engine, and may answer anything without a failure of Java's own.
     */
    public void sort(Object compare) {
        if (!(compare instanceof Fn)) {
            throw Rt.fail("FLET2028", "sort expects a function fun(a, b): Int as its comparator, but received '"
                + Rt.typeName(compare) + "'.");
        }
        Fn order = (Fn) compare;
        if (order.parameters() != 2) {
            throw Rt.fail("FLET2029", "Function expects " + order.parameters() + " argument(s), but received 2.");
        }
        int count = size;
        int before = version;
        Object[] from = toArray();
        Object[] to = new Object[count];
        for (int width = 1; width < count; width *= 2) {
            for (int low = 0; low < count; low += 2 * width) {
                int middle = Math.min(low + width, count);
                int high = Math.min(low + 2 * width, count);
                int left = low;
                int right = middle;
                int next = low;
                while (left < middle && right < high) {
                    Object answer = order.call(from[left], from[right]);
                    if (version != before) {
                        throw Rt.fail("FLET2504", "The List changed while sort was ordering it.");
                    }
                    if (!(answer instanceof Long)) {
                        throw Rt.fail("FLET3002", "A sort comparator returns an Int, but this one returned '"
                            + Rt.typeName(answer) + "'.");
                    }
                    to[next++] = (Long) answer <= 0 ? from[left++] : from[right++];
                }
                System.arraycopy(from, left, to, next, middle - left);
                System.arraycopy(from, right, to, next + middle - left, high - right);
            }
            Object[] swap = from;
            from = to;
            to = swap;
        }
        items = from;
        version++;
    }

    FList slice(Object start, Object end, Object step) {
        if (!isBound(start) || !isBound(end) || !isBound(step)) {
            throw Rt.fail("FLET2501", "List slice bounds must be Int values.");
        }
        long by = step == null ? 1 : (Long) step;
        if (by == 0) {
            throw Rt.fail("FLET2506", "A List slice step cannot be zero.");
        }
        long first = by > 0 ? bound(start, 0, 0, size) : bound(start, size - 1, -1, size - 1);
        long limit = by > 0 ? bound(end, size, 0, size) : bound(end, -1, -1, size - 1);
        if (by == 1) {
            return first >= limit ? new FList() : new FList(Arrays.copyOfRange(items, (int) first, (int) limit));
        }
        FList out = new FList();
        for (long at = first; by > 0 ? at < limit : at > limit; at += by) {
            out.add(items[(int) at]);
            if (by > size || by < -size) {
                break;
            }
        }
        return out;
    }

    private static boolean isBound(Object bound) {
        return bound == null || bound instanceof Long;
    }

    private long bound(Object bound, long absent, long lowest, long highest) {
        if (bound == null) {
            return absent;
        }
        long at = (Long) bound;
        return Math.max(lowest, Math.min(highest, at < 0 ? at + size : at));
    }

    /** The children of a component: nested Lists laid flat, nulls left out. */
    void addChildren(Object value, Nesting outer) {
        if (value == null) {
            return;
        }
        if (!(value instanceof FList)) {
            add(Rt.copy(value));
            return;
        }
        for (Nesting open = outer; open != null; open = open.outer) {
            if (open.list == value) {
                throw Rt.fail("FLET2027", "A cyclic List cannot be flattened as children.");
            }
        }
        Nesting inside = new Nesting((FList) value, outer);
        for (Object item : ((FList) value).toArray()) {
            addChildren(item, inside);
        }
    }

    static final class Nesting {
        final FList list;
        final Nesting outer;

        Nesting(FList list, Nesting outer) {
            this.list = list;
            this.outer = outer;
        }
    }

    @Override
    protected boolean $isComposite() {
        return true;
    }

    @Override
    protected String $cycle() {
        return "[...]";
    }

    @Override
    protected void $show(Text.Display to, int depth) {
        to.sequence("[", items, size, "]", depth);
    }

    @Override
    public String toString() {
        return Text.str(this);
    }
}
