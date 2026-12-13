package dev.froglet.jvm;

import java.util.Arrays;
import java.util.Collections;
import java.util.List;

/**
 * What the Java side hands a Froglet program that runs on the JVM: the Froglet module {@code interop.jvm}
 * (Docs/froglet/java.md, "Java's parameters"). Tools/FletJvm compiles each of its calls to the static method of the
 * same name here. The command line's arguments are kept by {@link Launcher} before the program starts; system
 * properties, the environment and the JVM's facts are read when they are asked for.
 */
public final class JvmHost {
    private static volatile List<String> arguments = Collections.emptyList();

    private JvmHost() {
    }

    /** Called once by {@link Launcher}, or by a Java host before it loads a program. */
    public static void start(String[] args) {
        arguments = Collections.unmodifiableList(Arrays.asList(args.clone()));
    }

    /** {@code jvm.args()}: the program's arguments, after the jar on the command line. */
    public static List<String> args() {
        return arguments;
    }

    /** {@code jvm.property(name, fallback)}: {@code -Dname=value}, or the fallback. */
    public static String property(String name, String fallback) {
        return System.getProperty(name, fallback);
    }

    /** {@code jvm.env(name, fallback)}: an environment variable, or the fallback. */
    public static String env(String name, String fallback) {
        String value = System.getenv(name);
        return value != null ? value : fallback;
    }

    /** {@code jvm.version()}: {@code java.version}. */
    public static String version() {
        return System.getProperty("java.version", "");
    }

    /** {@code jvm.vendor()}: {@code java.vendor}. */
    public static String vendor() {
        return System.getProperty("java.vendor", "");
    }

    /** {@code jvm.maxMemory()}: the most memory the JVM may use, in bytes. */
    public static long maxMemory() {
        return Runtime.getRuntime().maxMemory();
    }
}
