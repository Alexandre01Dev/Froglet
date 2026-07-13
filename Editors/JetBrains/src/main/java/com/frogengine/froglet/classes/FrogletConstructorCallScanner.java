package com.frogengine.froglet.classes;

import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;

import java.util.ArrayList;
import java.util.List;

final class FrogletConstructorCallScanner {
    private FrogletConstructorCallScanner() {
    }

    static @NotNull List<Call> findCalls(@NotNull CharSequence source, @NotNull String className) {
        List<Token> tokens = lex(source);
        List<Call> calls = new ArrayList<>();
        for (int index = 0; index + 1 < tokens.size(); index++) {
            Token name = tokens.get(index);
            if (!name.text().equals(className) || tokens.get(index + 1).type() !=
                FrogletTokenTypes.LEFT_PARENTHESIS) {
                continue;
            }
            if (index > 0 && (tokens.get(index - 1).type() == FrogletTokenTypes.DOT ||
                tokens.get(index - 1).text().equals("fun"))) {
                continue;
            }
            int openIndex = index + 1;
            int depth = 1;
            int argumentStart = openIndex + 1;
            List<Argument> arguments = new ArrayList<>();
            for (int cursor = openIndex + 1; cursor < tokens.size(); cursor++) {
                Token token = tokens.get(cursor);
                if (token.type() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                    depth++;
                } else if (token.type() == FrogletTokenTypes.RIGHT_PARENTHESIS) {
                    depth--;
                    if (depth == 0) {
                        addArgument(source, tokens, argumentStart, cursor, arguments);
                        calls.add(new Call(
                            className,
                            List.copyOf(arguments),
                            new TextRange(name.start(), token.end())
                        ));
                        break;
                    }
                } else if (token.type() == FrogletTokenTypes.COMMA && depth == 1) {
                    addArgument(source, tokens, argumentStart, cursor, arguments);
                    argumentStart = cursor + 1;
                }
            }
        }
        return List.copyOf(calls);
    }

    private static void addArgument(
        CharSequence source,
        List<Token> tokens,
        int startIndex,
        int endIndex,
        List<Argument> arguments
    ) {
        if (startIndex >= endIndex) {
            return;
        }
        Token first = tokens.get(startIndex);
        Token last = tokens.get(endIndex - 1);
        TextRange range = new TextRange(first.start(), last.end());
        arguments.add(new Argument(source.subSequence(range.getStartOffset(), range.getEndOffset()).toString(), range));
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

    record Call(String className, List<Argument> arguments, TextRange range) {
    }

    record Argument(String text, TextRange range) {
    }

    private record Token(IElementType type, String text, int start, int end) {
    }
}
