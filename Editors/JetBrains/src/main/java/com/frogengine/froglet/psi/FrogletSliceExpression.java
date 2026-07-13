package com.frogengine.froglet.psi;

import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import org.jetbrains.annotations.NotNull;

/** PSI node for an allocating List slice such as values[::-1]. */
public final class FrogletSliceExpression extends ASTWrapperPsiElement {
    public FrogletSliceExpression(@NotNull ASTNode node) {
        super(node);
    }
}
