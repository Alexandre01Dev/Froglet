package com.frogengine.froglet.psi;

import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import org.jetbrains.annotations.NotNull;

import com.intellij.psi.PsiElement;

public final class FrogletParameter extends ASTWrapperPsiElement {
    public FrogletParameter(@NotNull ASTNode node) {
        super(node);
    }

    public boolean isReference() {
        return findChildByType(FrogletTokenTypes.REF_KEYWORD) != null;
    }

    public @NotNull String getName() {
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (child.getNode() != null && (child.getNode().getElementType() == FrogletTokenTypes.IDENTIFIER ||
                child.getNode().getElementType() == FrogletTokenTypes.TYPE_NAME)) return child.getText();
        }
        return "";
    }

    public @NotNull String getTypeName() {
        PsiElement type = findChildByType(FrogletElementTypes.TYPE_REFERENCE);
        return type == null ? "Any" : type.getText().trim();
    }
}
