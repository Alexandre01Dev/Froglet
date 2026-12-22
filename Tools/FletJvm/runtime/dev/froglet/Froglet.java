package dev.froglet;

import dev.froglet.rt.Rt;

/** What a Java program can ask of the libraries that frog makes. */
public final class Froglet {
    private Froglet() {
    }

    /**
     * Lets go now of an object of a library that is compiled for the machine, of which Java's memory shows nothing: an image, a
     * large table. Without it, that happens once Java holds the object no more. Any use of the object afterwards is an
     * {@link IllegalStateException}. An object of a library compiled to Java's classes is Java's own, and stays as it is.
     */
    public static void release(Object object) {
        Rt.release(object);
    }
}
