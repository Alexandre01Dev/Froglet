package com.frogengine.froglet.collections;

import com.frogengine.froglet.completion.FrogletNumericTypes;
import com.frogengine.froglet.completion.FrogletSymbolScanner;
import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletFile;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.PsiElement;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

public final class FrogletCollectionAnnotator implements Annotator {
    @Override public void annotate(@NotNull PsiElement element, @NotNull AnnotationHolder holder) {
        if (!(element instanceof FrogletFile file) || file.getName().endsWith(".fleti")) return;
        Map<String, String> types = new LinkedHashMap<>();
        for (FrogletVariableDeclaration declaration :
            PsiTreeUtil.findChildrenOfType(file, FrogletVariableDeclaration.class)) {
            if (declaration.getName() != null) {
                FrogletSymbolScanner.ValueSymbol symbol = FrogletSymbolScanner.scan(
                    file.getText(), declaration.getTextRange().getEndOffset()).visibleValues().get(declaration.getName());
                types.put(declaration.getName(), symbol == null ? collectionType(declaration) : symbol.typeName());
                validateGenericType(holder, declaration.getTypeName(), declaration.getTextRange());
            }
        }
        for (FrogletCollectionIterationAnalyzer.Issue issue :
            FrogletCollectionIterationAnalyzer.analyze(file.getText(), types)) {
            error(holder, issue.range(), issue.code() + " " + issue.message());
        }
        List<Token> tokens = lex(file.getText());
        validateGenericListConstruction(holder, file, tokens);
        for (int index = 0; index + 2 < tokens.size(); index++) {
            Token receiver = tokens.get(index);
            if (isIdentifier(receiver.type()) && tokens.get(index + 1).type() == FrogletTokenTypes.DOT &&
                tokens.get(index + 2).text().equals("add") && index + 4 < tokens.size() &&
                tokens.get(index + 3).type() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                String listType = types.getOrDefault(receiver.text(), "Any");
                String elementType = FrogletSymbolScanner.listElementType(listType);
                int callClose = matchingParenthesis(tokens, index + 3);
                if (!elementType.equals("Any") && callClose > index + 4) {
                    String argumentType = simpleType(tokens, index + 4, callClose, types);
                    if (!assignable(argumentType, elementType)) {
                        error(holder, new TextRange(tokens.get(index + 4).start(), tokens.get(callClose - 1).end()),
                            "FLET1226 List element expects '" + elementType + "', but received '" +
                                argumentType + "'.");
                    }
                }
                continue;
            }
            if (!isIdentifier(receiver.type()) || tokens.get(index + 1).type() != FrogletTokenTypes.LEFT_BRACKET) {
                continue;
            }
            String type = types.getOrDefault(receiver.text(), "Any");
            String runtimeType = FrogletSymbolScanner.runtimeType(type);
            int close = matchingBracket(tokens, index + 1);
            if (close < 0) continue;
            TextRange range = new TextRange(receiver.start(), tokens.get(close).end());
            if (!type.equals("Any") && !runtimeType.equals("List") && !runtimeType.equals("Map")) {
                error(holder, range, "FLET2503 Type '" + type + "' does not support indexing.");
            } else if (FrogletSymbolScanner.isListType(type) || FrogletSymbolScanner.isMapType(type)) {
                validateListAccess(holder, file.getText(), tokens, index, close, type, types);
            }
            index = close;
        }
    }

    private static String collectionType(FrogletVariableDeclaration declaration) {
        if (!declaration.getTypeName().equals("Any")) return declaration.getTypeName();
        int equals = declaration.getText().indexOf('=');
        if (equals < 0) return "Any";
        String initializer = declaration.getText().substring(equals + 1).stripLeading();
        if (initializer.startsWith("[")) return "List";
        if (initializer.startsWith("{")) return "Map";
        return "Any";
    }

    private static void validateGenericType(AnnotationHolder holder, String type, TextRange range) {
        if (!type.contains("<")) return;
        if (!validGenericType(type)) {
            error(holder, range, "FLET1225 Generic type arguments do not match the supported List<T>, Map<K,V>, or Optional<T> shape.");
        }
    }

