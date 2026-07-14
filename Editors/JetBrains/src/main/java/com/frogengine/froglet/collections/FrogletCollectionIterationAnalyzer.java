package com.frogengine.froglet.collections;

import com.frogengine.froglet.completion.FrogletNumericTypes;
import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;

import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.Set;

/** Pure, conservative editor analysis for the implemented for-in collection subset. */
public final class FrogletCollectionIterationAnalyzer {
    private static final Set<String> LIST_MUTATORS = Set.of("add", "removeAt", "clear");
    private static final Set<String> MAP_MUTATORS = Set.of("set", "remove", "clear");

    private FrogletCollectionIterationAnalyzer() {
    }

    public static List<Issue> analyze(CharSequence source, Map<String, String> knownTypes) {
        List<Token> tokens = lex(source);
        List<Issue> issues = new ArrayList<>();
        for (int index = 0; index + 4 < tokens.size(); index++) {
            if (tokens.get(index).type() != FrogletTokenTypes.FOR_KEYWORD ||
                tokens.get(index + 1).type() != FrogletTokenTypes.LEFT_PARENTHESIS ||
                !isIdentifier(tokens.get(index + 2)) ||
                tokens.get(index + 3).type() != FrogletTokenTypes.IN_KEYWORD) {
                continue;
            }
            int closeParenthesis = matchingDelimiter(
                tokens,
                index + 1,
                FrogletTokenTypes.LEFT_PARENTHESIS,
                FrogletTokenTypes.RIGHT_PARENTHESIS
            );
            if (closeParenthesis < 0 || index + 4 >= closeParenthesis) {
                continue;
            }

            int dotDot = findTopLevel(tokens, index + 4, closeParenthesis, FrogletTokenTypes.DOT_DOT);
            if (dotDot >= 0) {
                addRangeIssues(tokens, index + 4, dotDot, closeParenthesis, knownTypes, issues);
                continue;
            }

            String collectionType = inferCollectionType(tokens, index + 4, closeParenthesis, knownTypes);
            TextRange collectionRange = new TextRange(
                tokens.get(index + 4).start(),
                tokens.get(closeParenthesis - 1).end()
            );
            String runtimeCollectionType = runtimeType(collectionType);
            if (!collectionType.equals("Any") && !runtimeCollectionType.equals("List") &&
                !runtimeCollectionType.equals("Map")) {
                issues.add(new Issue(
                    "FLET1219",
                    "Cannot iterate over '" + collectionType + "'. A for-in collection must be a List or Map.",
                    collectionRange
                ));
            }

            if (!runtimeCollectionType.equals("List") && !runtimeCollectionType.equals("Map")) {
                continue;
            }
            String collectionName = simpleIdentifier(tokens, index + 4, closeParenthesis);
            if (collectionName == null || closeParenthesis + 1 >= tokens.size() ||
                tokens.get(closeParenthesis + 1).type() != FrogletTokenTypes.LEFT_BRACE) {
                continue;
            }
            int bodyOpen = closeParenthesis + 1;
            int bodyClose = matchingDelimiter(
                tokens,
                bodyOpen,
                FrogletTokenTypes.LEFT_BRACE,
                FrogletTokenTypes.RIGHT_BRACE
            );
            if (bodyClose < 0) {
                continue;
            }
            addMutationIssues(tokens, bodyOpen, bodyClose, collectionName, runtimeCollectionType, issues);
        }
        return issues;
    }

    private static void addRangeIssues(
        List<Token> tokens,
        int start,
        int dotDot,
        int end,
        Map<String, String> knownTypes,
        List<Issue> issues
    ) {
        int stepKeyword = findContextualStep(tokens, dotDot + 1, end);
        int endExpressionEnd = stepKeyword < 0 ? end : stepKeyword;
        addRangeTypeIssue(tokens, start, dotDot, "start", knownTypes, issues);
        addRangeTypeIssue(tokens, dotDot + 1, endExpressionEnd, "end", knownTypes, issues);
        if (stepKeyword < 0 || stepKeyword + 1 >= end) return;
        addRangeTypeIssue(tokens, stepKeyword + 1, end, "step", knownTypes, issues);
        if (isZeroInteger(tokens, stepKeyword + 1, end)) {
            issues.add(new Issue(
                "FLET1221",
                "A range step cannot be zero.",
                expressionRange(tokens, stepKeyword + 1, end)
            ));
        }
    }

