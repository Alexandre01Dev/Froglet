package com.frogengine.froglet.parser;

import com.frogengine.froglet.FrogletLanguage;
import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletFile;
import com.frogengine.froglet.psi.FrogletElementTypes;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletInterfaceDeclaration;
import com.frogengine.froglet.psi.FrogletFieldDeclaration;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.frogengine.froglet.psi.FrogletConstructorDeclaration;
import com.frogengine.froglet.psi.FrogletNativeDeclaration;
import com.frogengine.froglet.psi.FrogletForBinding;
import com.frogengine.froglet.psi.FrogletForStatement;
import com.frogengine.froglet.psi.FrogletRangeExpression;
import com.frogengine.froglet.psi.FrogletSliceExpression;
import com.frogengine.froglet.psi.FrogletBreakStatement;
import com.frogengine.froglet.psi.FrogletContinueStatement;
import com.frogengine.froglet.psi.FrogletParameter;
import com.frogengine.froglet.psi.FrogletReferenceExpression;
import com.frogengine.froglet.psi.FrogletSuperExpression;
import com.intellij.lang.ASTNode;
import com.intellij.lang.ParserDefinition;
import com.intellij.lang.PsiParser;
import com.intellij.lexer.Lexer;
import com.intellij.openapi.project.Project;
import com.intellij.psi.FileViewProvider;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.tree.IFileElementType;
import com.intellij.psi.tree.TokenSet;
import org.jetbrains.annotations.NotNull;

public final class FrogletParserDefinition implements ParserDefinition {
    public static final IFileElementType FILE = new IFileElementType(FrogletLanguage.INSTANCE);

    @Override
    public @NotNull Lexer createLexer(Project project) {
        return new FrogletLexer();
    }

    @Override
    public @NotNull PsiParser createParser(Project project) {
        return new FrogletParser();
    }

    @Override
    public @NotNull IFileElementType getFileNodeType() {
        return FILE;
    }

    @Override
    public @NotNull TokenSet getCommentTokens() {
        return FrogletTokenTypes.COMMENTS;
    }

    @Override
    public @NotNull TokenSet getStringLiteralElements() {
        return FrogletTokenTypes.STRINGS;
    }

    @Override
    public @NotNull PsiElement createElement(ASTNode node) {
        if (node.getElementType() == FrogletElementTypes.FUNCTION_DECLARATION) {
            return new FrogletFunctionDeclaration(node);
        }
        if (node.getElementType() == FrogletElementTypes.CLASS_DECLARATION ||
            node.getElementType() == FrogletElementTypes.STRUCT_DECLARATION) {
            return new FrogletClassDeclaration(node);
        }
        if (node.getElementType() == FrogletElementTypes.INTERFACE_DECLARATION) {
            return new FrogletInterfaceDeclaration(node);
        }
        if (node.getElementType() == FrogletElementTypes.FIELD_DECLARATION) {
            return new FrogletFieldDeclaration(node);
        }
        if (node.getElementType() == FrogletElementTypes.VARIABLE_DECLARATION) {
            return new FrogletVariableDeclaration(node);
        }
        if (node.getElementType() == FrogletElementTypes.CONSTRUCTOR_DECLARATION) {
            return new FrogletConstructorDeclaration(node);
        }
        if (node.getElementType() == FrogletElementTypes.FOR_STATEMENT) {
            return new FrogletForStatement(node);
        }
        if (node.getElementType() == FrogletElementTypes.FOR_BINDING) {
            return new FrogletForBinding(node);
        }
        if (node.getElementType() == FrogletElementTypes.RANGE_EXPRESSION) {
            return new FrogletRangeExpression(node);
        }
        if (node.getElementType() == FrogletElementTypes.SLICE_EXPRESSION) {
            return new FrogletSliceExpression(node);
        }
        if (node.getElementType() == FrogletElementTypes.BREAK_STATEMENT) {
            return new FrogletBreakStatement(node);
        }
        if (node.getElementType() == FrogletElementTypes.CONTINUE_STATEMENT) {
            return new FrogletContinueStatement(node);
        }
        if (node.getElementType() == FrogletElementTypes.PARAMETER) {
            return new FrogletParameter(node);
        }
        if (node.getElementType() == FrogletElementTypes.REFERENCE_EXPRESSION) {
            return new FrogletReferenceExpression(node);
        }
        if (node.getElementType() == FrogletElementTypes.SUPER_EXPRESSION) {
            return new FrogletSuperExpression(node);
        }
        if (node.getElementType() == FrogletElementTypes.NATIVE_FUNCTION ||
            node.getElementType() == FrogletElementTypes.NATIVE_CONSTRUCTOR ||
            node.getElementType() == FrogletElementTypes.NATIVE_TYPE ||
            node.getElementType() == FrogletElementTypes.NATIVE_PROPERTY ||
            node.getElementType() == FrogletElementTypes.NATIVE_EVENT) {
            return new FrogletNativeDeclaration(node);
        }
        return new com.intellij.extapi.psi.ASTWrapperPsiElement(node);
    }

    @Override
    public @NotNull PsiFile createFile(@NotNull FileViewProvider viewProvider) {
        return new FrogletFile(viewProvider);
    }
}
