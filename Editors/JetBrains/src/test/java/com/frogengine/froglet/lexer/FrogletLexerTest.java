package com.frogengine.froglet.lexer;

import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.lexer.Lexer;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import org.junit.Test;

import java.util.ArrayList;
import java.util.List;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

public final class FrogletLexerTest {
    @Test
    public void lexesImplementedSyntax() {
        List<IElementType> tokens = tokenTypes(
            "var score: Float = 1.5; var missing: Null = null; " +
                "if (score <= 2 && true) { print(\"ok\"); }"
        );

        assertTrue(tokens.contains(FrogletTokenTypes.DECLARATION_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.CONTROL_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.LITERAL_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.NULL_LITERAL));
        assertTrue(tokens.contains(FrogletTokenTypes.TYPE_NAME));
        assertTrue(tokens.contains(FrogletTokenTypes.COLON));
        assertTrue(tokens.contains(FrogletTokenTypes.NUMBER));
        assertTrue(tokens.contains(FrogletTokenTypes.STRING));
        assertTrue(tokens.contains(FrogletTokenTypes.OPERATOR));
        assertFalse(tokens.contains(TokenType.BAD_CHARACTER));
    }

    @Test
    public void keepsCommentsAndNewLinesDistinct() {
        List<IElementType> tokens = tokenTypes("// first\n/* second */\nprint();");

        assertEquals(2, tokens.stream().filter(type -> type == FrogletTokenTypes.NEW_LINE).count());
        assertTrue(tokens.contains(FrogletTokenTypes.LINE_COMMENT));
        assertTrue(tokens.contains(FrogletTokenTypes.BLOCK_COMMENT));
    }

    @Test
    public void lexesModuleKeywordsAndKeepsDesignOnlyWordsAsIdentifiers() {
        Lexer lexer = new FrogletLexer();
        lexer.start("for import export value ? 1");
        List<String> identifiers = new ArrayList<>();
        int badCharacters = 0;
        int importKeywords = 0;
        int exportKeywords = 0;
        while (lexer.getTokenType() != null) {
            if (lexer.getTokenType() == FrogletTokenTypes.IDENTIFIER) {
                identifiers.add(lexer.getTokenText());
            } else if (lexer.getTokenType() == FrogletTokenTypes.IMPORT_KEYWORD) {
                importKeywords++;
            } else if (lexer.getTokenType() == FrogletTokenTypes.EXPORT_KEYWORD) {
                exportKeywords++;
            } else if (lexer.getTokenType() == TokenType.BAD_CHARACTER) {
                badCharacters++;
            }
            lexer.advance();
        }

        assertTrue(identifiers.contains("for"));
        assertTrue(identifiers.contains("value"));
        assertEquals(1, importKeywords);
        assertEquals(1, exportKeywords);
        assertEquals(1, badCharacters);
    }

    @Test
    public void lexesGroupedImportsAndClassContextKeywords() {
        List<IElementType> tokens = tokenTypes("""
            import game.math.{isOdd, isEven};
            import core.*;
            class Counter { var value: Int = 0; fun read(): Int { return this.value; } }
            """);

        assertTrue(tokens.contains(FrogletTokenTypes.IMPORT_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.CLASS_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.THIS_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.LEFT_BRACE));
        assertTrue(tokens.contains(FrogletTokenTypes.COMMA));
        assertTrue(tokens.contains(FrogletTokenTypes.OPERATOR));
        assertFalse(tokens.contains(TokenType.BAD_CHARACTER));
    }

    private static List<IElementType> tokenTypes(String source) {
        Lexer lexer = new FrogletLexer();
        lexer.start(source);
        List<IElementType> tokens = new ArrayList<>();
        while (lexer.getTokenType() != null) {
            if (lexer.getTokenType() != TokenType.WHITE_SPACE) {
                tokens.add(lexer.getTokenType());
            }
            lexer.advance();
        }
        return tokens;
    }
}
