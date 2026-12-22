package dev.froglet.rt;

/** A value that writes its own text. */
interface Shown {
    void show(Text.Display to, int depth);

    /** Whether it holds other values, itself perhaps. */
    boolean isComposite();

    /** What stands for it inside itself. */
    default String cycle() {
        return "<cycle>";
    }
}
