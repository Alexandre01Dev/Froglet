package dev.froglet.rt;

/** A value that {@code ==} compares by its content. */
interface Same {
    boolean same(Object other);

    /** Equal for two values that are the same. */
    int sameHash();
}
