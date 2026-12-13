package dev.froglet;

import java.nio.file.Path;

/**
 * A Froglet library as the generated classes run it: {@code Scoring.module()}. The generated classes call it; a Java
 * program uses it only to reload the library's code while it runs (development).
 */
public interface FrogletModule {
    /** The library's name, its module file's name. */
    String name();

    /** The engine that runs it: {@code "embedded"} (FletVm) or {@code "jvm"} (JVM bytecode). */
    String engine();

    /** How many times its code was replaced since it was loaded. */
    int generation();

    /**
     * Replaces the library's code with the bytecode at {@code bytecode} ({@code frog build --bytecode}). Its top level
     * runs again; a global whose name and kind did not change keeps its value. An object made before is refused
     * afterwards ({@code FLETJ2001}). When the new code cannot be loaded, the old one stays and this throws.
     *
     * @throws FrogletException when the new code cannot be read or its top level fails
     * @throws UnsupportedOperationException when the engine cannot reload ({@code jvm})
     */
    void reload(Path bytecode);

    /**
     * Reloads the library whenever the file {@code bytecode} changes, from a daemon thread; a failed reload is written
     * to {@code System.err} and the old code stays. {@code -Dfroglet.reload=<file or folder>} does the same without code.
     */
    void watch(Path bytecode);

    /** Stops {@link #watch}. */
    void stopWatching();

    /** Runs {@code listener} after each successful reload, on the thread that reloaded. */
    void onReload(Runnable listener);
}
