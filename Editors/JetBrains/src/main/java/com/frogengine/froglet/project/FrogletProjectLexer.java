package com.frogengine.froglet.project;

import com.intellij.lexer.LexerBase;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

public final class FrogletProjectLexer extends LexerBase {
    private CharSequence buffer = "";
    private int end;
    private int start;
    private int tokenEnd;
    private IElementType type;

    @Override public void start(@NotNull CharSequence value, int startOffset, int endOffset, int initialState) {
        buffer = value;
        end = endOffset;
        tokenEnd = startOffset;
        advance();
    }
    @Override public int getState() { return 0; }
    @Override public @Nullable IElementType getTokenType() { return type; }
    @Override public int getTokenStart() { return start; }
    @Override public int getTokenEnd() { return tokenEnd; }
    @Override public @NotNull CharSequence getBufferSequence() { return buffer; }
    @Override public int getBufferEnd() { return end; }

    @Override public void advance() {
        start = tokenEnd;
        if (start >= end) {
            type = null;
            return;
        }
        char current = buffer.charAt(start);
        if (Character.isWhitespace(current)) {
            tokenEnd++;
            while (tokenEnd < end && Character.isWhitespace(buffer.charAt(tokenEnd))) tokenEnd++;
            type = TokenType.WHITE_SPACE;
        } else if (current == '#') {
            tokenEnd++;
            while (tokenEnd < end && buffer.charAt(tokenEnd) != '\n' && buffer.charAt(tokenEnd) != '\r') tokenEnd++;
            type = FrogletProjectTokenTypes.COMMENT;
        } else if (Character.isLetter(current) || current == '_') {
            tokenEnd++;
            while (tokenEnd < end && (Character.isLetterOrDigit(buffer.charAt(tokenEnd)) ||
                buffer.charAt(tokenEnd) == '_')) tokenEnd++;
            String word = buffer.subSequence(start, tokenEnd).toString();
            type = switch (word) {
                case "include" -> FrogletProjectTokenTypes.INCLUDE;
                case "feature" -> FrogletProjectTokenTypes.FEATURE;
                case "startup" -> FrogletProjectTokenTypes.STARTUP;
                case "root" -> FrogletProjectTokenTypes.ROOT;
                case "function" -> FrogletProjectTokenTypes.FUNCTION;
                case "event" -> FrogletProjectTokenTypes.EVENT;
                case "as" -> FrogletProjectTokenTypes.AS;
                case "declarative", "runtime", "compiler", "native" -> FrogletProjectTokenTypes.PERMISSION;
                default -> FrogletProjectTokenTypes.IDENTIFIER;
            };
        } else {
            tokenEnd++;
            type = current == '.' ? FrogletProjectTokenTypes.DOT : current == '/'
                ? FrogletProjectTokenTypes.PATH_SEPARATOR : current == ';'
                    ? FrogletProjectTokenTypes.SEMICOLON : TokenType.BAD_CHARACTER;
        }
    }
}
