package dev.froglet.jvm;

import dev.froglet.FrogletModule;
import java.nio.file.Path;
import java.util.Objects;

/**
 * A Froglet library compiled to JVM bytecode by Tools/FletJvm: what a generated class's {@code module()} answers with
 * the jvm engine. Its code is the implementation class's; it cannot be replaced while the program runs.
 */
public final class JvmModule implements FrogletModule {
    private final String name;
    private final Class<?> implementation;

    public JvmModule(String name, Class<?> implementation) {
        this.name = Objects.requireNonNull(name, "name");
        this.implementation = Objects.requireNonNull(implementation, "implementation");
    }

    @Override
    public String name() {
        return name;
    }

    @Override
    public String engine() {
        return "jvm";
    }

    @Override
    public int generation() {
        return 0;
    }

    @Override
    public void reload(Path bytecode) {
        throw new UnsupportedOperationException("The jvm engine runs " + implementation.getName()
            + ", compiled ahead of time: reload is the embedded engine's (frog build --java --engine embedded).");
    }

    @Override
    public void watch(Path bytecode) {
        reload(bytecode);
    }

    @Override
    public void stopWatching() {
        // Nothing is watched.
    }

    @Override
    public void onReload(Runnable listener) {
        Objects.requireNonNull(listener, "listener");
    }
}
