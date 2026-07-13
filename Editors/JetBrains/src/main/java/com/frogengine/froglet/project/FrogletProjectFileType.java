package com.frogengine.froglet.project;

import com.frogengine.froglet.FrogletIcons;
import com.intellij.openapi.fileTypes.LanguageFileType;
import org.jetbrains.annotations.NotNull;

import javax.swing.Icon;

public final class FrogletProjectFileType extends LanguageFileType {
    public static final FrogletProjectFileType INSTANCE = new FrogletProjectFileType();

    private FrogletProjectFileType() {
        super(FrogletProjectLanguage.INSTANCE);
    }

    @Override public @NotNull String getName() { return "Froglet Project"; }
    @Override public @NotNull String getDescription() { return "Froglet project auto-include manifest"; }
    @Override public @NotNull String getDefaultExtension() { return "fletproj"; }
    @Override public Icon getIcon() { return FrogletIcons.FILE; }
}