    private static void addRangeTypeIssue(
        List<Token> tokens,
        int start,
        int end,
        String role,
        Map<String, String> knownTypes,
        List<Issue> issues
    ) {
        if (start >= end) return;
        String type = inferExpressionType(tokens, start, end, knownTypes);
        if (type.equals("Any") || FrogletNumericTypes.isInteger(type)) return;
        issues.add(new Issue(
            "FLET1220",
            "A range " + role + " must be an integer, but this expression is '" + type + "'.",
            expressionRange(tokens, start, end)
        ));
    }

    private static String inferExpressionType(
        List<Token> tokens,
        int start,
        int end,
        Map<String, String> knownTypes
    ) {
        if (end - start == 2 && (tokens.get(start).text().equals("-") ||
            tokens.get(start).text().equals("+")) &&
            tokens.get(start + 1).type() == FrogletTokenTypes.NUMBER) {
            return tokens.get(start + 1).text().contains(".") ? "Float" : "Int";
        }
        if (end - start == 3 && isIdentifier(tokens.get(start)) &&
            tokens.get(start + 1).type() == FrogletTokenTypes.DOT &&
            tokens.get(start + 2).text().equals("length")) {
            String receiverType = knownTypes.getOrDefault(tokens.get(start).text(), "Any");
            String runtimeType = runtimeType(receiverType);
            if (runtimeType.equals("List") || runtimeType.equals("Map") || runtimeType.equals("String")) {
                return "Int";
            }
        }
        return inferCollectionType(tokens, start, end, knownTypes);
    }

    private static boolean isZeroInteger(List<Token> tokens, int start, int end) {
        return end - start == 1 && tokens.get(start).type() == FrogletTokenTypes.NUMBER &&
            tokens.get(start).text().equals("0");
    }

    private static TextRange expressionRange(List<Token> tokens, int start, int end) {
        return new TextRange(tokens.get(start).start(), tokens.get(end - 1).end());
    }

