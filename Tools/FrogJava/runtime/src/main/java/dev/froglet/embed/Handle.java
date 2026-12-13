package dev.froglet.embed;

import java.lang.ref.Cleaner;

/**
 * A Froglet value (an object, a list) that stays in the embedded FletVm, held by a generated class. Released when the
 * Java object that holds it is collected. Not part of the generated API: generated classes keep it private.
 */
public final class Handle {
    private static final Cleaner CLEANER = Cleaner.create();

    final EmbeddedModule module;
    final long number;

    Handle(EmbeddedModule module, long number) {
        this.module = module;
        this.number = number;
    }

    /** Registers {@code owner}'s collection as the moment this handle is released. */
    public void bind(Object owner) {
        EmbeddedModule target = module;
        long released = number;
        CLEANER.register(owner, () -> target.releaseLater(released));
    }
}
