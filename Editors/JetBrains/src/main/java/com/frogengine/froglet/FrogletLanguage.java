package com.frogengine.froglet;

import com.intellij.lang.Language;
import org.jetbrains.annotations.NotNull;

public final class FrogletLanguage extends Language {
    public static final FrogletLanguage INSTANCE = new FrogletLanguage();

    private FrogletLanguage() {
        super("Froglet");
    }

    @Override
    public @NotNull String getDisplayName() {
        return "Froglet";
    }
}
