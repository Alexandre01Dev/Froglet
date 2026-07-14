package com.frogengine.froglet.navigation;

import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletInterfaceDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.frogengine.froglet.psi.FrogletNativeDeclaration;
import com.frogengine.froglet.psi.FrogletForBinding;
import com.intellij.lang.cacheBuilder.DefaultWordsScanner;
import com.intellij.lang.cacheBuilder.WordsScanner;
import com.intellij.lang.findUsages.FindUsagesProvider;
import com.intellij.psi.PsiElement;
import com.intellij.psi.tree.TokenSet;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

public final class FrogletFindUsagesProvider implements FindUsagesProvider {
    @Override
    public @Nullable WordsScanner getWordsScanner() {
        return new DefaultWordsScanner(
            new FrogletLexer(),
            TokenSet.create(FrogletTokenTypes.IDENTIFIER, FrogletTokenTypes.TYPE_NAME),
            FrogletTokenTypes.COMMENTS,
            FrogletTokenTypes.STRINGS
        );
    }

    @Override
    public boolean canFindUsagesFor(@NotNull PsiElement psiElement) {
        return psiElement instanceof FrogletFunctionDeclaration || psiElement instanceof FrogletClassDeclaration ||
            psiElement instanceof FrogletInterfaceDeclaration ||
            psiElement instanceof FrogletFieldDeclaration || psiElement instanceof FrogletVariableDeclaration ||
            psiElement instanceof FrogletNativeDeclaration || psiElement instanceof FrogletForBinding;
    }

    @Override
    public @Nullable String getHelpId(@NotNull PsiElement psiElement) {
        return null;
    }

    @Override
    public @NotNull String getType(@NotNull PsiElement element) {
        return element instanceof FrogletForBinding ? "Froglet for-loop item" : "Froglet symbol";
    }

    @Override
    public @NotNull String getDescriptiveName(@NotNull PsiElement element) {
        if (element instanceof com.intellij.psi.PsiNamedElement named && named.getName() != null) {
            return named.getName();
        }
        return element.getText();
    }

    @Override
    public @NotNull String getNodeText(@NotNull PsiElement element, boolean useFullName) {
        return getDescriptiveName(element);
    }
}
