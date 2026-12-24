package dev.froglet;

/** A function of three arguments that gives nothing: java.util.function has none. */
@FunctionalInterface
public interface Consumer3<A, B, C> {
    void accept(A first, B second, C third);
}
