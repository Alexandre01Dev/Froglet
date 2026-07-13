package com.frogengine.froglet.psi;

import com.frogengine.froglet.FrogletLanguage;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NonNls;
import org.jetbrains.annotations.NotNull;

public final class FrogletElementType extends IElementType {
    public FrogletElementType(@NonNls @NotNull String debugName) {
        super(debugName, FrogletLanguage.INSTANCE);
    }
}