    private static int findContextualStep(List<Token> tokens, int start, int end) {
        int parentheses = 0;
        int brackets = 0;
        int braces = 0;
        for (int index = start; index < end; index++) {
            IElementType type = tokens.get(index).type();
            boolean topLevel = parentheses == 0 && brackets == 0 && braces == 0;
            if (topLevel && index > start && index + 1 < end && tokens.get(index).text().equals("step") &&
                tokens.get(index - 1).type() != FrogletTokenTypes.DOT &&
                tokens.get(index - 1).type() != FrogletTokenTypes.OPERATOR &&
                canStartExpression(tokens.get(index + 1))) {
                return index;
            }
            if (type == FrogletTokenTypes.LEFT_PARENTHESIS) parentheses++;
            else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS) parentheses--;
            else if (type == FrogletTokenTypes.LEFT_BRACKET) brackets++;
            else if (type == FrogletTokenTypes.RIGHT_BRACKET) brackets--;
            else if (type == FrogletTokenTypes.LEFT_BRACE) braces++;
            else if (type == FrogletTokenTypes.RIGHT_BRACE) braces--;
        }
        return -1;
    }

    private static boolean canStartExpression(Token token) {
        return isIdentifier(token) || token.type() == FrogletTokenTypes.NUMBER ||
            token.type() == FrogletTokenTypes.STRING || token.type() == FrogletTokenTypes.LITERAL_KEYWORD ||
            token.type() == FrogletTokenTypes.NULL_LITERAL || token.type() == FrogletTokenTypes.LEFT_PARENTHESIS ||
            token.type() == FrogletTokenTypes.LEFT_BRACKET || token.type() == FrogletTokenTypes.LEFT_BRACE ||
            token.type() == FrogletTokenTypes.OPERATOR &&
                (token.text().equals("-") || token.text().equals("+") || token.text().equals("!"));
    }

    private static int findTopLevel(
        List<Token> tokens,
        int start,
        int end,
        IElementType expected
    ) {
        int parentheses = 0;
        int brackets = 0;
        int braces = 0;
        for (int index = start; index < end; index++) {
            IElementType type = tokens.get(index).type();
            if (parentheses == 0 && brackets == 0 && braces == 0 && type == expected) return index;
            if (type == FrogletTokenTypes.LEFT_PARENTHESIS) parentheses++;
            else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS) parentheses--;
            else if (type == FrogletTokenTypes.LEFT_BRACKET) brackets++;
            else if (type == FrogletTokenTypes.RIGHT_BRACKET) brackets--;
            else if (type == FrogletTokenTypes.LEFT_BRACE) braces++;
            else if (type == FrogletTokenTypes.RIGHT_BRACE) braces--;
        }
        return -1;
    }

    private static void addMutationIssues(
        List<Token> tokens,
        int bodyOpen,
        int bodyClose,
        String collectionName,
        String collectionType,
        List<Issue> issues
    ) {
        Set<String> mutators = collectionType.equals("List") ? LIST_MUTATORS : MAP_MUTATORS;
        for (int index = bodyOpen + 1; index < bodyClose; index++) {
            Token receiver = tokens.get(index);
            if (!receiver.text().equals(collectionName) || isShadowed(
                tokens, bodyOpen + 1, index, collectionName)) {
                continue;
            }
            if (index + 3 < bodyClose && tokens.get(index + 1).type() == FrogletTokenTypes.DOT &&
                isIdentifier(tokens.get(index + 2)) && mutators.contains(tokens.get(index + 2).text()) &&
                tokens.get(index + 3).type() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                addMutationIssue(issues, receiver.start(), tokens.get(index + 2).end());
                continue;
            }
            if (index + 1 < bodyClose && tokens.get(index + 1).type() == FrogletTokenTypes.LEFT_BRACKET) {
                int closeBracket = matchingDelimiter(
                    tokens,
                    index + 1,
                    FrogletTokenTypes.LEFT_BRACKET,
                    FrogletTokenTypes.RIGHT_BRACKET
                );
                if (closeBracket > 0 && closeBracket + 1 < bodyClose &&
                    tokens.get(closeBracket + 1).text().equals("=")) {
                    addMutationIssue(issues, receiver.start(), tokens.get(closeBracket).end());
                }
            }
        }
    }

    private static void addMutationIssue(List<Issue> issues, int start, int end) {
        issues.add(new Issue(
            "FLET2504",
            "A collection cannot be modified while it is being iterated.",
            new TextRange(start, end)
        ));
    }

    private static boolean isShadowed(
        List<Token> tokens,
        int start,
        int end,
        String collectionName
    ) {
        for (int index = start; index < end; index++) {
            Token token = tokens.get(index);
            if (token.type() == FrogletTokenTypes.FOR_KEYWORD && index + 2 < end &&
                tokens.get(index + 2).text().equals(collectionName)) {
                return true;
            }
            if (!token.text().equals("var") && !token.text().equals("const")) {
                if (index + 2 < end && isIdentifier(token) &&
                    tokens.get(index + 1).text().equals(collectionName) &&
                    tokens.get(index + 2).text().equals("=")) {
                    return true;
                }
                continue;
            }
            if (index + 1 < end && tokens.get(index + 1).text().equals(collectionName)) {
                return true;
            }
            if (index + 2 < end && isIdentifier(tokens.get(index + 1)) &&
                tokens.get(index + 2).text().equals(collectionName)) {
                return true;
            }
        }
        return false;
    }

    private static String inferCollectionType(
        List<Token> tokens,
        int start,
        int end,
        Map<String, String> knownTypes
    ) {
        Token first = tokens.get(start);
        if (first.type() == FrogletTokenTypes.LEFT_BRACKET) return "List";
        if (first.type() == FrogletTokenTypes.LEFT_BRACE) return "Map";
        if (end - start != 1) {
            return "Any";
        }
        Token token = first;
        if (token.type() == FrogletTokenTypes.STRING) return "String";
        if (token.type() == FrogletTokenTypes.NUMBER) return token.text().contains(".") ? "Float" : "Int";
        if (token.type() == FrogletTokenTypes.NULL_LITERAL) return "Null";
        if (token.type() == FrogletTokenTypes.LITERAL_KEYWORD) return "Bool";
        return isIdentifier(token) ? knownTypes.getOrDefault(token.text(), "Any") : "Any";
    }

    private static String simpleIdentifier(List<Token> tokens, int start, int end) {
        return end - start == 1 && isIdentifier(tokens.get(start)) ? tokens.get(start).text() : null;
    }

    private static String runtimeType(String type) {
        return type.startsWith("List<") && type.endsWith(">") ? "List" : type;
    }

    private static int matchingDelimiter(
        List<Token> tokens,
        int openIndex,
        IElementType openType,
        IElementType closeType
    ) {
        int depth = 0;
        for (int index = openIndex; index < tokens.size(); index++) {
            if (tokens.get(index).type() == openType) {
                depth++;
            } else if (tokens.get(index).type() == closeType && --depth == 0) {
                return index;
            }
        }
        return -1;
    }

    private static boolean isIdentifier(Token token) {
        return token.type() == FrogletTokenTypes.IDENTIFIER || token.type() == FrogletTokenTypes.TYPE_NAME;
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

    private record Token(IElementType type, String text, int start, int end) {
    }
}
