package com.frogengine.froglet.psi;

import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import org.jetbrains.annotations.NotNull;

public final class FrogletContinueStatement extends ASTWrapperPsiElement {
    public FrogletContinueStatement(@NotNull ASTNode node) {
        super(node);
    }
}
