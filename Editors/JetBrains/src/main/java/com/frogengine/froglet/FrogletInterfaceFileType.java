package com.frogengine.froglet;

import com.intellij.openapi.fileTypes.LanguageFileType;
import org.jetbrains.annotations.Nls;
import org.jetbrains.annotations.NonNls;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import javax.swing.Icon;

public final class FrogletInterfaceFileType extends LanguageFileType {
    public static final FrogletInterfaceFileType INSTANCE = new FrogletInterfaceFileType();

    private FrogletInterfaceFileType() {
        super(FrogletLanguage.INSTANCE);
    }

    @Override public @NonNls @NotNull String getName() { return "Froglet Interface"; }
    @Override public @Nls @NotNull String getDescription() { return "Read-only Froglet native declarations"; }
    @Override public @NonNls @NotNull String getDefaultExtension() { return "fleti"; }
    @Override public @Nullable Icon getIcon() { return FrogletIcons.FILE; }
}
