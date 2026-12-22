package dev.froglet.rt;

/** A Set: its values in the order they were added. */
public final class FSet implements Named, Shown, Walked {
    final FMap table = new FMap();

    @Override
    public String typeName() {
        return "Set";
    }

    @Override
    public int count() {
        return table.count();
    }

    @Override
    public int version() {
        return table.version();
    }

    @Override
    public Object walk(int position) {
        return table.walk(position);
    }

    public boolean add(Object value) {
        return table.addKey(value);
    }

    public boolean remove(Object value) {
        return table.remove(value);
    }

    public boolean contains(Object value) {
        return table.containsKey(value);
    }

    public void clear() {
        table.clear();
    }

    @Override
    public boolean isComposite() {
        return true;
    }

    @Override
    public String cycle() {
        return "Set{...}";
    }

    @Override
    public void show(Text.Display to, int depth) {
        table.settle();
        to.sequence("Set{", table.keys, table.count(), "}", depth);
    }

    @Override
    public String toString() {
        return Text.str(this);
    }
}
