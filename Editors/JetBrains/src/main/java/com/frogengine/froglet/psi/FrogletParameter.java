package com.frogengine.froglet.psi;

import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import org.jetbrains.annotations.NotNull;

public final class FrogletParameter extends ASTWrapperPsiElement {
    public FrogletParameter(@NotNull ASTNode node) {
        super(node);
    }

    public boolean isReference() {
        return findChildByType(FrogletTokenTypes.REF_KEYWORD) != null;
    }
}
