package com.frogengine.froglet.completion;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Deque;
import java.util.Iterator;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

final class FrogletSymbolScanner {
    private static final String ANY = "Any";

    private FrogletSymbolScanner() {
    }

    static Symbols scan(CharSequence source, int caretOffset) {
        return scan(source, caretOffset, Map.of());
    }

    static Symbols scan(
        CharSequence source,
        int caretOffset,
        Map<String, FunctionSymbol> importedFunctions
    ) {
        List<Token> tokens = lex(source);
        Map<String, FunctionSymbol> functions = collectFunctions(tokens);
        importedFunctions.forEach(functions::putIfAbsent);
        Map<String, ValueSymbol> visibleValues = collectVisibleValues(tokens, functions, caretOffset);
        boolean realTimeContext = isRealTimeContext(tokens, caretOffset);
        return new Symbols(functions, visibleValues, realTimeContext);
    }

    static String inferReceiverType(CharSequence source, int caretOffset, Symbols symbols) {
        List<Token> tokens = lex(source.subSequence(0, Math.min(caretOffset, source.length())));
        int dotIndex = -1;
        for (int index = tokens.size() - 1; index >= 0; index--) {
            if (tokens.get(index).type() == FrogletTokenTypes.DOT) {
                dotIndex = index;
                break;
            }
        }
        return dotIndex <= 0 ? ANY : inferExpressionType(tokens, dotIndex - 1, symbols);
    }

    private static Map<String, FunctionSymbol> collectFunctions(List<Token> tokens) {
        Map<String, FunctionSymbol> functions = new LinkedHashMap<>();
        int braceDepth = 0;
        for (int index = 0; index + 2 < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (token.type() == FrogletTokenTypes.LEFT_BRACE) {
                braceDepth++;
                continue;
            }
            if (token.type() == FrogletTokenTypes.RIGHT_BRACE) {
                braceDepth = Math.max(0, braceDepth - 1);
                continue;
            }
            if (braceDepth != 0 || !token.text().equals("fun") || !isIdentifier(tokens.get(index + 1)) ||
                tokens.get(index + 2).type() != FrogletTokenTypes.LEFT_PARENTHESIS) {
                continue;
            }

            String name = tokens.get(index + 1).text();
            ParameterParse parameters = parseParameters(tokens, index + 2);
            String returnType = ANY;
            int cursor = parameters.closeParenthesisIndex() + 1;
            if (cursor + 1 < tokens.size() && tokens.get(cursor).type() == FrogletTokenTypes.COLON &&
                isIdentifier(tokens.get(cursor + 1))) {
                returnType = tokens.get(cursor + 1).text();
            }
            String signature = name + "(" + formatParameters(parameters.values()) + "): " + returnType;
            functions.putIfAbsent(name, new FunctionSymbol(name, parameters.values(), returnType, signature));
        }
        return functions;
    }

    private static Map<String, ValueSymbol> collectVisibleValues(
        List<Token> tokens,
        Map<String, FunctionSymbol> functions,
        int caretOffset
    ) {
        Deque<Map<String, ValueSymbol>> scopes = new ArrayDeque<>();
        scopes.push(new LinkedHashMap<>());
        List<ValueSymbol> pendingParameters = List.of();

        for (int index = 0; index < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (token.start() >= caretOffset) {
                break;
            }

            if ((token.text().equals("fun") || token.text().equals("on")) && index + 2 < tokens.size()) {
                int openParenthesis = findNext(tokens, index + 1, FrogletTokenTypes.LEFT_PARENTHESIS);
                if (openParenthesis >= 0) {
                    pendingParameters = parseParameters(tokens, openParenthesis).values();
                }
            }

            if (token.type() == FrogletTokenTypes.LEFT_BRACE) {
                Map<String, ValueSymbol> scope = new LinkedHashMap<>();
                for (ValueSymbol parameter : pendingParameters) {
                    scope.put(parameter.name(), parameter);
                }
                pendingParameters = List.of();
                scopes.push(scope);
                continue;
            }

            if (token.type() == FrogletTokenTypes.RIGHT_BRACE) {
                if (scopes.size() > 1) {
                    scopes.pop();
                }
                continue;
            }

            if ((token.text().equals("var") || token.text().equals("const")) && index + 1 < tokens.size() &&
                isIdentifier(tokens.get(index + 1))) {
                Token identifier = tokens.get(index + 1);
                int cursor = index + 2;
                String typeName = ANY;
                boolean declaredType = false;
                if (cursor + 1 < tokens.size() && tokens.get(cursor).type() == FrogletTokenTypes.COLON &&
                    isIdentifier(tokens.get(cursor + 1))) {
                    typeName = tokens.get(cursor + 1).text();
                    declaredType = true;
                    cursor += 2;
                }
                if (!declaredType && cursor < tokens.size() && tokens.get(cursor).text().equals("=") &&
                    cursor + 1 < tokens.size()) {
                    typeName = inferInitializerType(tokens, cursor + 1, scopes, functions);
                }
                scopes.peek().put(identifier.text(), new ValueSymbol(identifier.text(), typeName, declaredType));
            }
        }

        Map<String, ValueSymbol> visible = new LinkedHashMap<>();
        Iterator<Map<String, ValueSymbol>> iterator = scopes.descendingIterator();
        while (iterator.hasNext()) {
            visible.putAll(iterator.next());
        }
        return visible;
    }

