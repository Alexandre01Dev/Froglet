package com.frogengine.froglet.control;

import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Deque;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/** Pure placement analysis for break and continue across nested Froglet scopes. */
public final class FrogletLoopControlAnalyzer {
    private FrogletLoopControlAnalyzer() {
    }

    public static List<Issue> analyze(CharSequence source) {
        List<Token> tokens = lex(source);
        Set<Integer> loopBodies = loopBodyBraces(tokens);
        Set<Integer> boundaries = functionAndClassBodyBraces(tokens);
        Deque<ScopeKind> scopes = new ArrayDeque<>();
        List<Issue> issues = new ArrayList<>();

        for (int index = 0; index < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (token.type() == FrogletTokenTypes.LEFT_BRACE) {
                scopes.push(boundaries.contains(index)
                    ? ScopeKind.FUNCTION_BOUNDARY
                    : loopBodies.contains(index) ? ScopeKind.LOOP : ScopeKind.BLOCK);
                continue;
            }
            if (token.type() == FrogletTokenTypes.RIGHT_BRACE) {
                if (!scopes.isEmpty()) scopes.pop();
                continue;
            }
            if (token.type() == FrogletTokenTypes.BREAK_KEYWORD && !insideLoop(scopes)) {
                issues.add(new Issue(
                    "FLET1222",
                    "A break statement can only be used inside a loop.",
                    token.range()
                ));
            } else if (token.type() == FrogletTokenTypes.CONTINUE_KEYWORD && !insideLoop(scopes)) {
                issues.add(new Issue(
                    "FLET1223",
                    "A continue statement can only be used inside a loop.",
                    token.range()
                ));
            }
        }
        return issues;
    }

    private static boolean insideLoop(Deque<ScopeKind> scopes) {
        for (ScopeKind scope : scopes) {
            if (scope == ScopeKind.LOOP) return true;
            if (scope == ScopeKind.FUNCTION_BOUNDARY) return false;
        }
        return false;
    }

    private static Set<Integer> loopBodyBraces(List<Token> tokens) {
        Set<Integer> result = new HashSet<>();
        for (int index = 0; index < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (token.type() != FrogletTokenTypes.FOR_KEYWORD && !token.text().equals("while")) continue;
            int openParenthesis = findNext(tokens, index + 1, FrogletTokenTypes.LEFT_PARENTHESIS);
            if (openParenthesis < 0) continue;
            int closeParenthesis = matchingDelimiter(
                tokens,
                openParenthesis,
                FrogletTokenTypes.LEFT_PARENTHESIS,
                FrogletTokenTypes.RIGHT_PARENTHESIS
            );
            if (closeParenthesis >= 0 && closeParenthesis + 1 < tokens.size() &&
                tokens.get(closeParenthesis + 1).type() == FrogletTokenTypes.LEFT_BRACE) {
                result.add(closeParenthesis + 1);
            }
        }
        return result;
    }

    private static Set<Integer> functionAndClassBodyBraces(List<Token> tokens) {
        Set<Integer> result = new HashSet<>();
        for (int index = 0; index < tokens.size(); index++) {
            String text = tokens.get(index).text();
            if (!text.equals("fun") && !text.equals("on") && !text.equals("init") && !text.equals("class")) {
                continue;
            }
            int body = findDeclarationBody(tokens, index + 1);
            if (body >= 0) result.add(body);
        }
        return result;
    }

    private static int findDeclarationBody(List<Token> tokens, int start) {
        int parentheses = 0;
        int brackets = 0;
        for (int index = start; index < tokens.size(); index++) {
            IElementType type = tokens.get(index).type();
            if (parentheses == 0 && brackets == 0 && type == FrogletTokenTypes.LEFT_BRACE) return index;
            if (parentheses == 0 && brackets == 0 && type == FrogletTokenTypes.SEMICOLON) return -1;
            if (type == FrogletTokenTypes.LEFT_PARENTHESIS) parentheses++;
            else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS) parentheses--;
            else if (type == FrogletTokenTypes.LEFT_BRACKET) brackets++;
            else if (type == FrogletTokenTypes.RIGHT_BRACKET) brackets--;
        }
        return -1;
    }

    private static int findNext(List<Token> tokens, int start, IElementType expected) {
        for (int index = start; index < tokens.size(); index++) {
            if (tokens.get(index).type() == expected) return index;
            if (tokens.get(index).type() == FrogletTokenTypes.LEFT_BRACE ||
                tokens.get(index).type() == FrogletTokenTypes.SEMICOLON) return -1;
        }
        return -1;
    }

    private static int matchingDelimiter(
        List<Token> tokens,
        int openIndex,
        IElementType openType,
        IElementType closeType
    ) {
        int depth = 0;
        for (int index = openIndex; index < tokens.size(); index++) {
            if (tokens.get(index).type() == openType) depth++;
            else if (tokens.get(index).type() == closeType && --depth == 0) return index;
        }
        return -1;
    }

    private static List<Token> lex(CharSequence source) {
        FrogletLexer lexer = new FrogletLexer();
        lexer.start(source);
        List<Token> tokens = new ArrayList<>();
        while (lexer.getTokenType() != null) {
            IElementType type = lexer.getTokenType();
            if (type != TokenType.WHITE_SPACE && type != FrogletTokenTypes.NEW_LINE &&
                type != FrogletTokenTypes.LINE_COMMENT && type != FrogletTokenTypes.BLOCK_COMMENT) {
                tokens.add(new Token(type, lexer.getTokenText(), lexer.getTokenStart(), lexer.getTokenEnd()));
            }
            lexer.advance();
        }
        return tokens;
    }

    public record Issue(String code, String message, TextRange range) {
    }

    private enum ScopeKind {
        BLOCK,
        LOOP,
        FUNCTION_BOUNDARY
    }

    private record Token(IElementType type, String text, int start, int end) {
        TextRange range() {
            return new TextRange(start, end);
        }
    }
}
