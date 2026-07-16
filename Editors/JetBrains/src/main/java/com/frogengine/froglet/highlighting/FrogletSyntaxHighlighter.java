package com.frogengine.froglet.highlighting;

import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.lexer.Lexer;
import com.intellij.openapi.editor.DefaultLanguageHighlighterColors;
import com.intellij.openapi.editor.HighlighterColors;
import com.intellij.openapi.editor.colors.TextAttributesKey;
import com.intellij.openapi.fileTypes.SyntaxHighlighterBase;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;

public final class FrogletSyntaxHighlighter extends SyntaxHighlighterBase {
    public static final TextAttributesKey KEYWORD = TextAttributesKey.createTextAttributesKey(
        "FROGLET_KEYWORD",
        DefaultLanguageHighlighterColors.KEYWORD
    );
    public static final TextAttributesKey BOOLEAN = TextAttributesKey.createTextAttributesKey(
        "FROGLET_BOOLEAN",
        DefaultLanguageHighlighterColors.CONSTANT
    );
    public static final TextAttributesKey NULL = TextAttributesKey.createTextAttributesKey(
        "FROGLET_NULL",
        DefaultLanguageHighlighterColors.CONSTANT
    );
    public static final TextAttributesKey TYPE = TextAttributesKey.createTextAttributesKey(
        "FROGLET_TYPE",
        DefaultLanguageHighlighterColors.CLASS_NAME
    );
    public static final TextAttributesKey NUMBER = TextAttributesKey.createTextAttributesKey(
        "FROGLET_NUMBER",
        DefaultLanguageHighlighterColors.NUMBER
    );
    public static final TextAttributesKey STRING = TextAttributesKey.createTextAttributesKey(
        "FROGLET_STRING",
        DefaultLanguageHighlighterColors.STRING
    );
    public static final TextAttributesKey LINE_COMMENT = TextAttributesKey.createTextAttributesKey(
        "FROGLET_LINE_COMMENT",
        DefaultLanguageHighlighterColors.LINE_COMMENT
    );
    public static final TextAttributesKey BLOCK_COMMENT = TextAttributesKey.createTextAttributesKey(
        "FROGLET_BLOCK_COMMENT",
        DefaultLanguageHighlighterColors.BLOCK_COMMENT
    );
    public static final TextAttributesKey OPERATOR = TextAttributesKey.createTextAttributesKey(
        "FROGLET_OPERATOR",
        DefaultLanguageHighlighterColors.OPERATION_SIGN
    );
    public static final TextAttributesKey BRACES = TextAttributesKey.createTextAttributesKey(
        "FROGLET_BRACES",
        DefaultLanguageHighlighterColors.BRACES
    );
    public static final TextAttributesKey PARENTHESES = TextAttributesKey.createTextAttributesKey(
        "FROGLET_PARENTHESES",
        DefaultLanguageHighlighterColors.PARENTHESES
    );
    public static final TextAttributesKey PUNCTUATION = TextAttributesKey.createTextAttributesKey(
        "FROGLET_PUNCTUATION",
        DefaultLanguageHighlighterColors.COMMA
    );
    public static final TextAttributesKey BAD_CHARACTER = TextAttributesKey.createTextAttributesKey(
        "FROGLET_BAD_CHARACTER",
        HighlighterColors.BAD_CHARACTER
    );

    private static final TextAttributesKey[] EMPTY = TextAttributesKey.EMPTY_ARRAY;
    private static final TextAttributesKey[] KEYWORD_KEYS = { KEYWORD };
    private static final TextAttributesKey[] BOOLEAN_KEYS = { BOOLEAN };
    private static final TextAttributesKey[] NULL_KEYS = { NULL };
    private static final TextAttributesKey[] TYPE_KEYS = { TYPE };
    private static final TextAttributesKey[] NUMBER_KEYS = { NUMBER };
    private static final TextAttributesKey[] STRING_KEYS = { STRING };
    private static final TextAttributesKey[] LINE_COMMENT_KEYS = { LINE_COMMENT };
    private static final TextAttributesKey[] BLOCK_COMMENT_KEYS = { BLOCK_COMMENT };
    private static final TextAttributesKey[] OPERATOR_KEYS = { OPERATOR };
    private static final TextAttributesKey[] BRACE_KEYS = { BRACES };
    private static final TextAttributesKey[] PARENTHESIS_KEYS = { PARENTHESES };
    private static final TextAttributesKey[] PUNCTUATION_KEYS = { PUNCTUATION };
    private static final TextAttributesKey[] BAD_CHARACTER_KEYS = { BAD_CHARACTER };

