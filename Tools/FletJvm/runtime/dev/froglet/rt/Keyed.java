package dev.froglet.rt;

/** What {@code for (key, value in map)} goes through. */
interface Keyed extends Walked {
    Object valueAt(int position);
}
