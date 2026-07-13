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

public final class FrogletVariableDeclaration extends ASTWrapperPsiElement implements PsiNameIdentifierOwner {
    public FrogletVariableDeclaration(@NotNull ASTNode node) {
        super(node);
    }

    @Override
    public @Nullable String getName() {
        PsiElement identifier = getNameIdentifier();
        return identifier == null ? null : identifier.getText();
    }

    @Override
    public @Nullable PsiElement getNameIdentifier() {
        PsiElement typeReference = findChildByType(FrogletElementTypes.TYPE_REFERENCE);
        if (isTypeFirst() && typeReference != null) {
            for (PsiElement child = typeReference.getNextSibling(); child != null; child = child.getNextSibling()) {
                if (isIdentifier(child)) {
                    return child;
                }
            }
            return null;
        }
        boolean afterKeyword = false;
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (child.textMatches("ref") || child.textMatches("var") || child.textMatches("const")) {
                afterKeyword = true;
            } else if (isIdentifier(child) && (afterKeyword || typeReference == null)) {
                return child;
            }
        }
        return null;
    }

    public boolean isTypeFirst() {
        PsiElement typeReference = findChildByType(FrogletElementTypes.TYPE_REFERENCE);
        return typeReference != null && !typeReference.getText().stripLeading().startsWith(":");
    }

    public boolean hasExplicitType() {
        return findChildByType(FrogletElementTypes.TYPE_REFERENCE) != null;
    }

    public boolean isReference() {
        return findChildByType(FrogletTokenTypes.REF_KEYWORD) != null;
    }

    public boolean isExported() {
        PsiElement parent = getParent();
        return parent != null && parent.getNode() != null &&
            parent.getNode().getElementType() == FrogletElementTypes.EXPORT_DECLARATION;
    }

    public boolean isAtModuleScope() {
        PsiElement parent = getParent();
        return parent instanceof FrogletFile || parent != null && parent.getNode() != null &&
            parent.getNode().getElementType() == FrogletElementTypes.EXPORT_DECLARATION &&
            parent.getParent() instanceof FrogletFile;
    }

    public @NotNull String getTypeName() {
        PsiElement type = findChildByType(FrogletElementTypes.TYPE_REFERENCE);
        if (type == null) {
            return "Any";
        }
        String result = type.getText().strip();
        if (result.startsWith(":")) result = result.substring(1).stripLeading();
        return result.replaceAll("\\s+", "");
    }

    @Override
    public PsiElement setName(@NotNull String name) throws IncorrectOperationException {
        PsiElement identifier = getNameIdentifier();
        if (identifier == null) {
            throw new IncorrectOperationException("Variable has no name.");
        }
        Document document = PsiDocumentManager.getInstance(getProject()).getDocument(getContainingFile());
        if (document == null) {
            throw new IncorrectOperationException("Variable document is unavailable.");
        }
        document.replaceString(identifier.getTextOffset(), identifier.getTextRange().getEndOffset(), name);
        PsiDocumentManager.getInstance(getProject()).commitDocument(document);
        return this;
    }

    private static boolean isIdentifier(PsiElement element) {
        return element.getNode() != null &&
            (element.getNode().getElementType() == FrogletTokenTypes.IDENTIFIER ||
                element.getNode().getElementType() == FrogletTokenTypes.TYPE_NAME);
    }
}
