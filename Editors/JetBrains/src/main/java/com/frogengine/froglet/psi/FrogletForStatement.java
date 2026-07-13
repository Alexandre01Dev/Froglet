package com.frogengine.froglet.psi;

import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import com.intellij.psi.util.PsiTreeUtil;
import com.intellij.psi.PsiElement;
import com.intellij.openapi.util.TextRange;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

public final class FrogletForStatement extends ASTWrapperPsiElement {
    public FrogletForStatement(@NotNull ASTNode node) {
        super(node);
    }

    public @Nullable FrogletForBinding getBinding() {
        return PsiTreeUtil.getChildOfType(this, FrogletForBinding.class);
    }

    /** Returns the loop body, excluding any parenthesized expression nodes in the header. */
    public @Nullable PsiElement getBody() {
        PsiElement body = null;
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (child.getNode() != null && child.getNode().getElementType() == FrogletElementTypes.BLOCK) {
                body = child;
            }
        }
        return body;
    }

    public boolean isInsideBody(@NotNull PsiElement element) {
        PsiElement body = getBody();
        return body != null && isBodyOffset(body.getTextRange(), element.getTextOffset());
    }

    static boolean isBodyOffset(@NotNull TextRange bodyRange, int elementOffset) {
        return elementOffset >= bodyRange.getStartOffset() && elementOffset < bodyRange.getEndOffset();
    }
}
