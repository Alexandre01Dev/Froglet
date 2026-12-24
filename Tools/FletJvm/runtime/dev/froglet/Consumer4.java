package dev.froglet;

/** A function of four arguments that gives nothing: java.util.function has none. */
@FunctionalInterface
public interface Consumer4<A, B, C, D> {
    void accept(A first, B second, C third, D fourth);
}
