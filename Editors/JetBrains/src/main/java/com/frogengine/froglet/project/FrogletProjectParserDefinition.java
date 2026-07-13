package com.frogengine.froglet.project;

import com.intellij.extapi.psi.PsiFileBase;
import com.intellij.lang.ASTNode;
import com.intellij.lang.ParserDefinition;
import com.intellij.lang.PsiBuilder;
import com.intellij.lang.PsiParser;
import com.intellij.lexer.Lexer;
import com.intellij.openapi.fileTypes.FileType;
import com.intellij.openapi.project.Project;
import com.intellij.psi.FileViewProvider;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.tree.IFileElementType;
import com.intellij.psi.tree.TokenSet;
import org.jetbrains.annotations.NotNull;

public final class FrogletProjectParserDefinition implements ParserDefinition {
    private static final IFileElementType FILE = new IFileElementType(FrogletProjectLanguage.INSTANCE);

    @Override public @NotNull Lexer createLexer(Project project) { return new FrogletProjectLexer(); }
    @Override public @NotNull PsiParser createParser(Project project) {
        return (root, builder) -> {
            PsiBuilder.Marker marker = builder.mark();
            while (!builder.eof()) builder.advanceLexer();
            marker.done(root);
            return builder.getTreeBuilt();
        };
    }
    @Override public @NotNull IFileElementType getFileNodeType() { return FILE; }
    @Override public @NotNull TokenSet getCommentTokens() { return TokenSet.create(FrogletProjectTokenTypes.COMMENT); }
    @Override public @NotNull TokenSet getStringLiteralElements() { return TokenSet.EMPTY; }
    @Override public @NotNull PsiElement createElement(ASTNode node) {
        return new com.intellij.extapi.psi.ASTWrapperPsiElement(node);
    }
    @Override public @NotNull PsiFile createFile(@NotNull FileViewProvider viewProvider) {
        return new PsiFileBase(viewProvider, FrogletProjectLanguage.INSTANCE) {
            @Override public @NotNull FileType getFileType() { return FrogletProjectFileType.INSTANCE; }
        };
    }
}
