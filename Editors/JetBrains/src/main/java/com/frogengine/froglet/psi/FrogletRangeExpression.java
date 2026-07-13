package com.frogengine.froglet.psi;

import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import com.intellij.psi.PsiElement;
import org.jetbrains.annotations.NotNull;

public final class FrogletRangeExpression extends ASTWrapperPsiElement {
    public FrogletRangeExpression(@NotNull ASTNode node) {
        super(node);
    }

    public boolean hasExplicitStep() {
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (child.getNode() != null &&
                child.getNode().getElementType() == FrogletElementTypes.RANGE_STEP_KEYWORD) {
                return true;
            }
        }
        return false;
    }
}
