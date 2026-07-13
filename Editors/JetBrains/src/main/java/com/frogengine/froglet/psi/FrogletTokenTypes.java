package com.frogengine.froglet.psi;

import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import com.intellij.psi.tree.TokenSet;

public final class FrogletTokenTypes {
    public static final IElementType IDENTIFIER = new FrogletTokenType("IDENTIFIER");
    public static final IElementType DECLARATION_KEYWORD = new FrogletTokenType("DECLARATION_KEYWORD");
    public static final IElementType IMPORT_KEYWORD = new FrogletTokenType("IMPORT_KEYWORD");
    public static final IElementType EXPORT_KEYWORD = new FrogletTokenType("EXPORT_KEYWORD");
    public static final IElementType CLASS_KEYWORD = new FrogletTokenType("CLASS_KEYWORD");
    public static final IElementType THIS_KEYWORD = new FrogletTokenType("THIS_KEYWORD");
    public static final IElementType CONTROL_KEYWORD = new FrogletTokenType("CONTROL_KEYWORD");
    public static final IElementType LITERAL_KEYWORD = new FrogletTokenType("LITERAL_KEYWORD");
    public static final IElementType NULL_LITERAL = new FrogletTokenType("NULL_LITERAL");
    public static final IElementType TYPE_NAME = new FrogletTokenType("TYPE_NAME");
    public static final IElementType NUMBER = new FrogletTokenType("NUMBER");
    public static final IElementType STRING = new FrogletTokenType("STRING");
    public static final IElementType LINE_COMMENT = new FrogletTokenType("LINE_COMMENT");
    public static final IElementType BLOCK_COMMENT = new FrogletTokenType("BLOCK_COMMENT");
    public static final IElementType NEW_LINE = new FrogletTokenType("NEW_LINE");
    public static final IElementType OPERATOR = new FrogletTokenType("OPERATOR");
    public static final IElementType LEFT_BRACE = new FrogletTokenType("LEFT_BRACE");
    public static final IElementType RIGHT_BRACE = new FrogletTokenType("RIGHT_BRACE");
    public static final IElementType LEFT_PARENTHESIS = new FrogletTokenType("LEFT_PARENTHESIS");
    public static final IElementType RIGHT_PARENTHESIS = new FrogletTokenType("RIGHT_PARENTHESIS");
    public static final IElementType COMMA = new FrogletTokenType("COMMA");
    public static final IElementType DOT = new FrogletTokenType("DOT");
    public static final IElementType COLON = new FrogletTokenType("COLON");
    public static final IElementType SEMICOLON = new FrogletTokenType("SEMICOLON");
    public static final IElementType BAD_CHARACTER = TokenType.BAD_CHARACTER;

    public static final TokenSet COMMENTS = TokenSet.create(LINE_COMMENT, BLOCK_COMMENT);
    public static final TokenSet STRINGS = TokenSet.create(STRING);
    public static final TokenSet WHITESPACE = TokenSet.create(TokenType.WHITE_SPACE);
    public static final TokenSet KEYWORDS = TokenSet.create(
        DECLARATION_KEYWORD,
        IMPORT_KEYWORD,
        EXPORT_KEYWORD,
        CLASS_KEYWORD,
        THIS_KEYWORD,
        CONTROL_KEYWORD,
        LITERAL_KEYWORD,
        NULL_LITERAL
    );

    private FrogletTokenTypes() {
    }
}
