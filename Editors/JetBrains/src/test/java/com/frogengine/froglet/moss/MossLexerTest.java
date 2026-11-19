package com.frogengine.froglet.moss;

import com.frogengine.froglet.FrogletFileType;
import com.intellij.lexer.Lexer;
import com.intellij.psi.tree.IElementType;
import org.junit.Test;

import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;

import static org.junit.Assert.*;

public final class MossLexerTest {
    private record Token(String text, IElementType type) { }

    @Test public void typedMossHasIndependentLexicalHighlights() {
        List<Token> tokens = lex("""
            // typed
            tokens { space.md: 16px }
            breakpoints { compact: 0px }
            style card extends page {
              :hover { color: #FFFFFF }
              @compact { padding: space.md }
            }
            """);
        // Without an explicit lexer mode, // is never a comment; typed comments are a known limitation.
        assertToken(tokens, "/", MossTokens.PUNCTUATION);
        assertToken(tokens, "typed", MossTokens.IDENTIFIER);
        assertFalse(tokens.stream().anyMatch(t -> t.type() == MossTokens.COMMENT));
        assertToken(tokens, "tokens", MossTokens.KEYWORD);
        assertToken(tokens, "breakpoints", MossTokens.KEYWORD);
        assertToken(tokens, "style", MossTokens.KEYWORD);
        assertToken(tokens, "extends", MossTokens.KEYWORD);
        assertToken(tokens, "space.md", MossTokens.IDENTIFIER);
        assertToken(tokens, "16px", MossTokens.NUMBER);
        assertToken(tokens, "@compact", MossTokens.AT_RULE);
        assertToken(tokens, "#FFFFFF", MossTokens.SELECTOR);
        assertTrue(new MossHighlighter().getTokenHighlights(MossTokens.KEYWORD).length > 0);
    }

    @Test public void cssIsNotTreatedAsFrogletOrTypedFunctions() {
        List<Token> tokens = lex("""
            /* standard CSS */
            @layer components;
            @media (min-width: 20rem) {
              .card:hover { --gap: 50%; color: var(--ink); background: url( //example.test/a.png); }
              a { content: style(); width: tokens(); }
              :root { --raw: alpha // beta; --quoted: "// string"; }
            }
            """);
        assertToken(tokens, "/* standard CSS */", MossTokens.COMMENT);
        assertToken(tokens, "@media", MossTokens.AT_RULE);
        assertToken(tokens, ".card", MossTokens.SELECTOR);
        assertToken(tokens, "--gap", MossTokens.IDENTIFIER);
        assertToken(tokens, "20rem", MossTokens.NUMBER);
        assertToken(tokens, "50%", MossTokens.NUMBER);
        assertToken(tokens, "url( //example.test/a.png)", MossTokens.STRING);
        assertToken(tokens, "style", MossTokens.IDENTIFIER);
        assertToken(tokens, "tokens", MossTokens.IDENTIFIER);
        assertToken(tokens, "alpha", MossTokens.IDENTIFIER);
        assertToken(tokens, "beta", MossTokens.IDENTIFIER);
        assertToken(tokens, "\"// string\"", MossTokens.STRING);
        assertEquals(1, tokens.stream().filter(t -> t.type() == MossTokens.COMMENT).count());
        assertEquals(2, tokens.stream().filter(t -> t.text().equals("/") && t.type() == MossTokens.PUNCTUATION).count());
        assertFalse(tokens.stream().anyMatch(t -> t.text().startsWith("//example")));
    }

    @Test public void ambiguousCssSelectorsAreHighlightedAsTypedInMossFileType() {
        List<Token> tokens = lex("style card { color:red }\ntokens {}\nbreakpoints {}\n");
        assertToken(tokens, "style", MossTokens.KEYWORD);
        assertToken(tokens, "tokens", MossTokens.KEYWORD);
        assertToken(tokens, "breakpoints", MossTokens.KEYWORD);
    }

    @Test public void fileTypesAndPluginDescriptorRemainSeparate() throws Exception {
        assertEquals("moss", MossFileType.INSTANCE.getDefaultExtension());
        assertEquals("flet", FrogletFileType.INSTANCE.getDefaultExtension());
        try (var stream = getClass().getClassLoader().getResourceAsStream("META-INF/plugin.xml")) {
            assertNotNull(stream);
            String xml = new String(stream.readAllBytes(), StandardCharsets.UTF_8);
            assertTrue(xml.contains("extensions=\"moss\""));
            assertTrue(xml.contains("language=\"MOSS\""));
            assertTrue(xml.contains("extensions=\"flet\""));
        }
    }

    private static void assertToken(List<Token> tokens, String text, IElementType type) {
        assertTrue(text + " should be " + type + ": " + tokens,
            tokens.stream().anyMatch(t -> t.text().equals(text) && t.type() == type));
    }

    private static List<Token> lex(String text) {
        Lexer lexer = new MossLexer();
        lexer.start(text);
        List<Token> tokens = new ArrayList<>();
        while (lexer.getTokenType() != null) {
            assertTrue(lexer.getTokenEnd() > lexer.getTokenStart());
            tokens.add(new Token(lexer.getTokenText(), lexer.getTokenType()));
            lexer.advance();
        }
        return tokens;
    }
}