    private static void validateGenericListConstruction(
        AnnotationHolder holder,
        FrogletFile file,
        List<Token> tokens
    ) {
        for (int index = 0; index < tokens.size(); index++) {
            String base = tokens.get(index).text();
            if (!List.of("List", "Map", "Optional").contains(base)) continue;
            if (index + 1 < tokens.size() && tokens.get(index + 1).type() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                int close = matchingParenthesis(tokens, index + 1);
                if (close >= 0) {
                    if (!base.equals("Optional")) {
                        error(holder, new TextRange(tokens.get(index).start(), tokens.get(close).end()),
                            "FLET1225 " + base + " construction requires its generic type arguments.");
                    }
                }
                continue;
            }
            if (index + 1 >= tokens.size() || !tokens.get(index + 1).text().equals("<")) continue;
            int genericClose = matchingAngle(tokens, index + 1);
            if (genericClose < 0 || genericClose + 1 >= tokens.size() ||
                tokens.get(genericClose + 1).type() != FrogletTokenTypes.LEFT_PARENTHESIS) continue;
            int callClose = matchingParenthesis(tokens, genericClose + 1);
            if (callClose < 0) continue;
            boolean optional = base.equals("Optional");
            int argumentCount = callClose - genericClose - 2;
            if ((!optional && callClose != genericClose + 2) || (optional && argumentCount > 1)) {
                error(holder, new TextRange(tokens.get(index).start(), tokens.get(callClose).end()),
                    "FLET1205 " + base + " constructor has an invalid argument count.");
            }
            if (!optional && FrogletSymbolScanner.scan(file.getText(), tokens.get(index).start()).realTimeContext()) {
                error(holder, new TextRange(tokens.get(index).start(), tokens.get(callClose).end()),
                    "FLET5004 " + base + " construction allocates and is not allowed in a real-time callback.");
            }
            index = callClose;
        }
    }

    private static boolean validGenericType(String type) {
        if (!type.contains("<")) return true;
        String base = type.replaceFirst("\\?$", "").substring(0, type.indexOf('<'));
        if (!List.of("List", "Map", "Optional").contains(base) || !type.replaceFirst("\\?$", "").endsWith(">")) return false;
        int expected = base.equals("Map") ? 2 : 1;
        if (topLevelArgumentCount(type) != expected) return false;
        String inner = type.substring(type.indexOf('<') + 1, type.lastIndexOf('>'));
        if (base.equals("Optional") && (type.endsWith("?") || inner.endsWith("?") || inner.startsWith("Optional<") ||
            List.of("Null", "Void", "Never").contains(inner))) return false;
        return splitTopLevel(inner).stream().allMatch(FrogletCollectionAnnotator::validGenericType);
    }

    private static List<String> splitTopLevel(String inner) {
        List<String> parts = new ArrayList<>();
        int depth = 0;
        int start = 0;
        for (int index = 0; index < inner.length(); index++) {
            char current = inner.charAt(index);
            if (current == '<') depth++;
            else if (current == '>') depth--;
            else if (current == ',' && depth == 0) {
                parts.add(inner.substring(start, index).strip());
                start = index + 1;
            }
        }
        if (!inner.isBlank()) parts.add(inner.substring(start).strip());
        return parts;
    }

    private static int topLevelArgumentCount(String type) {
        int less = type.indexOf('<');
        if (less < 0) return 0;
        int depth = 0;
        int count = 1;
        for (int index = less + 1; index < type.length() - 1; index++) {
            char current = type.charAt(index);
            if (current == '<') depth++;
            else if (current == '>') depth--;
            else if (current == ',' && depth == 0) count++;
        }
        return count;
    }

