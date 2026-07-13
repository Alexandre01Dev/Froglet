package com.frogengine.froglet.psi;

import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import org.jetbrains.annotations.NotNull;

public final class FrogletBreakStatement extends ASTWrapperPsiElement {
    public FrogletBreakStatement(@NotNull ASTNode node) {
        super(node);
    }
}