    @Override
    public @NotNull Lexer getHighlightingLexer() {
        return new FrogletLexer();
    }

    @Override
    public TextAttributesKey @NotNull [] getTokenHighlights(IElementType tokenType) {
        if (tokenType == FrogletTokenTypes.DECLARATION_KEYWORD || tokenType == FrogletTokenTypes.IMPORT_KEYWORD ||
            tokenType == FrogletTokenTypes.INCLUDE_KEYWORD || tokenType == FrogletTokenTypes.AS_KEYWORD ||
            tokenType == FrogletTokenTypes.USE_KEYWORD ||
            tokenType == FrogletTokenTypes.EXCLUDE_KEYWORD ||
            tokenType == FrogletTokenTypes.EXPORT_KEYWORD || tokenType == FrogletTokenTypes.CONTROL_KEYWORD ||
            tokenType == FrogletTokenTypes.INTERFACE_KEYWORD || tokenType == FrogletTokenTypes.FOR_KEYWORD ||
            tokenType == FrogletTokenTypes.IN_KEYWORD || tokenType == FrogletTokenTypes.BREAK_KEYWORD ||
            tokenType == FrogletTokenTypes.CONTINUE_KEYWORD) {
            return KEYWORD_KEYS;
        }
        if (tokenType == FrogletTokenTypes.CLASS_KEYWORD || tokenType == FrogletTokenTypes.THIS_KEYWORD ||
            tokenType == FrogletTokenTypes.INIT_KEYWORD || tokenType == FrogletTokenTypes.SUPER_KEYWORD) {
            return KEYWORD_KEYS;
        }
        if (tokenType == FrogletTokenTypes.LITERAL_KEYWORD) {
            return BOOLEAN_KEYS;
        }
        if (tokenType == FrogletTokenTypes.NULL_LITERAL) {
            return NULL_KEYS;
        }
        if (tokenType == FrogletTokenTypes.TYPE_NAME) {
            return TYPE_KEYS;
        }
        if (tokenType == FrogletTokenTypes.NUMBER) {
            return NUMBER_KEYS;
        }
        if (tokenType == FrogletTokenTypes.STRING) {
            return STRING_KEYS;
        }
        if (tokenType == FrogletTokenTypes.LINE_COMMENT) {
            return LINE_COMMENT_KEYS;
        }
        if (tokenType == FrogletTokenTypes.BLOCK_COMMENT) {
            return BLOCK_COMMENT_KEYS;
        }
        if (tokenType == FrogletTokenTypes.OPERATOR || tokenType == FrogletTokenTypes.DOT_DOT) {
            return OPERATOR_KEYS;
        }
        if (tokenType == FrogletTokenTypes.LEFT_BRACE || tokenType == FrogletTokenTypes.RIGHT_BRACE) {
            return BRACE_KEYS;
        }
        if (tokenType == FrogletTokenTypes.LEFT_PARENTHESIS || tokenType == FrogletTokenTypes.RIGHT_PARENTHESIS ||
            tokenType == FrogletTokenTypes.LEFT_BRACKET || tokenType == FrogletTokenTypes.RIGHT_BRACKET) {
            return PARENTHESIS_KEYS;
        }
        if (tokenType == FrogletTokenTypes.COMMA || tokenType == FrogletTokenTypes.DOT ||
            tokenType == FrogletTokenTypes.COLON ||
            tokenType == FrogletTokenTypes.SEMICOLON || tokenType == FrogletTokenTypes.QUESTION ||
            tokenType == FrogletTokenTypes.ANNOTATION_PREFIX) {
            return PUNCTUATION_KEYS;
        }
        if (tokenType == TokenType.BAD_CHARACTER) {
            return BAD_CHARACTER_KEYS;
        }
        return EMPTY;
    }
}
