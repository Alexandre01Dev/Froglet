package dev.froglet;

/** A function of three arguments: java.util.function has none. */
@FunctionalInterface
public interface Function3<A, B, C, R> {
    R apply(A first, B second, C third);
}