    private static void validateListAccess(
        AnnotationHolder holder,
        String source,
        List<Token> tokens,
        int receiverIndex,
        int close,
        String listType,
        Map<String, String> types
    ) {
        int open = receiverIndex + 1;
        if (FrogletSymbolScanner.isMapType(listType)) {
            int mapClose = close;
            String keyType = FrogletSymbolScanner.mapKeyType(listType);
            String valueType = FrogletSymbolScanner.mapValueType(listType);
            if (mapClose > open + 1 && !keyType.equals("Any")) {
                String actual = simpleType(tokens, open + 1, mapClose, types);
                if (!assignable(actual, keyType)) {
                    error(holder, new TextRange(tokens.get(open + 1).start(), tokens.get(mapClose - 1).end()),
                        "FLET1216 Map key expects '" + keyType + "', but received '" + actual + "'.");
                }
            }
            if (mapClose + 2 < tokens.size() && tokens.get(mapClose + 1).text().equals("=") && !valueType.equals("Any")) {
                String actual = simpleType(tokens, mapClose + 2, Math.min(mapClose + 3, tokens.size()), types);
                if (!assignable(actual, valueType)) {
                    error(holder, tokens.get(mapClose + 2).range(),
                        "FLET1216 Map value expects '" + valueType + "', but received '" + actual + "'.");
                }
            }
            return;
        }
        List<Integer> colons = new ArrayList<>();
        int nested = 0;
        for (int index = open + 1; index < close; index++) {
            if (tokens.get(index).type() == FrogletTokenTypes.LEFT_BRACKET ||
                tokens.get(index).type() == FrogletTokenTypes.LEFT_PARENTHESIS) nested++;
            else if (tokens.get(index).type() == FrogletTokenTypes.RIGHT_BRACKET ||
                tokens.get(index).type() == FrogletTokenTypes.RIGHT_PARENTHESIS) nested--;
            else if (nested == 0 && tokens.get(index).type() == FrogletTokenTypes.COLON) colons.add(index);
        }
        if (!colons.isEmpty()) {
            List<Integer> boundaries = new ArrayList<>();
            boundaries.add(open);
            boundaries.addAll(colons);
            boundaries.add(close);
            for (int index = 0; index + 1 < boundaries.size(); index++) {
                validateIntExpression(holder, tokens, boundaries.get(index) + 1, boundaries.get(index + 1), types,
                    "List slice bound");
            }
            if (colons.size() > 1 && isZero(tokens, colons.get(1) + 1, close)) {
                error(holder, tokens.get(close - 1).range(), "FLET2506 A List slice step cannot be zero.");
            }
            if (FrogletSymbolScanner.scan(source, tokens.get(open).start()).realTimeContext()) {
                error(holder, new TextRange(tokens.get(open).start(), tokens.get(close).end()),
                    "FLET5004 List slicing allocates and is not allowed in a real-time callback.");
            }
            return;
        }
        validateIntExpression(holder, tokens, open + 1, close, types, "List index");
        if (close + 2 < tokens.size() && tokens.get(close + 1).text().equals("=") &&
            !FrogletSymbolScanner.listElementType(listType).equals("Any")) {
            String valueType = simpleType(tokens, close + 2, Math.min(close + 3, tokens.size()), types);
            String elementType = FrogletSymbolScanner.listElementType(listType);
            if (!assignable(valueType, elementType)) {
                error(holder, tokens.get(close + 2).range(),
                    "FLET1226 List element expects '" + elementType + "', but received '" + valueType + "'.");
            }
        }
    }

    private static void validateIntExpression(
        AnnotationHolder holder,
        List<Token> tokens,
        int start,
        int end,
        Map<String, String> types,
        String role
    ) {
        if (start >= end) return;
        String type = simpleType(tokens, start, end, types);
        if (type.equals("Any") || FrogletNumericTypes.isInteger(type)) return;
        error(holder, new TextRange(tokens.get(start).start(), tokens.get(end - 1).end()),
            "FLET1227 " + role + " expects an integer, but received '" + type + "'.");
    }

