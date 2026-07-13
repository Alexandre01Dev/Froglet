package com.frogengine.froglet.collections;

import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletFile;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.PsiElement;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

public final class FrogletCollectionAnnotator implements Annotator {
    @Override public void annotate(@NotNull PsiElement element, @NotNull AnnotationHolder holder) {
        if (!(element instanceof FrogletFile file) || file.getName().endsWith(".fleti")) return;
        Map<String, String> types = new LinkedHashMap<>();
        for (FrogletVariableDeclaration declaration :
            PsiTreeUtil.findChildrenOfType(file, FrogletVariableDeclaration.class)) {
            if (declaration.getName() != null) types.put(declaration.getName(), collectionType(declaration));
        }
        for (FrogletCollectionIterationAnalyzer.Issue issue :
            FrogletCollectionIterationAnalyzer.analyze(file.getText(), types)) {
            error(holder, issue.range(), issue.code() + " " + issue.message());
        }
        List<Token> tokens = lex(file.getText());
        for (int index = 0; index + 2 < tokens.size(); index++) {
            Token receiver = tokens.get(index);
            if (!isIdentifier(receiver.type()) || tokens.get(index + 1).type() != FrogletTokenTypes.LEFT_BRACKET) {
                continue;
            }
            String type = types.getOrDefault(receiver.text(), "Any");
            int close = matchingBracket(tokens, index + 1);
            if (close < 0) continue;
            TextRange range = new TextRange(receiver.start(), tokens.get(close).end());
            if (!type.equals("Any") && !type.equals("List") && !type.equals("Map")) {
                error(holder, range, "FLET2503 Type '" + type + "' does not support indexing.");
            } else if (type.equals("List") && close > index + 2) {
                Token listIndex = tokens.get(index + 2);
                if (listIndex.type() == FrogletTokenTypes.STRING ||
                    listIndex.type() == FrogletTokenTypes.NUMBER && listIndex.text().contains(".")) {
                    error(holder, listIndex.range(), "FLET2501 List index must be an Int within bounds.");
                }
            }
            index = close;
        }
    }

    private static String collectionType(FrogletVariableDeclaration declaration) {
        if (!declaration.getTypeName().equals("Any")) return declaration.getTypeName();
        int equals = declaration.getText().indexOf('=');
        if (equals < 0) return "Any";
        String initializer = declaration.getText().substring(equals + 1).stripLeading();
        if (initializer.startsWith("[")) return "List";
        if (initializer.startsWith("{")) return "Map";
        return "Any";
    }

    private static int matchingBracket(List<Token> tokens, int open) {
        int depth = 0;
        for (int index = open; index < tokens.size(); index++) {
            if (tokens.get(index).type() == FrogletTokenTypes.LEFT_BRACKET) depth++;
            else if (tokens.get(index).type() == FrogletTokenTypes.RIGHT_BRACKET && --depth == 0) return index;
        }
        return -1;
    }

    private static List<Token> lex(CharSequence source) {
        FrogletLexer lexer = new FrogletLexer();
        lexer.start(source);
        List<Token> tokens = new ArrayList<>();
        while (lexer.getTokenType() != null) {
            IElementType type = lexer.getTokenType();
            if (type != TokenType.WHITE_SPACE && type != FrogletTokenTypes.NEW_LINE &&
                type != FrogletTokenTypes.LINE_COMMENT && type != FrogletTokenTypes.BLOCK_COMMENT) {
                tokens.add(new Token(type, lexer.getTokenText(), lexer.getTokenStart(), lexer.getTokenEnd()));
            }
            lexer.advance();
        }
        return tokens;
    }

    private static boolean isIdentifier(IElementType type) {
        return type == FrogletTokenTypes.IDENTIFIER || type == FrogletTokenTypes.TYPE_NAME;
    }

    private static void error(AnnotationHolder holder, TextRange range, String message) {
        holder.newAnnotation(HighlightSeverity.ERROR, message).range(range).create();
    }

    private record Token(IElementType type, String text, int start, int end) {
        TextRange range() { return new TextRange(start, end); }
    }
}
