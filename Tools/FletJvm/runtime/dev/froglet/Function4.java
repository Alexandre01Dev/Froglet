package dev.froglet;

/** A function of four arguments: java.util.function has none. */
@FunctionalInterface
public interface Function4<A, B, C, D, R> {
    R apply(A first, B second, C third, D fourth);
}
