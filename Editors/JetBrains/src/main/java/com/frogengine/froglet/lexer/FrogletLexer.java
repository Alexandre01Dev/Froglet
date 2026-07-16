package com.frogengine.froglet.lexer;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.lexer.LexerBase;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

public final class FrogletLexer extends LexerBase {
    private CharSequence buffer = "";
    private int bufferEnd;
    private int tokenStart;
    private int tokenEnd;
    private IElementType tokenType;

    @Override
    public void start(
        @NotNull CharSequence buffer,
        int startOffset,
        int endOffset,
        int initialState
    ) {
        this.buffer = buffer;
        bufferEnd = endOffset;
        tokenStart = startOffset;
        tokenEnd = startOffset;
        tokenType = null;
        advance();
    }

    @Override
    public int getState() {
        return 0;
    }

    @Override
    public @Nullable IElementType getTokenType() {
        return tokenType;
    }

    @Override
    public int getTokenStart() {
        return tokenStart;
    }

    @Override
    public int getTokenEnd() {
        return tokenEnd;
    }

    @Override
    public void advance() {
        tokenStart = tokenEnd;
        if (tokenStart >= bufferEnd) {
            tokenType = null;
            return;
        }

        char current = charAt(tokenStart);
        if (current == '\r' || current == '\n') {
            tokenEnd = tokenStart + (current == '\r' && charAt(tokenStart + 1) == '\n' ? 2 : 1);
            tokenType = FrogletTokenTypes.NEW_LINE;
            return;
        }

        if (current == ' ' || current == '\t' || current == '\f') {
            tokenEnd = tokenStart + 1;
            while (tokenEnd < bufferEnd) {
                char whitespace = charAt(tokenEnd);
                if (whitespace != ' ' && whitespace != '\t' && whitespace != '\f') {
                    break;
                }
                tokenEnd++;
            }
            tokenType = TokenType.WHITE_SPACE;
            return;
        }

        if (current == '/' && charAt(tokenStart + 1) == '/') {
            tokenEnd = tokenStart + 2;
            while (tokenEnd < bufferEnd && charAt(tokenEnd) != '\r' && charAt(tokenEnd) != '\n') {
                tokenEnd++;
            }
            tokenType = FrogletTokenTypes.LINE_COMMENT;
            return;
        }

        if (current == '/' && charAt(tokenStart + 1) == '*') {
            tokenEnd = tokenStart + 2;
            while (tokenEnd < bufferEnd && !(charAt(tokenEnd) == '*' && charAt(tokenEnd + 1) == '/')) {
                tokenEnd++;
            }
            if (tokenEnd < bufferEnd) {
                tokenEnd += 2;
            }
            tokenType = FrogletTokenTypes.BLOCK_COMMENT;
            return;
        }

        if (current == '"') {
            lexString();
            return;
        }

        if (Character.isDigit(current)) {
            lexNumber();
            return;
        }

        if (Character.isLetter(current) || current == '_') {
            lexIdentifier();
            return;
        }

        if (lexPunctuation(current)) {
            return;
        }

        tokenEnd = tokenStart + 1;
        tokenType = FrogletTokenTypes.BAD_CHARACTER;
    }

    @Override
    public @NotNull CharSequence getBufferSequence() {
        return buffer;
    }

    @Override
    public int getBufferEnd() {
        return bufferEnd;
    }

    private void lexString() {
        tokenEnd = tokenStart + 1;
        while (tokenEnd < bufferEnd && charAt(tokenEnd) != '\r' && charAt(tokenEnd) != '\n') {
            if (charAt(tokenEnd) == '\\') {
                tokenEnd++;
                if (tokenEnd < bufferEnd) {
                    tokenEnd++;
                }
                continue;
            }
            if (charAt(tokenEnd) == '"') {
                tokenEnd++;
                break;
            }
            tokenEnd++;
        }
        tokenType = FrogletTokenTypes.STRING;
    }

    private void lexNumber() {
        tokenEnd = tokenStart;
        boolean hasDecimalPoint = false;
        while (tokenEnd < bufferEnd) {
            char current = charAt(tokenEnd);
            if (Character.isDigit(current)) {
                tokenEnd++;
                continue;
            }
            if (!hasDecimalPoint && current == '.' && Character.isDigit(charAt(tokenEnd + 1))) {
                hasDecimalPoint = true;
                tokenEnd++;
                continue;
            }
            break;
        }
        tokenType = FrogletTokenTypes.NUMBER;
    }

