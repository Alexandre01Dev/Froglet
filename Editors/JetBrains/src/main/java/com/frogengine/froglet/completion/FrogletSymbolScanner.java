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
import java.util.Set;

public final class FrogletSymbolScanner {
    private static final String ANY = "Any";

    private FrogletSymbolScanner() {
    }

    public static Symbols scan(CharSequence source, int caretOffset) {
        return scan(source, caretOffset, Map.of());
    }

    public static Symbols scan(
        CharSequence source,
        int caretOffset,
        Map<String, FunctionSymbol> importedFunctions
    ) {
        List<Token> tokens = lex(source);
        Map<String, FunctionSymbol> functions = collectFunctions(tokens);
        importedFunctions.forEach(functions::putIfAbsent);
        Map<String, List<ValueSymbol>> eventContracts = collectEventContracts(tokens);
        Map<String, ValueSymbol> visibleValues = collectVisibleValues(tokens, functions, caretOffset, eventContracts);
        boolean realTimeContext = isRealTimeContext(tokens, caretOffset);
        return new Symbols(functions, visibleValues, realTimeContext);
    }

    static String inferReceiverType(CharSequence source, int caretOffset, Symbols symbols) {
        List<Token> tokens = lex(source.subSequence(0, Math.min(caretOffset, source.length())));
        int dotIndex = -1;
        for (int index = tokens.size() - 1; index >= 0; index--) {
            if (tokens.get(index).type() == FrogletTokenTypes.DOT || tokens.get(index).text().equals("?.")) {
                dotIndex = index;
                break;
            }
        }
        return dotIndex <= 0 ? ANY : inferExpressionType(tokens, dotIndex - 1, symbols);
    }

