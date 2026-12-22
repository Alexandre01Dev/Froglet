package dev.froglet.rt;

import java.util.Arrays;

/** A PriorityQueue: the lowest priority first, equal ones in the order they were pushed. */
public final class FQueue extends Value implements Counted {
    private static final class Entry implements Comparable<Entry> {
        final Object item;
        final double priority;
        final long turn;

        Entry(Object item, double priority, long turn) {
            this.item = item;
            this.priority = priority;
            this.turn = turn;
        }

        @Override
        public int compareTo(Entry other) {
            return priority < other.priority ? -1 : priority > other.priority ? 1 : Long.compare(turn, other.turn);
        }
    }

    private final java.util.PriorityQueue<Entry> heap = new java.util.PriorityQueue<>();
    private long turns;

    @Override
    protected String $typeName() {
        return "PriorityQueue";
    }

    @Override
    public int count() {
        return heap.size();
    }

    public void push(Object item, Object priority) {
        if (!Rt.isNumber(priority) || Rt.number(priority) != Rt.number(priority)) {
            throw Rt.fail("FLET3002", "push priority must be an Int or a Float other than NaN.");
        }
        heap.add(new Entry(item, Rt.number(priority), turns++));
    }

    public Object pop() {
        if (heap.isEmpty()) {
            throw Rt.fail("FLET2507", "pop() requires a non-empty PriorityQueue.");
        }
        return heap.remove().item;
    }

    public Object peek() {
        if (heap.isEmpty()) {
            throw Rt.fail("FLET2507", "peek() requires a non-empty PriorityQueue.");
        }
        return heap.peek().item;
    }

    public void clear() {
        heap.clear();
    }

    Object[] items() {
        Object[] items = new Object[heap.size()];
        int k = 0;
        for (Entry entry : heap) {
            items[k++] = entry.item;
        }
        return items;
    }

    @Override
    protected boolean $isComposite() {
        return true;
    }

    @Override
    protected String $cycle() {
        return "PriorityQueue[...]";
    }

    @Override
    protected void $show(Text.Display to, int depth) {
        Entry[] order = heap.toArray(new Entry[0]);
        Arrays.sort(order);
        to.text("PriorityQueue[");
        for (int k = 0; k < order.length && !to.isLimited(); k++) {
            if (k > 0) {
                to.text(", ");
            }
            to.value(order[k].item, depth + 1);
            to.text(": " + Text.str(order[k].priority));
        }
        to.text("]");
    }

    @Override
    public String toString() {
        return Text.str(this);
    }
}
