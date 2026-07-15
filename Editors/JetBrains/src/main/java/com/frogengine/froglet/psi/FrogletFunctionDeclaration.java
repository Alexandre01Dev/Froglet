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

public final class FrogletFunctionDeclaration extends ASTWrapperPsiElement implements PsiNameIdentifierOwner {
    public FrogletFunctionDeclaration(@NotNull ASTNode node) {
        super(node);
    }

    @Override
    public @Nullable String getName() {
        PsiElement identifier = getNameIdentifier();
        return identifier == null ? null : identifier.getText();
    }

    @Override
    public @Nullable PsiElement getNameIdentifier() {
        boolean afterFun = false;
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (!afterFun) {
                afterFun = child.textMatches("fun");
                continue;
            }
            if (child.getNode() != null &&
                (child.getNode().getElementType() == FrogletTokenTypes.IDENTIFIER ||
                    child.getNode().getElementType() == FrogletTokenTypes.TYPE_NAME)) {
                return child;
            }
        }
        return null;
    }

    @Override
    public PsiElement setName(@NotNull String name) throws IncorrectOperationException {
        if (!name.matches("[\\p{L}_][\\p{L}\\p{Nd}_]*")) {
            throw new IncorrectOperationException("Invalid Froglet identifier: " + name);
        }
        PsiElement identifier = getNameIdentifier();
        if (identifier == null) {
            throw new IncorrectOperationException("Function has no name identifier.");
        }
        Document document = PsiDocumentManager.getInstance(getProject()).getDocument(getContainingFile());
        if (document == null) {
            throw new IncorrectOperationException("Function document is unavailable.");
        }
        document.replaceString(identifier.getTextRange().getStartOffset(), identifier.getTextRange().getEndOffset(), name);
        PsiDocumentManager.getInstance(getProject()).commitDocument(document);
        return this;
    }

    public boolean isExported() {
        PsiElement parent = getParent();
        return parent != null && parent.getNode() != null &&
            parent.getNode().getElementType() == FrogletElementTypes.EXPORT_DECLARATION;
    }

    public boolean isAtModuleScope() {
        PsiElement parent = getParent();
        if (parent instanceof FrogletFile) {
            return true;
        }
        return parent != null && parent.getNode() != null &&
            parent.getNode().getElementType() == FrogletElementTypes.EXPORT_DECLARATION &&
            parent.getParent() instanceof FrogletFile;
    }

    public @NotNull String getSignature() {
        String text = getText();
        int body = text.indexOf('{');
        String header = body < 0 ? text : text.substring(0, body);
        return header.trim().replaceAll("\\s+", " ");
    }

    public boolean isAbstract() {
        return hasModifier("abstract");
    }

    public boolean isOverride() {
        return hasModifier("override");
    }

    public boolean isStatic() {
        return hasModifier("static");
    }

    public boolean hasModifier(@NotNull String modifier) {
        String header = getText();
        int body = header.indexOf('{');
        if (body >= 0) header = header.substring(0, body);
        int fun = header.indexOf("fun");
        if (fun < 0) return false;
        for (String token : header.substring(0, fun).trim().split("\\s+")) {
            if (modifier.equals(token)) return true;
        }
        return false;
    }

    public boolean hasBody() {
        return findChildByType(FrogletElementTypes.BLOCK) != null;
    }

    public @NotNull String getContractSignature() {
        return getSignature().replaceFirst("^(?:(?:abstract|override)\\s+)+", "");
    }

    public @NotNull List<FrogletParameter> getParameters() {
        return com.intellij.psi.util.PsiTreeUtil.getChildrenOfTypeAsList(this, FrogletParameter.class);
    }

    public @NotNull String getReturnTypeName() {
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (child.getNode() != null && child.getNode().getElementType() == FrogletElementTypes.TYPE_REFERENCE) {
                return child.getText().trim();
            }
        }
        return "Any";
    }
}
