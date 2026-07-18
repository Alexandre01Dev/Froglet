package com.frogengine.froglet.psi;

import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiNamedElement;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;
import com.intellij.util.IncorrectOperationException;

public final class FrogletNativeDeclaration extends ASTWrapperPsiElement implements PsiNamedElement {
    public FrogletNativeDeclaration(@NotNull ASTNode node) { super(node); }

    @Override public @Nullable String getName() {
        if (isConstructorDeclaration()) return "init";
        if (isEventDeclaration()) {
            java.util.regex.Matcher matcher = java.util.regex.Pattern
                .compile("\\bevent\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)")
                .matcher(getText());
            if (matcher.find()) return matcher.group(1);
        }
        boolean declarationKindSeen = false;
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            String text = child.getText();
            if (text.equals("fun") || text.equals("type") || text.equals("property") || text.equals("event")) {
                declarationKindSeen = true;
            } else if (declarationKindSeen && child.getNode() != null &&
                (child.getNode().getElementType() == FrogletTokenTypes.IDENTIFIER ||
                    child.getNode().getElementType() == FrogletTokenTypes.TYPE_NAME)) {
                return text;
            }
        }
        return null;
    }

    @Override public PsiElement setName(@NotNull String name) throws IncorrectOperationException {
        throw new IncorrectOperationException("Froglet native interface declarations are read-only.");
    }

    public boolean isTypeDeclaration() { return getNode().getElementType() == FrogletElementTypes.NATIVE_TYPE; }
    public boolean isFunctionDeclaration() { return getNode().getElementType() == FrogletElementTypes.NATIVE_FUNCTION; }
    public boolean isConstructorDeclaration() {
        return getNode().getElementType() == FrogletElementTypes.NATIVE_CONSTRUCTOR;
    }
    public boolean isPropertyDeclaration() { return getNode().getElementType() == FrogletElementTypes.NATIVE_PROPERTY; }
    public boolean isEventDeclaration() { return getNode().getElementType() == FrogletElementTypes.NATIVE_EVENT; }
}
