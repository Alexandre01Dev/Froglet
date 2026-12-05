package dev.froglet.greeting;

/**
 * What greeting.android.flet's externs call. The JNI glue calls static methods: in Kotlin, the same class is
 * {@code object Greeter} with {@code @JvmStatic} on each function (FrogletBindingsStaticCheck.java refuses one without).
 */
public final class Greeter {
    private Greeter() {}

    /** greet("Ada") is "Hello, Ada!"; an empty name throws, and Froglet sees FLET3106 with this exception's text. */
    public static String greet(String name) {
        if (name.isEmpty())
            throw new IllegalArgumentException("a name is needed");
        return "Hello, " + name + "!";
    }

    /** Quiet from 22:00 to 07:00. */
    public static boolean isQuiet(int hour) {
        return hour >= 22 || hour < 7;
    }
}
