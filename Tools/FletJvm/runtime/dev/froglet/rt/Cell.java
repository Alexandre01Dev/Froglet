package dev.froglet.rt;

/** A variable that a closure captured or a {@code ref} names: both sides share it. */
public final class Cell extends Ref {
    public Object v;

    public Cell(Object value) {
        this.v = value;
    }

    /** A new variable that starts as the other was left: each turn of a loop has its own. */
    public static Cell fresh(Cell last) {
        return new Cell(last == null ? null : last.v);
    }

    @Override
    public Object get() {
        return v;
    }

    @Override
    public void set(Object value) {
        v = value;
    }
}
