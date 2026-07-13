package com.frogengine.froglet.psi;

import com.frogengine.froglet.FrogletFileType;
import com.frogengine.froglet.FrogletLanguage;
import com.frogengine.froglet.FrogletInterfaceFileType;
import com.intellij.openapi.fileTypes.FileType;
import com.intellij.extapi.psi.PsiFileBase;
import com.intellij.psi.FileViewProvider;
import org.jetbrains.annotations.NotNull;

public final class FrogletFile extends PsiFileBase {
    public FrogletFile(@NotNull FileViewProvider viewProvider) {
        super(viewProvider, FrogletLanguage.INSTANCE);
    }

    @Override
    public @NotNull FileType getFileType() {
        return getVirtualFile() != null && getVirtualFile().getName().endsWith(".fleti")
            ? FrogletInterfaceFileType.INSTANCE
            : FrogletFileType.INSTANCE;
    }

    @Override
    public String toString() {
        return getFileType() == FrogletInterfaceFileType.INSTANCE ? "Froglet Interface File" : "Froglet File";
    }
}