    private void lexIdentifier() {
        tokenEnd = tokenStart + 1;
        while (tokenEnd < bufferEnd) {
            char current = charAt(tokenEnd);
            if (!Character.isLetterOrDigit(current) && current != '_') {
                break;
            }
            tokenEnd++;
        }

        String text = buffer.subSequence(tokenStart, tokenEnd).toString();
        if (text.equals("import")) {
            tokenType = FrogletTokenTypes.IMPORT_KEYWORD;
        } else if (text.equals("include")) {
            tokenType = FrogletTokenTypes.INCLUDE_KEYWORD;
        } else if (text.equals("as")) {
            tokenType = FrogletTokenTypes.AS_KEYWORD;
        } else if (text.equals("use")) {
            tokenType = FrogletTokenTypes.USE_KEYWORD;
        } else if (text.equals("exclude")) {
            tokenType = FrogletTokenTypes.EXCLUDE_KEYWORD;
        } else if (text.equals("export")) {
            tokenType = FrogletTokenTypes.EXPORT_KEYWORD;
        } else if (text.equals("class")) {
            tokenType = FrogletTokenTypes.CLASS_KEYWORD;
        } else if (text.equals("this")) {
            tokenType = FrogletTokenTypes.THIS_KEYWORD;
        } else if (text.equals("init")) {
            tokenType = FrogletTokenTypes.INIT_KEYWORD;
        } else if (text.equals("module") || text.equals("native") || text.equals("type") ||
            text.equals("property")) {
            tokenType = FrogletTokenTypes.INTERFACE_KEYWORD;
        } else if (text.equals("for")) {
            tokenType = FrogletTokenTypes.FOR_KEYWORD;
        } else if (text.equals("in")) {
            tokenType = FrogletTokenTypes.IN_KEYWORD;
        } else if (text.equals("break")) {
            tokenType = FrogletTokenTypes.BREAK_KEYWORD;
        } else if (text.equals("continue")) {
            tokenType = FrogletTokenTypes.CONTINUE_KEYWORD;
        } else if (text.equals("ref")) {
            tokenType = FrogletTokenTypes.REF_KEYWORD;
        } else if (text.equals("super")) {
            tokenType = FrogletTokenTypes.SUPER_KEYWORD;
        } else if (FrogletGeneratedSyntax.DECLARATION_KEYWORDS.contains(text)) {
            tokenType = FrogletTokenTypes.DECLARATION_KEYWORD;
        } else if (FrogletGeneratedSyntax.CONTROL_KEYWORDS.contains(text)) {
            tokenType = FrogletTokenTypes.CONTROL_KEYWORD;
        } else if (FrogletGeneratedSyntax.LITERAL_KEYWORDS.contains(text)) {
            tokenType = text.equals("null")
                ? FrogletTokenTypes.NULL_LITERAL
                : FrogletTokenTypes.LITERAL_KEYWORD;
        } else if (FrogletGeneratedSyntax.TYPE_NAMES.contains(text) || text.equals("List") || text.equals("Map")) {
            tokenType = FrogletTokenTypes.TYPE_NAME;
        } else {
            tokenType = FrogletTokenTypes.IDENTIFIER;
        }
    }

    private boolean lexPunctuation(char current) {
        if (current == '.' && charAt(tokenStart + 1) == '.') {
            tokenEnd = tokenStart + 2;
            tokenType = FrogletTokenTypes.DOT_DOT;
            return true;
        }
        for (String operator : FrogletGeneratedSyntax.OPERATORS) {
            if (startsWith(operator)) {
                tokenEnd = tokenStart + operator.length();
                tokenType = FrogletTokenTypes.OPERATOR;
                return true;
            }
        }
        IElementType punctuationType = switch (current) {
            case '{' -> FrogletTokenTypes.LEFT_BRACE;
            case '}' -> FrogletTokenTypes.RIGHT_BRACE;
            case '(' -> FrogletTokenTypes.LEFT_PARENTHESIS;
            case ')' -> FrogletTokenTypes.RIGHT_PARENTHESIS;
            case '[' -> FrogletTokenTypes.LEFT_BRACKET;
            case ']' -> FrogletTokenTypes.RIGHT_BRACKET;
            case ',' -> FrogletTokenTypes.COMMA;
            case '.' -> FrogletTokenTypes.DOT;
            case ':' -> FrogletTokenTypes.COLON;
            case '?' -> FrogletTokenTypes.QUESTION;
            case ';' -> FrogletTokenTypes.SEMICOLON;
            case '@' -> FrogletTokenTypes.ANNOTATION_PREFIX;
            default -> null;
        };
        if (punctuationType != null) {
            tokenEnd = tokenStart + 1;
            tokenType = punctuationType;
            return true;
        }

        return false;
    }

    private boolean startsWith(String text) {
        if (tokenStart + text.length() > bufferEnd) {
            return false;
        }
        for (int index = 0; index < text.length(); index++) {
            if (charAt(tokenStart + index) != text.charAt(index)) {
                return false;
            }
        }
        return true;
    }

    private char charAt(int index) {
        return index >= bufferEnd ? '\0' : buffer.charAt(index);
    }
}