    private static String inferInitializerType(
        List<Token> tokens,
        int index,
        Deque<Map<String, ValueSymbol>> scopes,
        Map<String, FunctionSymbol> functions
    ) {
        Token token = tokens.get(index);
        if (token.type() == FrogletTokenTypes.STRING) {
            return "String";
        }
        if (token.type() == FrogletTokenTypes.NUMBER) {
            return token.text().contains(".") ? "Float" : "Int";
        }
        if (token.type() == FrogletTokenTypes.NULL_LITERAL) {
            return "Null";
        }
        if (token.type() == FrogletTokenTypes.LITERAL_KEYWORD) {
            return "Bool";
        }
        if (isIdentifier(token)) {
            if (index + 1 < tokens.size() && tokens.get(index + 1).type() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                return callableReturnType(token.text(), functions);
            }
            for (Map<String, ValueSymbol> scope : scopes) {
                ValueSymbol symbol = scope.get(token.text());
                if (symbol != null) {
                    return symbol.typeName();
                }
            }
        }
        return ANY;
    }

    private static String inferExpressionType(List<Token> tokens, int endIndex, Symbols symbols) {
        if (endIndex < 0 || endIndex >= tokens.size()) {
            return ANY;
        }
        Token token = tokens.get(endIndex);
        if (token.type() == FrogletTokenTypes.STRING) {
            return "String";
        }
        if (token.type() == FrogletTokenTypes.NUMBER) {
            return token.text().contains(".") ? "Float" : "Int";
        }
        if (token.type() == FrogletTokenTypes.NULL_LITERAL) {
            return "Null";
        }
        if (token.type() == FrogletTokenTypes.RIGHT_PARENTHESIS) {
            int openIndex = matchingOpenParenthesis(tokens, endIndex);
            if (openIndex > 0 && isIdentifier(tokens.get(openIndex - 1))) {
                String targetName = tokens.get(openIndex - 1).text();
                if (openIndex >= 3 && tokens.get(openIndex - 2).type() == FrogletTokenTypes.DOT) {
                    String receiverType = inferExpressionType(tokens, openIndex - 3, symbols);
                    return memberReturnType(receiverType, targetName);
                }
                return callableReturnType(targetName, symbols.functions());
            }
        }
        if (isIdentifier(token)) {
            if (endIndex >= 2 && tokens.get(endIndex - 1).type() == FrogletTokenTypes.DOT) {
                String receiverType = inferExpressionType(tokens, endIndex - 2, symbols);
                return memberReturnType(receiverType, token.text());
            }
            ValueSymbol value = symbols.visibleValues().get(token.text());
            return value == null ? ANY : value.typeName();
        }
        return ANY;
    }

    private static boolean isRealTimeContext(List<Token> tokens, int caretOffset) {
        Deque<Boolean> scopes = new ArrayDeque<>();
        scopes.push(false);
        Boolean pendingEventContext = null;
        for (int index = 0; index < tokens.size() && tokens.get(index).start() < caretOffset; index++) {
            Token token = tokens.get(index);
            if (token.text().equals("on") && index + 3 < tokens.size()) {
                boolean gameEvent = tokens.get(index + 1).text().equals("game") &&
                    tokens.get(index + 2).type() == FrogletTokenTypes.DOT;
                String eventName = gameEvent ? tokens.get(index + 3).text() : "";
                pendingEventContext = eventName.equals("update") || eventName.equals("fixedUpdate");
            } else if (token.text().equals("fun")) {
                pendingEventContext = false;
            }

            if (token.type() == FrogletTokenTypes.LEFT_BRACE) {
                scopes.push(pendingEventContext == null ? scopes.peek() : pendingEventContext);
                pendingEventContext = null;
            } else if (token.type() == FrogletTokenTypes.RIGHT_BRACE && scopes.size() > 1) {
                scopes.pop();
            }
        }
        return scopes.peek();
    }

