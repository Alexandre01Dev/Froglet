package com.frogengine.froglet.psi;

import com.intellij.psi.PsiElement;
import org.jetbrains.annotations.NotNull;

import java.util.ArrayList;
import java.util.List;

final class FrogletTypeDeclarationSupport {
    private FrogletTypeDeclarationSupport() {
    }

    static @NotNull List<String> headerTypeNames(PsiElement declaration, boolean skipExtendedBase) {
        List<String> names = new ArrayList<>();
        boolean skipFirst = skipExtendedBase;
        for (PsiElement child = declaration.getFirstChild(); child != null; child = child.getNextSibling()) {
            if (child.getNode() == null || child.getNode().getElementType() != FrogletElementTypes.TYPE_REFERENCE) {
                continue;
            }
            String name = child.getText().trim();
            if (skipFirst) {
                skipFirst = false;
            } else if (!name.isEmpty()) {
                names.add(name);
            }
        }
        return List.copyOf(names);
    }
}
