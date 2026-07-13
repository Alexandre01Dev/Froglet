package com.frogengine.froglet.project;

import com.frogengine.froglet.highlighting.FrogletSyntaxHighlighter;
import com.intellij.lexer.Lexer;
import com.intellij.openapi.editor.colors.TextAttributesKey;
import com.intellij.openapi.fileTypes.SyntaxHighlighterBase;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;

public final class FrogletProjectSyntaxHighlighter extends SyntaxHighlighterBase {
    @Override public @NotNull Lexer getHighlightingLexer() { return new FrogletProjectLexer(); }
    @Override public TextAttributesKey @NotNull [] getTokenHighlights(IElementType type) {
        if (type == FrogletProjectTokenTypes.INCLUDE) return pack(FrogletSyntaxHighlighter.KEYWORD);
        if (type == FrogletProjectTokenTypes.COMMENT) return pack(FrogletSyntaxHighlighter.LINE_COMMENT);
        if (type == FrogletProjectTokenTypes.DOT || type == FrogletProjectTokenTypes.SEMICOLON) {
            return pack(FrogletSyntaxHighlighter.PUNCTUATION);
        }
        if (type == TokenType.BAD_CHARACTER) return pack(FrogletSyntaxHighlighter.BAD_CHARACTER);
        return TextAttributesKey.EMPTY_ARRAY;
    }
}
