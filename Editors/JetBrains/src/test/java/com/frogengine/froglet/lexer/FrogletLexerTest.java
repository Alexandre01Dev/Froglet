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
    public void lexesEventAndEmitAsImplementedKeywords() {
        List<IElementType> tokens = tokenTypes("event scored(points: Int); on scored(points) { emit scored(points); }");
        assertTrue(tokens.contains(FrogletTokenTypes.DECLARATION_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.CONTROL_KEYWORD));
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
    public void lexesModuleAndCollectionIterationKeywords() {
        Lexer lexer = new FrogletLexer();
        lexer.start("for (value in values) { import export value; } ? 1");
        List<String> identifiers = new ArrayList<>();
        int badCharacters = 0;
        int importKeywords = 0;
        int exportKeywords = 0;
        int forKeywords = 0;
        int inKeywords = 0;
        int nullableSuffixes = 0;
        while (lexer.getTokenType() != null) {
            if (lexer.getTokenType() == FrogletTokenTypes.IDENTIFIER) {
                identifiers.add(lexer.getTokenText());
            } else if (lexer.getTokenType() == FrogletTokenTypes.IMPORT_KEYWORD) {
                importKeywords++;
            } else if (lexer.getTokenType() == FrogletTokenTypes.EXPORT_KEYWORD) {
                exportKeywords++;
            } else if (lexer.getTokenType() == FrogletTokenTypes.FOR_KEYWORD) {
                forKeywords++;
            } else if (lexer.getTokenType() == FrogletTokenTypes.IN_KEYWORD) {
                inKeywords++;
            } else if (lexer.getTokenType() == FrogletTokenTypes.QUESTION) {
                nullableSuffixes++;
            } else if (lexer.getTokenType() == TokenType.BAD_CHARACTER) {
                badCharacters++;
            }
            lexer.advance();
        }

        assertTrue(identifiers.contains("value"));
        assertTrue(identifiers.contains("values"));
        assertEquals(1, importKeywords);
        assertEquals(1, exportKeywords);
        assertEquals(1, forKeywords);
        assertEquals(1, inKeywords);
        assertEquals(1, nullableSuffixes);
        assertEquals(0, badCharacters);
    }

    @Test
    public void lexesNullableGenericTypeSuffixes() {
        List<IElementType> tokens = tokenTypes("List<Int?>? values; Int? count;");
        assertEquals(3, tokens.stream().filter(type -> type == FrogletTokenTypes.QUESTION).count());
        assertFalse(tokens.contains(TokenType.BAD_CHARACTER));
    }

    @Test
    public void lexesNullCoalescingOperatorsAsSingleOperators() {
        Lexer lexer = new FrogletLexer();
        lexer.start("optional ?? fallback; optional ??= fallback;");
        List<String> operators = new ArrayList<>();
        while (lexer.getTokenType() != null) {
            if (lexer.getTokenType() == FrogletTokenTypes.OPERATOR) operators.add(lexer.getTokenText());
            lexer.advance();
        }

        assertEquals(List.of("??", "??="), operators);
    }

    @Test
    public void lexesGroupedImportsAndClassContextKeywords() {
        List<IElementType> tokens = tokenTypes("""
            import game.math.{isOdd, isEven};
            import core.*;
            class Counter {
                readonly label: String = "counter";
                private var secret: Int = 1;
                var value: Int = 0;
                init(start: Int) { this.value = start; }
                fun read(): Int { return this.value; }
            }
            """);

        assertTrue(tokens.contains(FrogletTokenTypes.IMPORT_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.CLASS_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.THIS_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.INIT_KEYWORD));
        assertTrue(tokens.stream().filter(type -> type == FrogletTokenTypes.DECLARATION_KEYWORD).count() >= 4);
        assertTrue(tokens.contains(FrogletTokenTypes.LEFT_BRACE));
        assertTrue(tokens.contains(FrogletTokenTypes.COMMA));
        assertTrue(tokens.contains(FrogletTokenTypes.OPERATOR));
        assertFalse(tokens.contains(TokenType.BAD_CHARACTER));
    }

    @Test
    public void lexesCollectionsAndInterfaceDeclarations() {
        List<IElementType> tokens = tokenTypes("""
            module std;
            native fun print(values: Any): Void;
            native type List { native property length: Int; }
            List values = [1, 2];
            Map scores = {frog: 1};
            values[0] = scores["frog"];
            """);

        assertTrue(tokens.contains(FrogletTokenTypes.INTERFACE_KEYWORD));
        assertTrue(tokens.contains(FrogletTokenTypes.LEFT_BRACKET));
        assertTrue(tokens.contains(FrogletTokenTypes.RIGHT_BRACKET));
        assertTrue(tokens.contains(FrogletTokenTypes.TYPE_NAME));
        assertFalse(tokens.contains(TokenType.BAD_CHARACTER));
    }

    @Test
    public void lexesRangesWithoutReservingContextualStep() {
        Lexer lexer = new FrogletLexer();
        lexer.start("for (i in 5..0 step -2) { } on game.fixedUpdate(step) { print(step); }");
        int dotDotTokens = 0;
        int ordinaryStepIdentifiers = 0;
        while (lexer.getTokenType() != null) {
            if (lexer.getTokenType() == FrogletTokenTypes.DOT_DOT) dotDotTokens++;
            if (lexer.getTokenType() == FrogletTokenTypes.IDENTIFIER && lexer.getTokenText().equals("step")) {
                ordinaryStepIdentifiers++;
            }
            lexer.advance();
        }

        assertEquals(1, dotDotTokens);
        assertEquals(3, ordinaryStepIdentifiers);
    }

    @Test
    public void lexesImplementedLoopControlKeywords() {
        List<IElementType> tokens = tokenTypes("while (ready) { if (skip) { continue; } break; }");

        assertEquals(1, tokens.stream().filter(type -> type == FrogletTokenTypes.BREAK_KEYWORD).count());
        assertEquals(1, tokens.stream().filter(type -> type == FrogletTokenTypes.CONTINUE_KEYWORD).count());
        assertFalse(tokens.contains(TokenType.BAD_CHARACTER));
    }

    @Test
    public void lexesSourceExclusionsAsDedicatedKeywords() {
        List<IElementType> tokens = tokenTypes("exclude core;");

        assertEquals(1, tokens.stream().filter(type -> type == FrogletTokenTypes.EXCLUDE_KEYWORD).count());
        assertFalse(tokens.contains(TokenType.BAD_CHARACTER));
    }

    @Test
    public void lexesExtensionIncludeUseAndAnnotationPrefix() {
        List<IElementType> tokens = tokenTypes("include core.window as window; use vendor.feature; @Replicated");

        assertEquals(1, tokens.stream().filter(type -> type == FrogletTokenTypes.INCLUDE_KEYWORD).count());
        assertEquals(1, tokens.stream().filter(type -> type == FrogletTokenTypes.USE_KEYWORD).count());
        assertEquals(1, tokens.stream().filter(type -> type == FrogletTokenTypes.ANNOTATION_PREFIX).count());
        assertFalse(tokens.contains(TokenType.BAD_CHARACTER));
    }

    @Test
    public void lexesIncludeAliasKeyword() {
        List<IElementType> tokens = tokenTypes("include game.math as math; math.add(1, 2);");

        assertEquals(1, tokens.stream().filter(type -> type == FrogletTokenTypes.INCLUDE_KEYWORD).count());
        assertEquals(1, tokens.stream().filter(type -> type == FrogletTokenTypes.AS_KEYWORD).count());
        assertFalse(tokens.contains(TokenType.BAD_CHARACTER));
    }

    @Test
    public void lexesRefAndCompoundAssignmentTokens() {
        Lexer lexer = new FrogletLexer();
        lexer.start("fun add(ref value: Int) { value += 1; value -= 1; value *= 2; value /= 2; value %= 2; }");
        int refs = 0;
        List<String> operators = new ArrayList<>();
        while (lexer.getTokenType() != null) {
            if (lexer.getTokenType() == FrogletTokenTypes.REF_KEYWORD) refs++;
            if (lexer.getTokenType() == FrogletTokenTypes.OPERATOR) operators.add(lexer.getTokenText());
            lexer.advance();
        }

        assertEquals(1, refs);
        assertTrue(operators.containsAll(List.of("+=", "-=", "*=", "/=", "%=")));
    }

    @Test
    public void lexesOverrideAndSuperAsDedicatedKeywords() {
        List<IElementType> tokens = tokenTypes(
            "abstract override fun describe(): String { return super.describe(); }"
        );

        assertEquals(3, tokens.stream().filter(type -> type == FrogletTokenTypes.DECLARATION_KEYWORD).count());
        assertTrue(tokens.contains(FrogletTokenTypes.SUPER_KEYWORD));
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
