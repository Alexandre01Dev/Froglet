package com.frogengine.froglet.psi;

import com.frogengine.froglet.completion.FrogletSymbolScanner;
import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import com.intellij.openapi.editor.Document;
import com.intellij.psi.PsiDocumentManager;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiNameIdentifierOwner;
import com.intellij.util.IncorrectOperationException;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

/** The body-scoped item introduced by a collection or integer-range loop. */
public final class FrogletForBinding extends ASTWrapperPsiElement implements PsiNameIdentifierOwner {
    public FrogletForBinding(@NotNull ASTNode node) {
        super(node);
    }

    @Override
    public @Nullable String getName() {
        PsiElement identifier = getNameIdentifier();
        return identifier == null ? null : identifier.getText();
    }

    @Override
    public @Nullable PsiElement getNameIdentifier() {
        for (PsiElement child = getFirstChild(); child != null; child = child.getNextSibling()) {
            if (child.getNode() != null && (child.getNode().getElementType() == FrogletTokenTypes.IDENTIFIER ||
                child.getNode().getElementType() == FrogletTokenTypes.TYPE_NAME)) {
                return child;
            }
        }
        return null;
    }

    public @NotNull String getTypeName() {
        FrogletForStatement statement = PsiTreeUtil.getParentOfType(this, FrogletForStatement.class);
        if (statement == null) return "Any";
        if (PsiTreeUtil.findChildOfType(statement, FrogletRangeExpression.class) != null) return "Int";
        int body = statement.getText().indexOf('{');
        if (body < 0 || getName() == null) return "Any";
        FrogletSymbolScanner.ValueSymbol symbol = FrogletSymbolScanner.scan(
            getContainingFile().getText(), statement.getTextOffset() + body + 1).visibleValues().get(getName());
        return symbol == null ? "Any" : symbol.typeName();
    }

    @Override
    public PsiElement setName(@NotNull String name) throws IncorrectOperationException {
        PsiElement identifier = getNameIdentifier();
        if (identifier == null) {
            throw new IncorrectOperationException("For-loop binding has no name.");
        }
        Document document = PsiDocumentManager.getInstance(getProject()).getDocument(getContainingFile());
        if (document == null) {
            throw new IncorrectOperationException("For-loop document is unavailable.");
        }
        document.replaceString(identifier.getTextOffset(), identifier.getTextRange().getEndOffset(), name);
        PsiDocumentManager.getInstance(getProject()).commitDocument(document);
        return this;
    }
}