    private static ParameterParse parseParameters(List<Token> tokens, int openParenthesisIndex) {
        List<ValueSymbol> parameters = new ArrayList<>();
        int cursor = openParenthesisIndex + 1;
        while (cursor < tokens.size() && tokens.get(cursor).type() != FrogletTokenTypes.RIGHT_PARENTHESIS) {
            Token token = tokens.get(cursor);
            if (!isIdentifier(token)) {
                cursor++;
                continue;
            }
            String typeName = ANY;
            boolean declaredType = false;
            if (cursor + 2 < tokens.size() && tokens.get(cursor + 1).type() == FrogletTokenTypes.COLON &&
                isIdentifier(tokens.get(cursor + 2))) {
                typeName = tokens.get(cursor + 2).text();
                declaredType = true;
                cursor += 2;
            }
            parameters.add(new ValueSymbol(token.text(), typeName, declaredType));
            cursor++;
            while (cursor < tokens.size() && tokens.get(cursor).type() != FrogletTokenTypes.COMMA &&
                tokens.get(cursor).type() != FrogletTokenTypes.RIGHT_PARENTHESIS) {
                cursor++;
            }
            if (cursor < tokens.size() && tokens.get(cursor).type() == FrogletTokenTypes.COMMA) {
                cursor++;
            }
        }
        return new ParameterParse(parameters, cursor);
    }

    private static String callableReturnType(String name, Map<String, FunctionSymbol> functions) {
        FunctionSymbol function = functions.get(name);
        if (function != null) {
            return function.returnType();
        }
        for (FrogletGeneratedSyntax.NativeSymbol symbol : FrogletGeneratedSyntax.NATIVE_SYMBOLS) {
            if (symbol.name().equals(name)) {
                return symbol.returnType();
            }
        }
        return ANY;
    }

    private static String memberReturnType(String receiverType, String memberName) {
        for (FrogletGeneratedSyntax.TypeMember member : FrogletGeneratedSyntax.TYPE_MEMBERS) {
            if (member.type().equals(receiverType) && member.name().equals(memberName)) {
                return member.returnType();
            }
        }
        return ANY;
    }

    private static int matchingOpenParenthesis(List<Token> tokens, int closeIndex) {
        int depth = 0;
        for (int index = closeIndex; index >= 0; index--) {
            if (tokens.get(index).type() == FrogletTokenTypes.RIGHT_PARENTHESIS) {
                depth++;
            } else if (tokens.get(index).type() == FrogletTokenTypes.LEFT_PARENTHESIS && --depth == 0) {
                return index;
            }
        }
        return -1;
    }

    private static int findNext(List<Token> tokens, int start, IElementType type) {
        for (int index = start; index < tokens.size(); index++) {
            if (tokens.get(index).type() == type) {
                return index;
            }
            if (tokens.get(index).type() == FrogletTokenTypes.LEFT_BRACE) {
                return -1;
            }
        }
        return -1;
    }

    private static String formatParameters(List<ValueSymbol> parameters) {
        return String.join(", ", parameters.stream()
            .map(parameter -> parameter.name() + ": " + parameter.typeName())
            .toList());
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
                tokens.add(new Token(
                    type,
                    source.subSequence(lexer.getTokenStart(), lexer.getTokenEnd()).toString(),
                    lexer.getTokenStart(),
                    lexer.getTokenEnd()
                ));
            }
            lexer.advance();
        }
        return tokens;
    }

    record Symbols(
        Map<String, FunctionSymbol> functions,
        Map<String, ValueSymbol> visibleValues,
        boolean realTimeContext
    ) {
    }

    record FunctionSymbol(String name, List<ValueSymbol> parameters, String returnType, String signature) {
    }

    record ValueSymbol(String name, String typeName, boolean declaredType) {
    }

    private record ParameterParse(List<ValueSymbol> values, int closeParenthesisIndex) {
    }

    private record Token(IElementType type, String text, int start, int end) {
    }
}
