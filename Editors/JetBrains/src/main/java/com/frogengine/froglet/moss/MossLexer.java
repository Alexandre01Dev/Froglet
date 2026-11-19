package com.frogengine.froglet.moss;

import com.intellij.lexer.LexerBase;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** A permissive lexical highlighter, not a MOSS or CSS parser. */
public final class MossLexer extends LexerBase {
    private static final Pattern TYPED_HEADER = Pattern.compile(
        "\\s*(?:(tokens|breakpoints)\\s*|(style)\\s+[A-Za-z_][\\w.-]*(?:\\s+(extends)\\s+[A-Za-z_][\\w.-]*)?\\s*)\\{");
    private CharSequence buffer = "";
    private int end;
    private int start;
    private int tokenEnd;
    private IElementType type;

    @Override public void start(@NotNull CharSequence text, int startOffset, int endOffset, int initialState) {
        buffer = text;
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
        if (start >= end) { type = null; return; }
        char c = at(start);
        tokenEnd = start + 1;
        if (Character.isWhitespace(c)) {
            while (tokenEnd < end && Character.isWhitespace(at(tokenEnd))) tokenEnd++;
            type = TokenType.WHITE_SPACE;
        } else if (c == '/' && at(start + 1) == '*') {
            tokenEnd++;
            while (tokenEnd < end && !(at(tokenEnd) == '*' && at(tokenEnd + 1) == '/')) tokenEnd++;
            if (tokenEnd < end) tokenEnd += 2;
            type = MossTokens.COMMENT;
        } else if (c == '/' && at(start + 1) == '/' &&
            (start == 0 || Character.isWhitespace(at(start - 1)))) {
            tokenEnd++;
            while (tokenEnd < end && at(tokenEnd) != '\n' && at(tokenEnd) != '\r') tokenEnd++;
            type = MossTokens.COMMENT;
        } else if (c == '"' || c == '\'') {
            while (tokenEnd < end && at(tokenEnd) != '\n' && at(tokenEnd) != '\r') {
                char next = at(tokenEnd++);
                if (next == '\\' && tokenEnd < end) tokenEnd++;
                else if (next == c) break;
            }
            type = MossTokens.STRING;
        } else if (Character.isDigit(c) || c == '.' && Character.isDigit(at(start + 1))) {
            while (Character.isDigit(at(tokenEnd)) || at(tokenEnd) == '.') tokenEnd++;
            while (Character.isLetter(at(tokenEnd)) || at(tokenEnd) == '%') tokenEnd++;
            type = MossTokens.NUMBER;
        } else if (c == '@' || c == '#' || c == '.' && isName(at(start + 1))) {
            while (isName(at(tokenEnd))) tokenEnd++;
            type = c == '@' ? MossTokens.AT_RULE : MossTokens.SELECTOR;
        } else if (isName(c)) {
            while (isName(at(tokenEnd)) || at(tokenEnd) == '.' && isName(at(tokenEnd + 1))) tokenEnd++;
            if (buffer.subSequence(start, tokenEnd).toString().equalsIgnoreCase("url") && at(tokenEnd) == '(') {
                // Keep unquoted protocol-relative URLs from looking like typed // comments.
                tokenEnd++;
                char quote = '\0';
                while (tokenEnd < end) {
                    char next = at(tokenEnd++);
                    if (next == '\\' && tokenEnd < end) tokenEnd++;
                    else if (quote != '\0' && next == quote) quote = '\0';
                    else if (quote == '\0' && (next == '\'' || next == '"')) quote = next;
                    else if (quote == '\0' && next == ')') break;
                }
                type = MossTokens.STRING;
            } else {
                type = isTypedKeyword() ? MossTokens.KEYWORD : MossTokens.IDENTIFIER;
            }
        } else {
            type = MossTokens.PUNCTUATION;
        }
    }

    private boolean isTypedKeyword() {
        String word = buffer.subSequence(start, tokenEnd).toString();
        if (!word.equals("tokens") && !word.equals("breakpoints") && !word.equals("style") &&
            !word.equals("extends")) return false;
        int lineStart = start;
        while (lineStart > 0 && at(lineStart - 1) != '\n' && at(lineStart - 1) != '\r') lineStart--;
        int lineEnd = tokenEnd;
        while (lineEnd < end && at(lineEnd) != '\n' && at(lineEnd) != '\r') lineEnd++;
        Matcher match = TYPED_HEADER.matcher(buffer.subSequence(lineStart, lineEnd));
        if (!match.lookingAt()) return false;
        for (int group = 1; group <= 3; group++) {
            if (match.start(group) == start - lineStart && match.end(group) == tokenEnd - lineStart) return true;
        }
        return false;
    }

    private char at(int index) { return index >= end ? '\0' : buffer.charAt(index); }
    private static boolean isName(char c) { return Character.isLetterOrDigit(c) || c == '_' || c == '-'; }
}