    public static String inferTypeAt(CharSequence source, int endOffset, Symbols symbols) {
        int safeEnd = Math.max(0, Math.min(endOffset, source.length()));
        List<Token> tokens = lex(source.subSequence(0, safeEnd));
        return inferExpressionType(tokens, tokens.size() - 1, symbols);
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
            if (cursor < tokens.size() && tokens.get(cursor).type() == FrogletTokenTypes.COLON) {
                TypeParse type = parseTypeReference(tokens, cursor + 1);
                if (type != null) returnType = type.name();
            }
            String signature = name + "(" + formatParameters(parameters.values()) + "): " + returnType;
            functions.putIfAbsent(name, new FunctionSymbol(name, parameters.values(), returnType, signature));
        }
        return functions;
    }

    private static Map<String, List<ValueSymbol>> collectEventContracts(List<Token> tokens) {
        Map<String, List<ValueSymbol>> contracts = new LinkedHashMap<>();
        for (int index = 0; index + 2 < tokens.size(); index++) {
            if (!tokens.get(index).text().equals("event") || !isIdentifier(tokens.get(index + 1)) ||
                tokens.get(index + 2).type() != FrogletTokenTypes.LEFT_PARENTHESIS) continue;
            ParameterParse parameters = parseParameters(tokens, index + 2);
            contracts.putIfAbsent(tokens.get(index + 1).text(), parameters.values());
        }
        return contracts;
    }

    private static String qualifiedName(List<Token> tokens, int start, int openParenthesis) {
        List<String> parts = new ArrayList<>();
        for (int index = start; index < openParenthesis; index++) {
            if (isIdentifier(tokens.get(index))) parts.add(tokens.get(index).text());
        }
        return String.join(".", parts);
    }

    private static Map<String, ValueSymbol> collectVisibleValues(
        List<Token> tokens,
        Map<String, FunctionSymbol> functions,
        int caretOffset,
        Map<String, List<ValueSymbol>> eventContracts
    ) {
        Deque<Map<String, ValueSymbol>> scopes = new ArrayDeque<>();
        scopes.push(new LinkedHashMap<>());
        List<ValueSymbol> pendingParameters = List.of();
        Map<Integer, ValueSymbol> loopBindings = new LinkedHashMap<>();
        Map<Integer, ValueSymbol> usingBindings = new LinkedHashMap<>();

        for (int index = 0; index < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (token.start() >= caretOffset) {
                break;
            }

            if ((token.text().equals("fun") || token.text().equals("on") || token.text().equals("init") ||
                token.text().equals("catch")) &&
                index + 1 < tokens.size()) {
                int openParenthesis = findNext(tokens, index + 1, FrogletTokenTypes.LEFT_PARENTHESIS);
                if (openParenthesis >= 0) {
                    pendingParameters = parseParameters(tokens, openParenthesis).values();
                    if (token.text().equals("on")) {
                        String eventName = qualifiedName(tokens, index + 1, openParenthesis);
                        List<ValueSymbol> contract = eventContracts.get(eventName);
                        if (contract == null && eventName.contains(".")) {
                            contract = eventContracts.get(eventName.substring(eventName.lastIndexOf('.') + 1));
                        }
                        if (contract != null) {
                            List<ValueSymbol> inferred = new ArrayList<>();
                            for (int parameterIndex = 0; parameterIndex < pendingParameters.size(); parameterIndex++) {
                                ValueSymbol parameter = pendingParameters.get(parameterIndex);
                                ValueSymbol expected = parameterIndex < contract.size() ? contract.get(parameterIndex) : null;
                                inferred.add(expected == null || !parameter.declaredType() ?
                                    new ValueSymbol(parameter.name(), expected == null ? parameter.typeName() : expected.typeName(),
                                        expected != null || parameter.declaredType(), parameter.readOnly(), parameter.reference()) : parameter);
                            }
                            pendingParameters = inferred;
                        }
                    }
                }
            }

            if (token.type() == FrogletTokenTypes.FOR_KEYWORD && index + 4 < tokens.size() &&
                tokens.get(index + 1).type() == FrogletTokenTypes.LEFT_PARENTHESIS &&
                isIdentifier(tokens.get(index + 2)) && tokens.get(index + 3).type() == FrogletTokenTypes.IN_KEYWORD) {
                int close = matchingClose(tokens, index + 1,
                    FrogletTokenTypes.LEFT_PARENTHESIS, FrogletTokenTypes.RIGHT_PARENTHESIS);
                if (close > index + 4 && close + 1 < tokens.size() &&
                    tokens.get(close + 1).type() == FrogletTokenTypes.LEFT_BRACE) {
                    String itemType = containsTopLevel(tokens, index + 4, close, FrogletTokenTypes.DOT_DOT)
                        ? "Int"
                        : collectionItemType(tokens, index + 4, close, scopes, functions);
                    Token identifier = tokens.get(index + 2);
                    loopBindings.put(close + 1,
                        new ValueSymbol(identifier.text(), itemType, !itemType.equals(ANY), false));
                }
            }

            if ((token.text().equals("if") || token.text().equals("while")) && index + 1 < tokens.size() &&
                tokens.get(index + 1).type() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                int close = matchingClose(tokens, index + 1,
                    FrogletTokenTypes.LEFT_PARENTHESIS, FrogletTokenTypes.RIGHT_PARENTHESIS);
                int openBlock = close >= 0 && close + 1 < tokens.size() &&
                    tokens.get(close + 1).type() == FrogletTokenTypes.LEFT_BRACE ? close + 1 : -1;
                int isIndex = -1;
                for (int cursor = index + 2; cursor >= index + 2 && cursor < close; cursor++) {
                    if (tokens.get(cursor).text().equals("is")) { isIndex = cursor; break; }
                }
                if (openBlock >= 0 && isIndex >= 0 && isIdentifierAt(tokens, isIndex + 1) &&
                    isIdentifierAt(tokens, isIndex + 2)) {
                    List<ValueSymbol> narrowed = new ArrayList<>(pendingParameters);
                    narrowed.add(new ValueSymbol(tokens.get(isIndex + 2).text(), tokens.get(isIndex + 1).text(), true, false));
                    pendingParameters = narrowed;
                } else if (openBlock >= 0 && isIdentifierAt(tokens, index + 2) && index + 4 < tokens.size() &&
                    tokens.get(index + 3).text().equals("!=") && tokens.get(index + 4).text().equals("null")) {
                    ValueSymbol original = visibleValues(scopes).get(tokens.get(index + 2).text());
                    if (original != null && original.typeName().endsWith("?")) {
                        List<ValueSymbol> narrowed = new ArrayList<>(pendingParameters);
                        narrowed.add(new ValueSymbol(original.name(), original.typeName().substring(0,
                            original.typeName().length() - 1), original.declaredType(), original.readOnly(),
                            original.reference()));
                        pendingParameters = narrowed;
                    }
                }
            }

            if (token.text().equals("using")) {
                VariableParse declaration = parseVariable(tokens, index + 1, functions);
                int block = declaration == null ? -1 : findNext(tokens, declaration.nameIndex() + 1,
                    FrogletTokenTypes.LEFT_BRACE);
                if (declaration != null && block >= 0) {
                    String typeName = declaration.typeName();
                    if ((!declaration.declaredType() || declaration.typeName().equals("List")) &&
                        declaration.initializerIndex() < tokens.size()) {
                        typeName = inferInitializerType(tokens, declaration.initializerIndex(), scopes, functions);
                    }
                    Token identifier = tokens.get(declaration.nameIndex());
                    usingBindings.put(block, new ValueSymbol(identifier.text(), typeName,
                        declaration.declaredType(), declaration.readOnly(), declaration.reference(), true));
                    index = block - 1;
                    continue;
                }
            }

            if (token.type() == FrogletTokenTypes.LEFT_BRACE) {
                Map<String, ValueSymbol> scope = new LinkedHashMap<>();
                for (ValueSymbol parameter : pendingParameters) {
                    scope.put(parameter.name(), parameter);
                }
                ValueSymbol loopBinding = loopBindings.get(index);
                if (loopBinding != null) {
                    scope.put(loopBinding.name(), loopBinding);
                }
                ValueSymbol usingBinding = usingBindings.get(index);
                if (usingBinding != null) {
                    scope.put(usingBinding.name(), usingBinding);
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

            VariableParse declaration = parseVariable(tokens, index, functions);
            if (declaration != null) {
                String typeName = declaration.typeName();
                if ((!declaration.declaredType() || declaration.typeName().equals("List")) &&
                    declaration.initializerIndex() < tokens.size()) {
                    String inferred = inferInitializerType(tokens, declaration.initializerIndex(), scopes, functions);
                    typeName = declaration.typeName().equals("List") && !isListType(inferred)
                        ? "List<Any>"
                        : inferred;
                }
                Token identifier = tokens.get(declaration.nameIndex());
                scopes.peek().put(
                    identifier.text(),
                    new ValueSymbol(identifier.text(), typeName, declaration.declaredType(), declaration.readOnly(),
                        declaration.reference())
                );
                index = declaration.nameIndex();
            }
        }

        Map<String, ValueSymbol> visible = new LinkedHashMap<>();
        Iterator<Map<String, ValueSymbol>> iterator = scopes.descendingIterator();
        while (iterator.hasNext()) {
            visible.putAll(iterator.next());
        }
        return visible;
    }

    private static boolean containsTopLevel(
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
            if (parentheses == 0 && brackets == 0 && braces == 0 && type == expected) return true;
            if (type == FrogletTokenTypes.LEFT_PARENTHESIS) parentheses++;
            else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS) parentheses--;
            else if (type == FrogletTokenTypes.LEFT_BRACKET) brackets++;
            else if (type == FrogletTokenTypes.RIGHT_BRACKET) brackets--;
            else if (type == FrogletTokenTypes.LEFT_BRACE) braces++;
            else if (type == FrogletTokenTypes.RIGHT_BRACE) braces--;
        }
        return false;
    }

    private static VariableParse parseVariable(
        List<Token> tokens,
        int index,
        Map<String, FunctionSymbol> functions
    ) {
        int cursor = index;
        boolean reference = tokens.get(cursor).text().equals("ref");
        if (reference && ++cursor >= tokens.size()) return null;
        boolean readOnly = tokens.get(cursor).text().equals("const");
        boolean modifier = tokens.get(cursor).text().equals("var") || readOnly;
        if (modifier && ++cursor >= tokens.size()) {
            return null;
        }
        if (!isIdentifier(tokens.get(cursor))) {
            return null;
        }

        TypeParse firstType = parseTypeReference(tokens, cursor);
        if (firstType != null && isIdentifierAt(tokens, firstType.nextIndex) &&
            declarationBoundary(tokens, firstType.nextIndex + 1)) {
            int equalsIndex = firstType.nextIndex + 1 < tokens.size() &&
                tokens.get(firstType.nextIndex + 1).text().equals("=")
                ? firstType.nextIndex + 1 : -1;
            return new VariableParse(
                firstType.nextIndex(), firstType.name(), true, readOnly,
                equalsIndex >= 0 ? equalsIndex + 1 : tokens.size(), reference);
        }
        if (!modifier && !reference) {
            return null;
        }

        int nameIndex = cursor;
        cursor++;
        if (cursor < tokens.size() && tokens.get(cursor).type() == FrogletTokenTypes.COLON) {
            TypeParse type = parseTypeReference(tokens, cursor + 1);
            if (type == null) return null;
            String typeName = type.name();
            cursor = type.nextIndex();
            return new VariableParse(
                nameIndex,
                typeName,
                true,
                readOnly,
                cursor < tokens.size() && tokens.get(cursor).text().equals("=") ? cursor + 1 : tokens.size(),
                reference
            );
        }
        return new VariableParse(
            nameIndex,
            ANY,
            false,
            readOnly,
            cursor < tokens.size() && tokens.get(cursor).text().equals("=") ? cursor + 1 : tokens.size(),
            reference
        );
    }

    private static String inferInitializerType(
        List<Token> tokens,
        int index,
        Deque<Map<String, ValueSymbol>> scopes,
        Map<String, FunctionSymbol> functions
    ) {
        return inferExpressionRange(
            tokens,
            index,
            initializerExpressionEnd(tokens, index),
            new Symbols(functions, visibleValues(scopes), false)
        );
    }

    private static String inferExpressionType(List<Token> tokens, int endIndex, Symbols symbols) {
        if (endIndex < 0 || endIndex >= tokens.size()) {
            return ANY;
        }
        return inferExpressionRange(tokens, expressionStart(tokens, endIndex), endIndex + 1, symbols);
    }

    private static String inferExpressionRange(List<Token> tokens, int start, int end, Symbols symbols) {
        if (start >= end) return ANY;
        while (tokens.get(start).type() == FrogletTokenTypes.LEFT_PARENTHESIS &&
            matchingClose(tokens, start, FrogletTokenTypes.LEFT_PARENTHESIS,
                FrogletTokenTypes.RIGHT_PARENTHESIS) == end - 1) {
            start++;
            end--;
        }
        int coalescing = findTopLevelCoalescingOperator(tokens, start, end);
        if (coalescing >= 0) {
            String left = inferExpressionRange(tokens, start, coalescing, symbols);
            String right = inferExpressionRange(tokens, coalescing + 1, end, symbols);
            if (left.equals(ANY)) return right.equals("Never") || right.equals(ANY) ? ANY : right;
            if (right.equals("Never")) return left.endsWith("?") ? left.substring(0, left.length() - 1) : left;
            return left.endsWith("?") ? left.substring(0, left.length() - 1) : ANY;
        }
        if (findTopLevelIsOperator(tokens, start, end) >= 0) {
            return "Bool";
        }
        if (tokens.get(start).text().equals("throw")) {
            return "Never";
        }
        int binary = findTopLevelArithmeticOperator(tokens, start, end);
        if (binary >= 0) {
            String left = inferExpressionRange(tokens, start, binary, symbols);
            String right = inferExpressionRange(tokens, binary + 1, end, symbols);
            if (tokens.get(binary).text().equals("+") && left.equals("String") && right.equals("String")) {
                return "String";
            }
            String promoted = FrogletNumericTypes.promote(left, right);
            return promoted == null ? ANY : promoted;
        }
        int endIndex = end - 1;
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
        if (token.type() == FrogletTokenTypes.RIGHT_BRACE &&
            tokens.get(start).type() == FrogletTokenTypes.LEFT_BRACE) {
            return "Map";
        }
        if (token.type() == FrogletTokenTypes.RIGHT_PARENTHESIS) {
            int openIndex = matchingOpenParenthesis(tokens, endIndex);
            TypeParse constructedType = openIndex >= 0 ? parseTypeReference(tokens, start) : null;
            if (constructedType != null && constructedType.nextIndex() == openIndex &&
                (isListType(constructedType.name()) || isMapType(constructedType.name()) ||
                    isOptionalType(constructedType.name()))) {
                return constructedType.name();
            }
            if (openIndex > 0 && isIdentifier(tokens.get(openIndex - 1))) {
                String targetName = tokens.get(openIndex - 1).text();
                if (openIndex >= 3 && (tokens.get(openIndex - 2).type() == FrogletTokenTypes.DOT ||
                    tokens.get(openIndex - 2).text().equals("?."))) {
                    String receiverType = inferExpressionRange(tokens, start, openIndex - 2, symbols);
                    String memberType = memberReturnType(receiverType, targetName);
                    return tokens.get(openIndex - 2).text().equals("?.") ? nullableMemberType(memberType) : memberType;
                }
                return callableReturnType(targetName, symbols.functions());
            }
        }
        if (token.type() == FrogletTokenTypes.RIGHT_BRACKET) {
            int openIndex = matchingOpen(tokens, endIndex,
                FrogletTokenTypes.LEFT_BRACKET, FrogletTokenTypes.RIGHT_BRACKET);
            if (openIndex >= 0 && isListLiteralOpen(tokens, openIndex)) {
                return inferListLiteralType(tokens, openIndex, endIndex, symbols);
            }
            if (openIndex > 0) {
                String receiverType = inferExpressionRange(tokens, start, openIndex, symbols);
                return containsTopLevel(tokens, openIndex + 1, endIndex, FrogletTokenTypes.COLON)
                    ? isListType(receiverType) ? receiverType : ANY
                    : isListType(receiverType) ? listElementType(receiverType)
                        : isMapType(receiverType) ? mapValueType(receiverType) : ANY;
            }
        }
        if (isIdentifier(token)) {
            if (endIndex >= 2 && (tokens.get(endIndex - 1).type() == FrogletTokenTypes.DOT ||
                tokens.get(endIndex - 1).text().equals("?."))) {
                String receiverType = inferExpressionRange(tokens, start, endIndex - 1, symbols);
                String memberType = memberReturnType(receiverType, token.text());
                return tokens.get(endIndex - 1).text().equals("?.") ? nullableMemberType(memberType) : memberType;
            }
            ValueSymbol value = symbols.visibleValues().get(token.text());
            return value == null ? ANY : value.typeName();
        }
        return ANY;
    }

    private static int initializerExpressionEnd(List<Token> tokens, int start) {
        Deque<IElementType> stack = new ArrayDeque<>();
        int index = start;
        for (; index < tokens.size(); index++) {
            IElementType type = tokens.get(index).type();
            if (type == FrogletTokenTypes.LEFT_PARENTHESIS || type == FrogletTokenTypes.LEFT_BRACKET ||
                type == FrogletTokenTypes.LEFT_BRACE) {
                stack.push(type);
            } else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS || type == FrogletTokenTypes.RIGHT_BRACKET ||
                type == FrogletTokenTypes.RIGHT_BRACE) {
                if (stack.isEmpty()) break;
                stack.pop();
            } else if (tokens.get(index).text().equals(";") && stack.isEmpty()) {
                break;
            }
        }
        return index;
    }

    private static int expressionStart(List<Token> tokens, int endIndex) {
        int depth = 0;
        for (int index = endIndex; index >= 0; index--) {
            IElementType type = tokens.get(index).type();
            if (type == FrogletTokenTypes.RIGHT_PARENTHESIS || type == FrogletTokenTypes.RIGHT_BRACKET ||
                type == FrogletTokenTypes.RIGHT_BRACE) {
                depth++;
            } else if (type == FrogletTokenTypes.LEFT_PARENTHESIS || type == FrogletTokenTypes.LEFT_BRACKET ||
                type == FrogletTokenTypes.LEFT_BRACE) {
                if (depth > 0) depth--;
                else return index + 1;
            } else if (depth == 0 && Set.of(";", "=", ",", "return", "in").contains(tokens.get(index).text())) {
                return index + 1;
            }
        }
        return 0;
    }

    private static int findTopLevelArithmeticOperator(List<Token> tokens, int start, int end) {
        for (Set<String> operators : List.of(Set.of("+", "-"), Set.of("*", "/", "%"))) {
            int depth = 0;
            int candidate = -1;
            for (int index = start; index < end; index++) {
                IElementType type = tokens.get(index).type();
                if (type == FrogletTokenTypes.LEFT_PARENTHESIS || type == FrogletTokenTypes.LEFT_BRACKET ||
                    type == FrogletTokenTypes.LEFT_BRACE) depth++;
                else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS || type == FrogletTokenTypes.RIGHT_BRACKET ||
                    type == FrogletTokenTypes.RIGHT_BRACE) depth--;
                else if (depth == 0 && operators.contains(tokens.get(index).text()) &&
                    !isUnaryInRange(tokens, index, start)) candidate = index;
            }
            if (candidate >= 0) return candidate;
        }
        return -1;
    }

    private static int findTopLevelCoalescingOperator(List<Token> tokens, int start, int end) {
        int depth = 0;
        for (int index = start; index < end; index++) {
            IElementType type = tokens.get(index).type();
            if (type == FrogletTokenTypes.LEFT_PARENTHESIS || type == FrogletTokenTypes.LEFT_BRACKET ||
                type == FrogletTokenTypes.LEFT_BRACE) depth++;
            else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS || type == FrogletTokenTypes.RIGHT_BRACKET ||
                type == FrogletTokenTypes.RIGHT_BRACE) depth--;
            else if (depth == 0 && tokens.get(index).text().equals("??")) return index;
        }
        return -1;
    }

    private static int findTopLevelIsOperator(List<Token> tokens, int start, int end) {
        int depth = 0;
        for (int index = start; index < end; index++) {
            IElementType type = tokens.get(index).type();
            if (type == FrogletTokenTypes.LEFT_PARENTHESIS || type == FrogletTokenTypes.LEFT_BRACKET ||
                type == FrogletTokenTypes.LEFT_BRACE) depth++;
            else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS || type == FrogletTokenTypes.RIGHT_BRACKET ||
                type == FrogletTokenTypes.RIGHT_BRACE) depth--;
            else if (depth == 0 && tokens.get(index).text().equals("is")) return index;
        }
        return -1;
    }

    private static boolean isUnaryInRange(List<Token> tokens, int index, int start) {
        if (index == start) return true;
        return Set.of("(", "[", "{", "=", ",", ":", "return", "in", "+", "-", "*", "/", "%")
            .contains(tokens.get(index - 1).text());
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
            boolean reference = tokens.get(cursor).type() == FrogletTokenTypes.REF_KEYWORD;
            if (reference) cursor++;
            if (cursor >= tokens.size()) break;
            Token token = tokens.get(cursor);
            if (!isIdentifier(token)) {
                cursor++;
                continue;
            }
            String typeName = ANY;
            boolean declaredType = false;
            if (cursor + 1 < tokens.size() && tokens.get(cursor + 1).type() == FrogletTokenTypes.COLON) {
                TypeParse type = parseTypeReference(tokens, cursor + 2);
                if (type != null) {
                    typeName = type.name();
                    cursor = type.nextIndex() - 1;
                }
                declaredType = true;
            }
            parameters.add(new ValueSymbol(token.text(), typeName, declaredType, false, reference));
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
        String runtimeType = runtimeType(receiverType);
        for (FrogletGeneratedSyntax.TypeMember member : FrogletGeneratedSyntax.TYPE_MEMBERS) {
            if (member.type().equals(runtimeType) && member.name().equals(memberName)) {
                return substituteGeneric(member.returnType(), receiverType);
            }
        }
        if (isOptionalType(receiverType)) {
            String valueType = optionalValueType(receiverType);
            if (memberName.equals("hasValue")) return "Bool";
            if (memberName.equals("value") || memberName.equals("orElse")) return valueType;
        }
        if (isMapType(receiverType)) {
            if (memberName.equals("length")) return "Int";
            if (memberName.equals("containsKey")) return "Bool";
            if (memberName.equals("get")) return mapValueType(receiverType) + "?";
            if (memberName.equals("set")) return mapValueType(receiverType);
            if (memberName.equals("remove")) return "Bool";
            if (memberName.equals("clear")) return "Void";
        }
        return ANY;
    }

    private static String nullableMemberType(String typeName) {
        return typeName.equals(ANY) || typeName.equals("Void") || typeName.endsWith("?") ? typeName : typeName + "?";
    }

    private static String collectionItemType(
        List<Token> tokens,
        int start,
        int end,
        Deque<Map<String, ValueSymbol>> scopes,
        Map<String, FunctionSymbol> functions
    ) {
        Map<String, ValueSymbol> values = visibleValues(scopes);
        String collectionType;
        if (end - start == 1 && isIdentifier(tokens.get(start))) {
            ValueSymbol value = values.get(tokens.get(start).text());
            collectionType = value == null ? ANY : value.typeName();
        } else if (tokens.get(start).type() == FrogletTokenTypes.LEFT_BRACKET) {
            collectionType = inferListLiteralType(tokens, start, end - 1,
                new Symbols(functions, values, false));
        } else {
            collectionType = ANY;
        }
        if (isListType(collectionType)) return listElementType(collectionType);
        if (isMapType(collectionType)) return mapKeyType(collectionType);
        return ANY;
    }

    private static Map<String, ValueSymbol> visibleValues(Deque<Map<String, ValueSymbol>> scopes) {
        Map<String, ValueSymbol> visible = new LinkedHashMap<>();
        Iterator<Map<String, ValueSymbol>> iterator = scopes.descendingIterator();
        while (iterator.hasNext()) visible.putAll(iterator.next());
        return visible;
    }

    private static String inferListLiteralType(
        List<Token> tokens,
        int openIndex,
        int closeIndex,
        Symbols symbols
    ) {
        String elementType = null;
        int start = openIndex + 1;
        int parentheses = 0;
        int brackets = 0;
        int braces = 0;
        for (int index = start; index <= closeIndex; index++) {
            IElementType type = index < closeIndex ? tokens.get(index).type() : null;
            boolean separator = index == closeIndex || type == FrogletTokenTypes.COMMA &&
                parentheses == 0 && brackets == 0 && braces == 0;
            if (separator) {
                if (start < index) {
                    String current = inferExpressionRange(tokens, start, index, symbols);
                    elementType = elementType == null ? current : commonListElementType(elementType, current);
                }
                start = index + 1;
                continue;
            }
            if (type == FrogletTokenTypes.LEFT_PARENTHESIS) parentheses++;
            else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS) parentheses--;
            else if (type == FrogletTokenTypes.LEFT_BRACKET) brackets++;
            else if (type == FrogletTokenTypes.RIGHT_BRACKET) brackets--;
            else if (type == FrogletTokenTypes.LEFT_BRACE) braces++;
            else if (type == FrogletTokenTypes.RIGHT_BRACE) braces--;
        }
        return "List<" + (elementType == null ? ANY : elementType) + ">";
    }

    private static String commonListElementType(String left, String right) {
        if (left.equals(right)) return left;
        if (left.equals(ANY) || right.equals(ANY)) return ANY;
        String promoted = FrogletNumericTypes.promote(left, right);
        return promoted == null ? ANY : promoted;
    }

    public static boolean isListType(String type) {
        String base = withoutNullable(type);
        return base.equals("List") || base.startsWith("List<") && base.endsWith(">");
    }

    public static boolean isMapType(String type) {
        String base = withoutNullable(type);
        return base.equals("Map") || base.startsWith("Map<") && base.endsWith(">");
    }

    public static String mapKeyType(String type) {
        return genericArguments(type).stream().findFirst().orElse(ANY);
    }

    public static String mapValueType(String type) {
        List<String> arguments = genericArguments(type);
        return arguments.size() > 1 ? arguments.get(1) : ANY;
    }

    public static boolean isOptionalType(String type) {
        String base = withoutNullable(type);
        return base.startsWith("Optional<") && base.endsWith(">");
    }

    public static String optionalValueType(String type) {
        return genericArguments(type).stream().findFirst().orElse(ANY);
    }

    private static String substituteGeneric(String value, String receiverType) {
        String result = value;
        if (isListType(receiverType)) result = result.replace("T", listElementType(receiverType));
        if (isMapType(receiverType)) result = result.replace("K", mapKeyType(receiverType)).replace("V", mapValueType(receiverType));
        if (isOptionalType(receiverType)) result = result.replace("T", optionalValueType(receiverType));
        return result;
    }

    private static List<String> genericArguments(String type) {
        String base = withoutNullable(type);
        int open = base.indexOf('<');
        if (open < 0 || !base.endsWith(">")) return List.of();
        String inner = base.substring(open + 1, base.length() - 1);
        List<String> result = new ArrayList<>();
        int depth = 0;
        int start = 0;
        for (int index = 0; index < inner.length(); index++) {
            char current = inner.charAt(index);
            if (current == '<') depth++;
            else if (current == '>') depth--;
            else if (current == ',' && depth == 0) {
                result.add(inner.substring(start, index).strip());
                start = index + 1;
            }
        }
        if (!inner.isBlank()) result.add(inner.substring(start).strip());
        return result;
    }

    public static String listElementType(String type) {
        String base = withoutNullable(type);
        return base.startsWith("List<") && base.endsWith(">")
            ? base.substring(5, base.length() - 1).strip()
            : ANY;
    }

    public static String runtimeType(String type) {
        String base = withoutNullable(type);
        return isListType(base) ? "List" : isMapType(base) ? "Map" : isOptionalType(base) ? "Optional" : base;
    }

    private static TypeParse parseTypeReference(List<Token> tokens, int index) {
        if (index < 0 || index >= tokens.size() || !isIdentifier(tokens.get(index))) return null;
        StringBuilder name = new StringBuilder(tokens.get(index).text());
        int cursor = index + 1;
        boolean nestedInvalid = false;
        while (cursor + 1 < tokens.size() && tokens.get(cursor).type() == FrogletTokenTypes.DOT &&
            isIdentifier(tokens.get(cursor + 1))) {
            name.append('.').append(tokens.get(cursor + 1).text());
            cursor += 2;
        }
        if (cursor < tokens.size() && tokens.get(cursor).text().equals("<")) {
            name.append('<');
            cursor++;
            boolean first = true;
            while (cursor < tokens.size() && !tokens.get(cursor).text().equals(">")) {
                TypeParse argument = parseTypeReference(tokens, cursor);
                if (argument == null) return null;
                if (!first) name.append(", ");
                name.append(argument.name());
                nestedInvalid |= argument.invalid();
                cursor = argument.nextIndex();
                first = false;
                if (cursor < tokens.size() && tokens.get(cursor).type() == FrogletTokenTypes.COMMA) cursor++;
                else break;
            }
            if (cursor >= tokens.size() || !tokens.get(cursor).text().equals(">")) return null;
            name.append('>');
            cursor++;
        }
        boolean nullable = false;
        if (cursor < tokens.size() && tokens.get(cursor).type() == FrogletTokenTypes.QUESTION) {
            nullable = true;
            name.append('?');
            cursor++;
            if (cursor < tokens.size() && tokens.get(cursor).type() == FrogletTokenTypes.QUESTION) {
                name.append('?');
                cursor++;
            }
        }
        String parsedName = name.toString();
        boolean invalid = nestedInvalid || parsedName.endsWith("??") || parsedName.equals("Null?") ||
            parsedName.equals("Void?") || parsedName.equals("var?");
        return new TypeParse(parsedName, cursor, invalid);
    }

    private static String withoutNullable(String type) {
        return type != null && type.endsWith("?") ? type.substring(0, type.length() - 1) : type;
    }

    private static boolean isIdentifierAt(List<Token> tokens, int index) {
        return index >= 0 && index < tokens.size() && isIdentifier(tokens.get(index));
    }

    private static boolean declarationBoundary(List<Token> tokens, int index) {
        return index >= tokens.size() || Set.of("=", ";", "}").contains(tokens.get(index).text());
    }

    private static boolean isListLiteralOpen(List<Token> tokens, int index) {
        if (index == 0) return true;
        String previous = tokens.get(index - 1).text();
        return List.of("=", "(", "[", "{", ",", ":", "return", "in").contains(previous);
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

    private static int matchingOpen(
        List<Token> tokens,
        int closeIndex,
        IElementType openType,
        IElementType closeType
    ) {
        int depth = 0;
        for (int index = closeIndex; index >= 0; index--) {
            if (tokens.get(index).type() == closeType) depth++;
            else if (tokens.get(index).type() == openType && --depth == 0) return index;
        }
        return -1;
    }

    private static int matchingClose(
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
            .map(parameter -> (parameter.reference() ? "ref " : "") + parameter.name() + ": " +
                parameter.typeName())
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

    public record Symbols(
        Map<String, FunctionSymbol> functions,
        Map<String, ValueSymbol> visibleValues,
        boolean realTimeContext
    ) {
    }

    public record FunctionSymbol(String name, List<ValueSymbol> parameters, String returnType, String signature) {
    }

    public record ValueSymbol(
        String name,
        String typeName,
        boolean declaredType,
        boolean readOnly,
        boolean reference,
        boolean usingResource
    ) {
        public ValueSymbol(String name, String typeName, boolean declaredType, boolean readOnly) {
            this(name, typeName, declaredType, readOnly, false, false);
        }

        public ValueSymbol(String name, String typeName, boolean declaredType, boolean readOnly, boolean reference) {
            this(name, typeName, declaredType, readOnly, reference, false);
        }
    }

    private record ParameterParse(List<ValueSymbol> values, int closeParenthesisIndex) {
    }

    private record TypeParse(String name, int nextIndex, boolean invalid) {
    }

    private record Token(IElementType type, String text, int start, int end) {
    }

    private record VariableParse(
        int nameIndex,
        String typeName,
        boolean declaredType,
        boolean readOnly,
        int initializerIndex,
        boolean reference
    ) {
    }
}
