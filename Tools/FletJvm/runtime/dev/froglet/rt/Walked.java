package dev.froglet.rt;

/** What {@code for (x in value)} goes through. */
interface Walked extends Counted {
    /** Moved by every change, so that a loop over a collection that changes fails (FLET2504). */
    int version();

    Object walk(int position);
}
