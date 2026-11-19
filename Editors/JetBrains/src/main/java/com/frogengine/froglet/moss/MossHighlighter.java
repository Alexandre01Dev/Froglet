package com.frogengine.froglet.moss;

import com.intellij.lexer.Lexer;
import com.intellij.openapi.editor.DefaultLanguageHighlighterColors;
import com.intellij.openapi.editor.colors.TextAttributesKey;
import com.intellij.openapi.fileTypes.SyntaxHighlighterBase;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;

public final class MossHighlighter extends SyntaxHighlighterBase {
    private static final TextAttributesKey KEYWORD = key("KEYWORD", DefaultLanguageHighlighterColors.KEYWORD);
    private static final TextAttributesKey SELECTOR = key("SELECTOR", DefaultLanguageHighlighterColors.METADATA);
    private static final TextAttributesKey NUMBER = key("NUMBER", DefaultLanguageHighlighterColors.NUMBER);
    private static final TextAttributesKey STRING = key("STRING", DefaultLanguageHighlighterColors.STRING);
    private static final TextAttributesKey COMMENT = key("COMMENT", DefaultLanguageHighlighterColors.BLOCK_COMMENT);

    private static TextAttributesKey key(String name, TextAttributesKey fallback) {
        return TextAttributesKey.createTextAttributesKey("MOSS_" + name, fallback);
    }

    @Override public @NotNull Lexer getHighlightingLexer() { return new MossLexer(); }
    @Override public TextAttributesKey @NotNull [] getTokenHighlights(IElementType type) {
        if (type == MossTokens.KEYWORD || type == MossTokens.AT_RULE) return pack(KEYWORD);
        if (type == MossTokens.SELECTOR) return pack(SELECTOR);
        if (type == MossTokens.NUMBER) return pack(NUMBER);
        if (type == MossTokens.STRING) return pack(STRING);
        if (type == MossTokens.COMMENT) return pack(COMMENT);
        return TextAttributesKey.EMPTY_ARRAY;
    }
}
