package com.frogengine.froglet.psi;

import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import org.jetbrains.annotations.NotNull;

/** PSI wrapper for a direct base-class call such as {@code super.update(dt)}. */
public final class FrogletSuperExpression extends ASTWrapperPsiElement {
    public FrogletSuperExpression(@NotNull ASTNode node) {
        super(node);
    }

    public @NotNull String getMethodName() {
        String text = getText();
        int dot = text.indexOf('.');
        if (dot < 0) return "";
        int end = text.indexOf('(', dot + 1);
        return (end < 0 ? text.substring(dot + 1) : text.substring(dot + 1, end)).trim();
    }
}
