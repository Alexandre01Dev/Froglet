package dev.froglet.jvm;

import java.util.Collections;
import java.util.List;
import java.util.Arrays;

/**
 * What the Java side hands a Froglet program that runs on the JVM: the command line's arguments, kept by
 * {@link Launcher} before the program starts. System properties, the environment and the JVM's own facts are read where
 * they are asked for.
 */
public final class JvmHost {
    private static volatile List<String> arguments = Collections.emptyList();

    private JvmHost() {
    }

    /** Called once by {@link Launcher}, or by a Java host before it loads a program. */
    public static void start(String[] args) {
        arguments = Collections.unmodifiableList(Arrays.asList(args.clone()));
    }

    /** The program's arguments, after the jar on the command line. */
    public static List<String> arguments() {
        return arguments;
    }
}
