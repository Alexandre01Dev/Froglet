package com.frogengine.froglet.psi;

import com.frogengine.froglet.lexer.FrogletLexer;
import com.intellij.extapi.psi.ASTWrapperPsiElement;
import com.intellij.lang.ASTNode;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.TokenType;
import org.jetbrains.annotations.NotNull;

import java.util.ArrayList;
import java.util.List;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class FrogletConstructorDeclaration extends ASTWrapperPsiElement {
    private static final Pattern PARAMETER = Pattern.compile(
        "([\\p{L}_][\\p{L}\\p{Nd}_]*)(?:\\s*:\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*))?"
    );

    public FrogletConstructorDeclaration(@NotNull ASTNode node) {
        super(node);
    }

    public @NotNull List<Parameter> getParameters() {
        return parseParameters(getText());
    }

    public @NotNull String getSignature(@NotNull String className) {
        return formatSignature(className, getParameters());
    }

    public @NotNull List<TextRange> getExplicitReturnValueRanges() {
        return explicitReturnValueRanges(getText());
    }

    static @NotNull String formatSignature(@NotNull String className, @NotNull List<Parameter> parameters) {
        return className + "(" + String.join(", ", parameters.stream()
            .map(parameter -> parameter.name() + ": " + parameter.typeName())
            .toList()) + "): " + className;
    }

    static @NotNull List<Parameter> parseParameters(@NotNull CharSequence declaration) {
        int open = declaration.toString().indexOf('(');
        int close = open < 0 ? -1 : declaration.toString().indexOf(')', open + 1);
        if (open < 0 || close < 0) {
            return List.of();
        }
        List<Parameter> parameters = new ArrayList<>();
        for (String parameterText : declaration.subSequence(open + 1, close).toString().split(",")) {
            Matcher matcher = PARAMETER.matcher(parameterText.trim());
            if (matcher.matches()) {
                parameters.add(new Parameter(
                    matcher.group(1),
                    matcher.group(2) == null ? "Any" : matcher.group(2)
                ));
            }
        }
        return List.copyOf(parameters);
    }

    static @NotNull List<TextRange> explicitReturnValueRanges(@NotNull CharSequence declaration) {
        FrogletLexer lexer = new FrogletLexer();
        lexer.start(declaration);
        List<Token> tokens = new ArrayList<>();
        while (lexer.getTokenType() != null) {
            if (lexer.getTokenType() != TokenType.WHITE_SPACE &&
                lexer.getTokenType() != FrogletTokenTypes.LINE_COMMENT &&
                lexer.getTokenType() != FrogletTokenTypes.BLOCK_COMMENT) {
                tokens.add(new Token(
                    lexer.getTokenType(),
                    lexer.getTokenText(),
                    lexer.getTokenStart(),
                    lexer.getTokenEnd()
                ));
            }
            lexer.advance();
        }
        List<TextRange> ranges = new ArrayList<>();
        for (int index = 0; index + 1 < tokens.size(); index++) {
            if (!tokens.get(index).text().equals("return")) {
                continue;
            }
            Token next = tokens.get(index + 1);
            if (next.type() != FrogletTokenTypes.NEW_LINE && next.type() != FrogletTokenTypes.SEMICOLON &&
                next.type() != FrogletTokenTypes.RIGHT_BRACE) {
                ranges.add(new TextRange(next.start(), next.end()));
            }
        }
        return List.copyOf(ranges);
    }

    public record Parameter(String name, String typeName) {
    }

    private record Token(com.intellij.psi.tree.IElementType type, String text, int start, int end) {
    }
}
