package dev.froglet.rt;

/**
 * What the language calls the type of a value, how {@code ==} compares it, and its text. The names hold a {@code $}, which no
 * name of a program does: a class of the program has members of its own beside these.
 */
public abstract class Value {
    /** The name {@code typeOf} gives. */
    protected abstract String $typeName();

    /** What {@code ==} gives: by its content for a record, a struct or a Length, and otherwise whether it is the same one. */
    protected boolean $same(Object other) {
        return this == other;
    }

    /** Equal for two values that are the same. */
    protected int $hash() {
        return System.identityHashCode(this);
    }

    /** Whether it holds other values, itself perhaps. */
    protected boolean $isComposite() {
        return false;
    }

    protected void $show(Text.Display to, int depth) {
        to.text(toString());
    }

    /** Writes a record or an enum of a library compiled for the machine to the {@link Wire} that {@code to} is. */
    protected void $write(Object to) {
        throw new IllegalStateException($typeName());
    }

    /** What stands for it inside itself. */
    protected String $cycle() {
        return "<cycle>";
    }
}
