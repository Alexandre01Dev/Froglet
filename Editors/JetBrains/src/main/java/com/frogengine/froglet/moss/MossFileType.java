package com.frogengine.froglet.moss;

import com.intellij.openapi.fileTypes.LanguageFileType;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import javax.swing.Icon;

public final class MossFileType extends LanguageFileType {
    public static final MossFileType INSTANCE = new MossFileType();

    private MossFileType() { super(MossLanguage.INSTANCE); }
    @Override public @NotNull String getName() { return "MOSS"; }
    @Override public @NotNull String getDescription() { return "MOSS stylesheet"; }
    @Override public @NotNull String getDefaultExtension() { return "moss"; }
    @Override public @Nullable Icon getIcon() { return null; }
}