    private static String simpleType(List<Token> tokens, int start, int end, Map<String, String> types) {
        if (end - start == 2 && (tokens.get(start).text().equals("-") || tokens.get(start).text().equals("+"))) {
            return simpleType(tokens, start + 1, end, types);
        }
        if (end - start != 1) return "Any";
        Token token = tokens.get(start);
        if (token.type() == FrogletTokenTypes.NUMBER) return token.text().contains(".") ? "Float" : "Int";
        if (token.type() == FrogletTokenTypes.STRING) return "String";
        if (token.type() == FrogletTokenTypes.LITERAL_KEYWORD) return "Bool";
        return isIdentifier(token.type()) ? types.getOrDefault(token.text(), "Any") : "Any";
    }

    private static boolean isZero(List<Token> tokens, int start, int end) {
        while (start < end && (tokens.get(start).text().equals("+") || tokens.get(start).text().equals("-") ||
            tokens.get(start).type() == FrogletTokenTypes.LEFT_PARENTHESIS)) start++;
        while (end > start && tokens.get(end - 1).type() == FrogletTokenTypes.RIGHT_PARENTHESIS) end--;
        return end - start == 1 && tokens.get(start).type() == FrogletTokenTypes.NUMBER &&
            tokens.get(start).text().matches("0(?:\\.0+)?");
    }

    private static boolean assignable(String source, String target) {
        if (source.equals(target) || source.equals("Any") || target.equals("Any")) return true;
        if (FrogletNumericTypes.isAssignable(source, target)) return true;
        if (FrogletSymbolScanner.isOptionalType(source) && target.equals(FrogletSymbolScanner.optionalValueType(source) + "?")) return true;
        if (FrogletSymbolScanner.isOptionalType(target) && source.equals(FrogletSymbolScanner.optionalValueType(target) + "?")) return true;
        if (FrogletSymbolScanner.isListType(source) && FrogletSymbolScanner.isListType(target)) {
            return source.equals("List") || target.equals("List") ||
                FrogletSymbolScanner.listElementType(source).equals(FrogletSymbolScanner.listElementType(target));
        }
        if (FrogletSymbolScanner.isMapType(source) && FrogletSymbolScanner.isMapType(target)) {
            return source.equals("Map") || target.equals("Map") ||
                FrogletSymbolScanner.mapKeyType(source).equals(FrogletSymbolScanner.mapKeyType(target)) &&
                FrogletSymbolScanner.mapValueType(source).equals(FrogletSymbolScanner.mapValueType(target));
        }
        return false;
    }

    private static int matchingBracket(List<Token> tokens, int open) {
        int depth = 0;
        for (int index = open; index < tokens.size(); index++) {
            if (tokens.get(index).type() == FrogletTokenTypes.LEFT_BRACKET) depth++;
            else if (tokens.get(index).type() == FrogletTokenTypes.RIGHT_BRACKET && --depth == 0) return index;
        }
        return -1;
    }

    private static int matchingParenthesis(List<Token> tokens, int open) {
        int depth = 0;
        for (int index = open; index < tokens.size(); index++) {
            if (tokens.get(index).type() == FrogletTokenTypes.LEFT_PARENTHESIS) depth++;
            else if (tokens.get(index).type() == FrogletTokenTypes.RIGHT_PARENTHESIS && --depth == 0) return index;
        }
        return -1;
    }

    private static int matchingAngle(List<Token> tokens, int open) {
        int depth = 0;
        for (int index = open; index < tokens.size(); index++) {
            if (tokens.get(index).text().equals("<")) depth++;
            else if (tokens.get(index).text().equals(">") && --depth == 0) return index;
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

    private static boolean isIdentifier(IElementType type) {
        return type == FrogletTokenTypes.IDENTIFIER || type == FrogletTokenTypes.TYPE_NAME;
    }

    private static void error(AnnotationHolder holder, TextRange range, String message) {
        holder.newAnnotation(HighlightSeverity.ERROR, message).range(range).create();
    }

    private record Token(IElementType type, String text, int start, int end) {
        TextRange range() { return new TextRange(start, end); }
    }
}
