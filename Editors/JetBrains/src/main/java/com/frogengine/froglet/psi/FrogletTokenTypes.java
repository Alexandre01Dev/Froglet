package com.frogengine.froglet.psi;

import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import com.intellij.psi.tree.TokenSet;

public final class FrogletTokenTypes {
    public static final IElementType IDENTIFIER = new FrogletTokenType("IDENTIFIER");
    public static final IElementType DECLARATION_KEYWORD = new FrogletTokenType("DECLARATION_KEYWORD");
    public static final IElementType IMPORT_KEYWORD = new FrogletTokenType("IMPORT_KEYWORD");
    public static final IElementType INCLUDE_KEYWORD = new FrogletTokenType("INCLUDE_KEYWORD");
    /** Reserved modifier used by source/native include aliases. */
    public static final IElementType AS_KEYWORD = new FrogletTokenType("AS_KEYWORD");
    public static final IElementType USE_KEYWORD = new FrogletTokenType("USE_KEYWORD");
    public static final IElementType EXCLUDE_KEYWORD = new FrogletTokenType("EXCLUDE_KEYWORD");
    public static final IElementType EXPORT_KEYWORD = new FrogletTokenType("EXPORT_KEYWORD");
    public static final IElementType CLASS_KEYWORD = new FrogletTokenType("CLASS_KEYWORD");
    public static final IElementType THIS_KEYWORD = new FrogletTokenType("THIS_KEYWORD");
    public static final IElementType INIT_KEYWORD = new FrogletTokenType("INIT_KEYWORD");
    public static final IElementType INTERFACE_KEYWORD = new FrogletTokenType("INTERFACE_KEYWORD");
    public static final IElementType FOR_KEYWORD = new FrogletTokenType("FOR_KEYWORD");
    public static final IElementType IN_KEYWORD = new FrogletTokenType("IN_KEYWORD");
    public static final IElementType BREAK_KEYWORD = new FrogletTokenType("BREAK_KEYWORD");
    public static final IElementType CONTINUE_KEYWORD = new FrogletTokenType("CONTINUE_KEYWORD");
    public static final IElementType REF_KEYWORD = new FrogletTokenType("REF_KEYWORD");
    public static final IElementType SUPER_KEYWORD = new FrogletTokenType("SUPER_KEYWORD");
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
    public static final IElementType LEFT_BRACKET = new FrogletTokenType("LEFT_BRACKET");
    public static final IElementType RIGHT_BRACKET = new FrogletTokenType("RIGHT_BRACKET");
    public static final IElementType COMMA = new FrogletTokenType("COMMA");
    public static final IElementType DOT = new FrogletTokenType("DOT");
    public static final IElementType DOT_DOT = new FrogletTokenType("DOT_DOT");
    public static final IElementType COLON = new FrogletTokenType("COLON");
    public static final IElementType QUESTION = new FrogletTokenType("QUESTION");
    public static final IElementType SEMICOLON = new FrogletTokenType("SEMICOLON");
    public static final IElementType ANNOTATION_PREFIX = new FrogletTokenType("ANNOTATION_PREFIX");
    public static final IElementType BAD_CHARACTER = TokenType.BAD_CHARACTER;

    public static final TokenSet COMMENTS = TokenSet.create(LINE_COMMENT, BLOCK_COMMENT);
    public static final TokenSet STRINGS = TokenSet.create(STRING);
    public static final TokenSet WHITESPACE = TokenSet.create(TokenType.WHITE_SPACE);
    public static final TokenSet KEYWORDS = TokenSet.create(
        DECLARATION_KEYWORD,
        IMPORT_KEYWORD,
        INCLUDE_KEYWORD,
        AS_KEYWORD,
        USE_KEYWORD,
        EXCLUDE_KEYWORD,
        EXPORT_KEYWORD,
        CLASS_KEYWORD,
        THIS_KEYWORD,
        INIT_KEYWORD,
        INTERFACE_KEYWORD,
        FOR_KEYWORD,
        IN_KEYWORD,
        BREAK_KEYWORD,
        CONTINUE_KEYWORD,
        REF_KEYWORD,
        SUPER_KEYWORD,
        CONTROL_KEYWORD,
        LITERAL_KEYWORD,
        NULL_LITERAL
    );

    private FrogletTokenTypes() {
    }
}
