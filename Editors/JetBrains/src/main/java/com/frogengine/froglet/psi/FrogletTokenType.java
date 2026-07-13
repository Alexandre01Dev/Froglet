package com.frogengine.froglet.psi;

import com.frogengine.froglet.FrogletLanguage;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NonNls;
import org.jetbrains.annotations.NotNull;

public final class FrogletTokenType extends IElementType {
    public FrogletTokenType(@NonNls @NotNull String debugName) {
        super(debugName, FrogletLanguage.INSTANCE);
    }

    @Override
    public String toString() {
        return "FrogletTokenType." + super.toString();
    }
}
