package dev.froglet.rt;

/** What {@code value[index]} reads and writes. */
interface Indexed {
    Object at(Object index);

    /** False when the collection takes no indexed assignment. */
    boolean put(Object index, Object value);
}
