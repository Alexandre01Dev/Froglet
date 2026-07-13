package com.frogengine.froglet;

import com.intellij.openapi.fileTypes.LanguageFileType;
import org.jetbrains.annotations.Nls;
import org.jetbrains.annotations.NonNls;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import javax.swing.Icon;

public final class FrogletFileType extends LanguageFileType {
    public static final FrogletFileType INSTANCE = new FrogletFileType();

    private FrogletFileType() {
        super(FrogletLanguage.INSTANCE);
    }

    @Override
    public @NonNls @NotNull String getName() {
        return "Froglet";
    }

    @Override
    public @Nls @NotNull String getDescription() {
        return "Froglet source file";
    }

    @Override
    public @NonNls @NotNull String getDefaultExtension() {
        return "flet";
    }

    @Override
    public @Nullable Icon getIcon() {
        return FrogletIcons.FILE;
    }
}
