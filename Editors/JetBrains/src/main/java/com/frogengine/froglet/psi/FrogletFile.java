package com.frogengine.froglet.psi;

import com.frogengine.froglet.FrogletFileType;
import com.frogengine.froglet.FrogletLanguage;
import com.intellij.extapi.psi.PsiFileBase;
import com.intellij.psi.FileViewProvider;
import org.jetbrains.annotations.NotNull;

public final class FrogletFile extends PsiFileBase {
    public FrogletFile(@NotNull FileViewProvider viewProvider) {
        super(viewProvider, FrogletLanguage.INSTANCE);
    }

    @Override
    public @NotNull FrogletFileType getFileType() {
        return FrogletFileType.INSTANCE;
    }

    @Override
    public String toString() {
        return "Froglet File";
    }
}
