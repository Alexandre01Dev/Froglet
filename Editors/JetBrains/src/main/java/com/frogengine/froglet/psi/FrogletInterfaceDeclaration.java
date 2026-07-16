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

public final class FrogletInterfaceDeclaration extends ASTWrapperPsiElement implements PsiNameIdentifierOwner {
    public FrogletInterfaceDeclaration(@NotNull ASTNode node) {
        super(node);
    }

    @Override public @Nullable String getName() {
        PsiElement identifier = getNameIdentifier();
        return identifier == null ? null : identifier.getText();
    }

    @Override public @Nullable PsiElement getNameIdentifier() {
        boolean afterKeyword = false;
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (!afterKeyword) {
                afterKeyword = child.textMatches("interface");
                continue;
            }
            if (child.getNode() != null && (child.getNode().getElementType() == FrogletTokenTypes.IDENTIFIER ||
                child.getNode().getElementType() == FrogletTokenTypes.TYPE_NAME)) return child;
        }
        return null;
    }

    public @NotNull List<String> getBaseInterfaceNames() {
        return FrogletTypeDeclarationSupport.headerTypeNames(this, false);
    }

    public boolean isExported() {
        PsiElement parent = getParent();
        return parent != null && parent.getNode() != null &&
            parent.getNode().getElementType() == FrogletElementTypes.EXPORT_DECLARATION;
    }

    public boolean isAtModuleScope() {
        return getParent() instanceof FrogletFile || parentExportedAtModuleScope();
    }

    private boolean parentExportedAtModuleScope() {
        PsiElement parent = getParent();
        return parent != null && parent.getNode() != null &&
            parent.getNode().getElementType() == FrogletElementTypes.EXPORT_DECLARATION &&
            parent.getParent() instanceof FrogletFile;
    }

    @Override public PsiElement setName(@NotNull String name) throws IncorrectOperationException {
        PsiElement identifier = getNameIdentifier();
        if (identifier == null) throw new IncorrectOperationException("Interface has no name.");
        Document document = PsiDocumentManager.getInstance(getProject()).getDocument(getContainingFile());
        if (document == null) throw new IncorrectOperationException("Interface document is unavailable.");
        document.replaceString(identifier.getTextOffset(), identifier.getTextRange().getEndOffset(), name);
        PsiDocumentManager.getInstance(getProject()).commitDocument(document);
        return this;
    }
}
