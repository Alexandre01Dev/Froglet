package com.frogengine.froglet.psi;

import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import com.intellij.openapi.editor.Document;
import com.intellij.psi.PsiDocumentManager;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiNameIdentifierOwner;
import com.intellij.util.IncorrectOperationException;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

public final class FrogletFieldDeclaration extends ASTWrapperPsiElement implements PsiNameIdentifierOwner {
    public FrogletFieldDeclaration(@NotNull ASTNode node) { super(node); }

    @Override public @Nullable String getName() {
        PsiElement identifier = getNameIdentifier();
        return identifier == null ? null : identifier.getText();
    }

    @Override public @Nullable PsiElement getNameIdentifier() {
        boolean afterKeyword = false;
        PsiElement typeReference = findChildByType(FrogletElementTypes.TYPE_REFERENCE);
        boolean afterType = false;
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (child.textMatches("var") || child.textMatches("const")) {
                afterKeyword = true;
            } else if (child == typeReference) {
                afterType = true;
            } else if ((afterKeyword || afterType) && child.getNode() != null &&
                (child.getNode().getElementType() == FrogletTokenTypes.IDENTIFIER ||
                    child.getNode().getElementType() == FrogletTokenTypes.TYPE_NAME)) {
                return child;
            }
        }
        return null;
    }

    public boolean isConstant() { return getText().stripLeading().startsWith("const "); }

    public String getTypeName() {
        PsiElement typeReference = findChildByType(FrogletElementTypes.TYPE_REFERENCE);
        if (typeReference != null) {
            java.util.regex.Matcher name = java.util.regex.Pattern
                .compile("[\\p{L}_][\\p{L}\\p{Nd}_]*")
                .matcher(typeReference.getText());
            String result = "Any";
            while (name.find()) {
                result = name.group();
            }
            return result;
        }
        java.util.regex.Matcher matcher = java.util.regex.Pattern.compile(":\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)")
            .matcher(getText());
        return matcher.find() ? matcher.group(1) : "Any";
    }

    @Override public PsiElement setName(@NotNull String name) throws IncorrectOperationException {
        PsiElement identifier = getNameIdentifier();
        if (identifier == null) throw new IncorrectOperationException("Field has no name.");
        Document document = PsiDocumentManager.getInstance(getProject()).getDocument(getContainingFile());
        if (document == null) throw new IncorrectOperationException("Field document is unavailable.");
        document.replaceString(identifier.getTextOffset(), identifier.getTextRange().getEndOffset(), name);
        PsiDocumentManager.getInstance(getProject()).commitDocument(document);
        return this;
    }
}
