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

import java.util.List;

public final class FrogletClassDeclaration extends ASTWrapperPsiElement implements PsiNameIdentifierOwner {
    public FrogletClassDeclaration(@NotNull ASTNode node) { super(node); }

    @Override public @Nullable String getName() {
        PsiElement identifier = getNameIdentifier();
        return identifier == null ? null : identifier.getText();
    }

    public boolean isExported() {
        PsiElement parent = getParent();
        return parent != null && parent.getNode() != null &&
            parent.getNode().getElementType() == FrogletElementTypes.EXPORT_DECLARATION;
    }

    public boolean isAbstract() {
        return getText().stripLeading().startsWith("abstract class ") ||
            getText().stripLeading().startsWith("abstract struct ");
    }

    public boolean isStruct() {
        return getText().stripLeading().matches("(?:export\\s+)?(?:abstract\\s+)?struct\\s+.*");
    }

    public @Nullable String getBaseClassName() {
        boolean afterExtends = false;
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (!afterExtends) {
                afterExtends = child.textMatches("extends");
                continue;
            }
            if (child.getNode() != null && child.getNode().getElementType() == FrogletElementTypes.TYPE_REFERENCE) {
                return child.getText().trim();
            }
        }
        return null;
    }

    public @NotNull List<String> getInterfaceNames() {
        return FrogletTypeDeclarationSupport.headerTypeNames(this, getBaseClassName() != null);
    }

    public boolean isAtModuleScope() {
        PsiElement parent = getParent();
        return parent instanceof FrogletFile || parent != null && parent.getNode() != null &&
            parent.getNode().getElementType() == FrogletElementTypes.EXPORT_DECLARATION &&
            parent.getParent() instanceof FrogletFile;
    }

    @Override public @Nullable PsiElement getNameIdentifier() {
        boolean afterKeyword = false;
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (!afterKeyword) { afterKeyword = child.textMatches("class") || child.textMatches("struct"); continue; }
            if (child.getNode() != null && (child.getNode().getElementType() == FrogletTokenTypes.IDENTIFIER ||
                child.getNode().getElementType() == FrogletTokenTypes.TYPE_NAME)) return child;
        }
        return null;
    }

    @Override public PsiElement setName(@NotNull String name) throws IncorrectOperationException {
        PsiElement identifier = getNameIdentifier();
        if (identifier == null) throw new IncorrectOperationException("Class has no name.");
        Document document = PsiDocumentManager.getInstance(getProject()).getDocument(getContainingFile());
        if (document == null) throw new IncorrectOperationException("Class document is unavailable.");
        document.replaceString(identifier.getTextOffset(), identifier.getTextRange().getEndOffset(), name);
        PsiDocumentManager.getInstance(getProject()).commitDocument(document);
        return this;
    }
}
