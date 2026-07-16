package com.frogengine.froglet.completion;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;

import java.util.ArrayList;
import java.util.List;
import java.util.Set;

public final class FrogletTypeAnalyzer {
    private static final Set<String> NUMERIC_OPERATORS = Set.of("-", "*", "/", "%", "<", "<=", ">", ">=");

    private FrogletTypeAnalyzer() {
    }

    public static @NotNull List<Issue> analyze(@NotNull CharSequence source) {
        List<Token> tokens = lex(source);
        List<Issue> issues = new ArrayList<>(nullableAndInitializerIssues(tokens));
        issues.addAll(genericShapeIssues(tokens));
        issues.addAll(nullCoalescingIssues(tokens, source));
        issues.addAll(usingIssues(tokens));
        issues.addAll(errorHandlingIssues(tokens));
        issues.addAll(isExpressionIssues(tokens));
        issues.addAll(safeMemberIssues(tokens, source));
        issues.addAll(deferInTryIssues(tokens));
        issues.addAll(assignmentIssues(tokens, source));
        issues.addAll(numericLiteralRangeIssues(tokens));
        issues.addAll(referenceIssues(tokens, source));
        issues.addAll(staticMemberIssues(tokens));
        for (int index = 1; index + 1 < tokens.size(); index++) {
            Token operator = tokens.get(index);
            if (!NUMERIC_OPERATORS.contains(operator.text()) && !operator.text().equals("+")) continue;
            if ((operator.text().equals("<") || operator.text().equals(">")) &&
                isListTypeAngle(tokens, index)) continue;
            Token left = tokens.get(index - 1);
            Token right = tokens.get(index + 1);
            if (isUnary(tokens, index)) continue;

            FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, operator.start());
            String leftType = operandType(tokens, index - 1, symbols, source);
            String rightType = operandType(tokens, index + 1, symbols, source);
            if (leftType == null || rightType == null) continue;
            if (leftType.equals("Any") || rightType.equals("Any")) continue;

            boolean valid = operator.text().equals("+")
                ? bothNumeric(leftType, rightType) || leftType.equals("String") && rightType.equals("String")
                : bothNumeric(leftType, rightType);
            if (!valid) {
                String message = operator.text().equals("+")
                    ? "Operator '+' requires two numbers or two Strings, but found '" + leftType + "' and '" +
                        rightType + "'."
                    : "Operator '" + operator.text() + "' requires numeric operands, but found '" + leftType +
                        "' and '" + rightType + "'.";
                issues.add(new Issue(
                    "FLET1224",
                    new TextRange(left.start(), right.end()),
                    message,
                    false
                ));
            }
        }
        for (int index = 0; index + 1 < tokens.size(); index++) {
            Token operator = tokens.get(index);
            if (!operator.text().equals("-") || !isUnary(tokens, index)) continue;

            Token operand = tokens.get(index + 1);
            FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, operator.start());
            String operandType = operandType(tokens, index + 1, symbols, source);
            if (operandType == null) continue;
            if (operandType.equals("Any")) {
                continue;
            } else if (FrogletNumericTypes.isUnsignedInteger(operandType)) {
                issues.add(new Issue(
                    "FLET1224",
                    operand.range(),
                    "Unary '-' cannot be applied to unsigned type '" + operandType + "'.",
                    false
                ));
            } else if (!FrogletNumericTypes.isNumeric(operandType)) {
                issues.add(new Issue(
                    "FLET1224",
                    operand.range(),
                    "Unary '-' requires a numeric operand, but found '" + operandType + "'.",
                    false
                ));
            }
        }
        return List.copyOf(issues);
    }

    private static List<Issue> genericShapeIssues(List<Token> tokens) {
        List<Issue> issues = new ArrayList<>();
        for (int index = 0; index + 2 < tokens.size(); index++) {
            Token base = tokens.get(index);
            if (!isIdentifier(base) || !tokens.get(index + 1).text().equals("<")) continue;
            int close = matchingAngle(tokens, index + 1);
            if (close < 0) continue;
            List<String> arguments = genericArguments(tokens, index + 2, close);
            boolean validBase = Set.of("List", "Map", "Optional").contains(base.text());
            int expected = base.text().equals("Map") ? 2 : 1;
            boolean valid = validBase && arguments.size() == expected && arguments.stream().allMatch(FrogletTypeAnalyzer::validGenericArgument);
            if (base.text().equals("Optional") && !arguments.isEmpty()) {
                String value = arguments.get(0);
                valid &= !value.endsWith("?") && !value.startsWith("Optional<") &&
                    !Set.of("Null", "Void", "Never").contains(value);
                if (close + 1 < tokens.size() && tokens.get(close + 1).text().equals("?")) valid = false;
            }
            if (!valid) {
                issues.add(new Issue("FLET1225", new TextRange(base.start(), tokens.get(close).end()),
                    "Generic type arguments do not match the supported List<T>, Map<K,V>, or Optional<T> shape.", false));
            }
            index = close;
        }
        return issues;
    }

    private static boolean validGenericArgument(String argument) {
        if (!argument.contains("<")) return !argument.isBlank();
        int open = argument.indexOf('<');
        if (!argument.endsWith(">")) return false;
        String base = argument.substring(0, open);
        return Set.of("List", "Map", "Optional").contains(base);
    }

    private static List<String> genericArguments(List<Token> tokens, int start, int end) {
        List<String> result = new ArrayList<>();
        int depth = 0;
        int rangeStart = start;
        for (int index = start; index < end; index++) {
            if (tokens.get(index).text().equals("<")) depth++;
            else if (tokens.get(index).text().equals(">")) depth--;
            else if (tokens.get(index).text().equals(",") && depth == 0) {
                result.add(joinTokenText(tokens, rangeStart, index));
                rangeStart = index + 1;
            }
        }
        if (rangeStart < end) result.add(joinTokenText(tokens, rangeStart, end));
        return result;
    }

    private static String joinTokenText(List<Token> tokens, int start, int end) {
        StringBuilder result = new StringBuilder();
        for (int index = start; index < end; index++) result.append(tokens.get(index).text());
        return result.toString();
    }

    private static List<Issue> staticMemberIssues(List<Token> tokens) {
        java.util.Map<String, java.util.Set<String>> staticMembers = new java.util.HashMap<>();
        java.util.Set<String> types = new java.util.HashSet<>();
        for (int index = 0; index + 1 < tokens.size(); index++) {
            if (!(tokens.get(index).text().equals("class") || tokens.get(index).text().equals("struct")) ||
                !isIdentifier(tokens.get(index + 1))) continue;
            String typeName = tokens.get(index + 1).text();
            types.add(typeName);
            int end = tokens.size();
            int depth = 0;
            for (int cursor = index + 2; cursor < tokens.size(); cursor++) {
                if (tokens.get(cursor).type() == FrogletTokenTypes.LEFT_BRACE) depth++;
                if (tokens.get(cursor).type() == FrogletTokenTypes.RIGHT_BRACE && --depth <= 0) {
                    end = cursor;
                    break;
                }
            }
            java.util.Set<String> members = staticMembers.computeIfAbsent(typeName, ignored -> new java.util.HashSet<>());
            for (int cursor = index + 2; cursor < end; cursor++) {
                if (!tokens.get(cursor).text().equals("static")) continue;
                int name = cursor + 1;
                if (name < end && Set.of("var", "const", "private", "readonly").contains(tokens.get(name).text())) name++;
                if (name < end && tokens.get(name).text().equals("fun")) name++;
                if (name < end && isIdentifier(tokens.get(name))) members.add(tokens.get(name).text());
            }
        }
        List<Issue> issues = new ArrayList<>();
        for (int index = 0; index + 2 < tokens.size(); index++) {
            if (!isIdentifier(tokens.get(index)) || tokens.get(index + 1).type() != FrogletTokenTypes.DOT ||
                !isIdentifier(tokens.get(index + 2)) || !types.contains(tokens.get(index).text())) continue;
            String typeName = tokens.get(index).text();
            if (!staticMembers.getOrDefault(typeName, Set.of()).contains(tokens.get(index + 2).text())) {
                issues.add(new Issue("FLET1438", tokens.get(index + 2).range(),
                    "Type '" + typeName + "' does not expose the requested static member.", false));
            }
        }
        return issues;
    }

    private static List<Issue> nullableAndInitializerIssues(List<Token> tokens) {
        List<Issue> issues = new ArrayList<>();
        for (int index = 0; index < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (token.type() != FrogletTokenTypes.QUESTION) continue;
            Token previous = index == 0 ? null : tokens.get(index - 1);
            Token next = index + 1 < tokens.size() ? tokens.get(index + 1) : null;
            if (next != null && next.type() == FrogletTokenTypes.QUESTION ||
                previous != null && Set.of("Null", "Void", "var").contains(previous.text())) {
                int end = next != null && next.type() == FrogletTokenTypes.QUESTION ? next.end() : token.end();
                issues.add(new Issue(
                    "FLET1235",
                    new TextRange(previous == null ? token.start() : previous.start(), end),
                    "This nullable type is invalid. Use one nullable suffix and do not make Null, Void, or var nullable.",
                    false
                ));
            }
        }
        for (int index = 1; index + 1 < tokens.size(); index++) {
            Token operator = tokens.get(index);
            if (!operator.text().equals("??") || !isIdentifier(tokens.get(index - 1)) ||
                !isIdentifier(tokens.get(index + 1))) continue;
            String beforeType = index >= 2 ? tokens.get(index - 2).text() : null;
            if (index != 1 && !Set.of(";", "{", "}", "var", "const").contains(beforeType)) continue;
            issues.add(new Issue("FLET1235", new TextRange(tokens.get(index - 1).start(), operator.end()),
                "A type can have only one nullable suffix.", false));
        }
        for (int index = 0; index < tokens.size(); index++) {
            Token keyword = tokens.get(index);
            if (keyword.text().equals("var") || keyword.text().equals("const")) {
                Token name = tokenAt(tokens, index + 1);
                if (name == null || !isIdentifier(name)) continue;
                if (keyword.text().equals("const")) {
                    boolean hasInitializer = false;
                    int probe = index + 1;
                    while (probe < tokens.size() &&
                        !Set.of(";", "}").contains(tokens.get(probe).text()) &&
                        tokens.get(probe).type() != FrogletTokenTypes.NEW_LINE) {
                        if (tokens.get(probe).text().equals("=")) {
                            hasInitializer = true;
                            break;
                        }
                        probe++;
                    }
                    if (!hasInitializer) {
                        issues.add(new Issue("FLET1234", new TextRange(keyword.start(), name.end()),
                            "A const declaration requires an initializer.", false));
                    }
                    continue;
                }
                int cursor = index + 2;
                if (tokenAt(tokens, cursor) != null && tokens.get(cursor).type() == FrogletTokenTypes.COLON) {
                    cursor = skipType(tokens, cursor + 1);
                }
                Token following = tokenAt(tokens, cursor);
                boolean boundary = following == null || Set.of(";", "}").contains(following.text()) ||
                    following.type() == FrogletTokenTypes.NEW_LINE;
                if (boundary && index + 2 == cursor) {
                    issues.add(new Issue(
                        "FLET1234",
                        new TextRange(keyword.start(), name.end()),
                        "An untyped var declaration requires an initializer or an explicit type.",
                        false
                    ));
                }
            }
        }
        for (int index = 0; index + 2 < tokens.size(); index++) {
            Token type = tokens.get(index);
            if (!isIdentifier(type) || !Set.of("String", "Any", "Sprite", "Null", "Void").contains(type.text())) continue;
            Token name = tokens.get(index + 1);
            Token following = tokens.get(index + 2);
            if (isIdentifier(name) && (following.type() == FrogletTokenTypes.NEW_LINE ||
                Set.of(";", "}").contains(following.text())) && !isDirectClassField(tokens, index)) {
                issues.add(new Issue(
                    "FLET1234",
                    name.range(),
                    "Type '" + type.text() + "' requires an initializer.",
                    false
                ));
            }
        }
        return issues;
    }

    private static boolean isDirectClassField(List<Token> tokens, int index) {
        int depth = 0;
        for (int cursor = index - 1; cursor >= 0; cursor--) {
            IElementType type = tokens.get(cursor).type();
            if (type == FrogletTokenTypes.RIGHT_BRACE) depth++;
            else if (type == FrogletTokenTypes.LEFT_BRACE) {
                if (depth-- > 0) continue;
                for (int header = Math.max(0, cursor - 5); header + 1 < cursor; header++) {
                    if (tokens.get(header).text().equals("class") && isIdentifier(tokens.get(header + 1))) {
                        return true;
                    }
                }
                return false;
            }
        }
        return false;
    }

    private static int skipType(List<Token> tokens, int index) {
        int cursor = index;
        int angleDepth = 0;
        while (cursor < tokens.size()) {
            String text = tokens.get(cursor).text();
            if (text.equals("<")) angleDepth++;
            else if (text.equals(">")) angleDepth--;
            else if (angleDepth == 0 && (tokens.get(cursor).type() == FrogletTokenTypes.QUESTION ||
                tokens.get(cursor).type() == FrogletTokenTypes.IDENTIFIER && cursor > index)) {
                break;
            }
            if (angleDepth == 0 && (text.equals("=") || text.equals(";") || text.equals("}"))) break;
            cursor++;
        }
        return cursor;
    }

    private static List<Issue> numericLiteralRangeIssues(List<Token> tokens) {
        List<Issue> issues = new ArrayList<>();
        for (int equalsIndex = 1; equalsIndex + 1 < tokens.size(); equalsIndex++) {
            if (!tokens.get(equalsIndex).text().equals("=")) continue;
            String targetType = declarationTypeBeforeEquals(tokens, equalsIndex);
            if (targetType == null || !FrogletNumericTypes.isNumeric(targetType)) continue;
            int literalIndex = equalsIndex + 1;
            String sign = "";
            if (tokens.get(literalIndex).text().equals("+") || tokens.get(literalIndex).text().equals("-")) {
                sign = tokens.get(literalIndex).text();
                literalIndex++;
            }
            if (literalIndex >= tokens.size() || tokens.get(literalIndex).type() != FrogletTokenTypes.NUMBER) continue;
            int afterLiteral = literalIndex + 1;
            if (afterLiteral < tokens.size() && !Set.of(";", "}", ",").contains(tokens.get(afterLiteral).text())) {
                continue;
            }
            String literal = sign + tokens.get(literalIndex).text();
            if (FrogletNumericTypes.literalFits(literal, targetType)) continue;
            int start = sign.isEmpty() ? tokens.get(literalIndex).start() : tokens.get(literalIndex - 1).start();
            issues.add(new Issue(
                "FLET1234",
                new TextRange(start, tokens.get(literalIndex).end()),
                "Numeric literal '" + literal + "' is outside the range of type '" + targetType + "' (" +
                    FrogletNumericTypes.rangeDescription(targetType) + ").",
                false
            ));
        }
        return issues;
    }

    private static String declarationTypeBeforeEquals(List<Token> tokens, int equalsIndex) {
        if (equalsIndex >= 3 && tokens.get(equalsIndex - 2).text().equals(":")) {
            return tokens.get(equalsIndex - 1).text();
        }
        if (equalsIndex >= 2 && isIdentifier(tokens.get(equalsIndex - 1)) &&
            isIdentifier(tokens.get(equalsIndex - 2))) {
            return tokens.get(equalsIndex - 2).text();
        }
        return null;
    }

    private static List<Issue> assignmentIssues(List<Token> tokens, CharSequence source) {
        List<Issue> issues = new ArrayList<>();
        Set<Integer> declarationOffsets = constantDeclarationOffsets(tokens);
        for (int index = 1; index < tokens.size(); index++) {
            Token operator = tokens.get(index);
            boolean compound = Set.of("+=", "-=", "*=", "/=", "%=", "??=").contains(operator.text());
            boolean direct = operator.text().equals("=");
            if (!compound && !direct) continue;
            Token name = tokens.get(index - 1);
            if (!isIdentifier(name) || declarationOffsets.contains(name.start())) continue;
            FrogletSymbolScanner.ValueSymbol symbol = FrogletSymbolScanner.scan(source, name.start())
                .visibleValues().get(name.text());
            if (symbol != null && symbol.readOnly()) {
                issues.add(new Issue(
                    "FLET1206",
                    new TextRange(name.start(), operator.end()),
                    "Cannot assign to constant '" + name.text() + "'.",
                    false
                ));
            }
        }
        return issues;
    }

    private static List<Issue> nullCoalescingIssues(List<Token> tokens, CharSequence source) {
        List<Issue> issues = new ArrayList<>();
        for (int index = 1; index + 1 < tokens.size(); index++) {
            Token operator = tokens.get(index);
            if (!operator.text().equals("??") && !operator.text().equals("??=")) continue;
            FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, operator.start());
            Token left = tokens.get(index - 1);
            Token right = tokens.get(index + 1);
            String leftType = operandType(tokens, index - 1, symbols, source);
            String rightType = operandType(tokens, index + 1, symbols, source);
            boolean optional = leftType != null && (leftType.equals("Any") || leftType.endsWith("?"));
            if (!optional) {
                issues.add(new Issue("FLET1215", new TextRange(left.start(), left.end()),
                    "Operator '" + operator.text() + "' requires an optional or Any value, but found '" +
                        (leftType == null ? "Any" : leftType) + "'.", false));
                continue;
            }
            String expected = leftType.equals("Any") ? "Any" : leftType.substring(0, leftType.length() - 1);
            if (rightType != null && !coalescingAssignable(rightType, expected)) {
                issues.add(new Issue("FLET1215", new TextRange(right.start(), right.end()),
                    "Fallback for '" + operator.text() + "' expects '" + expected + "', but found '" +
                        rightType + "'.", false));
            }
            FrogletSymbolScanner.ValueSymbol value = symbols.visibleValues().get(left.text());
            if (operator.text().equals("??=") && (!isIdentifier(left) ||
                index >= 2 && tokens.get(index - 2).type() == FrogletTokenTypes.DOT ||
                value != null && (value.reference() || value.readOnly()))) {
                issues.add(new Issue("FLET1107", left.range(),
                    "The ??= operator is supported only for ordinary optional variables.", false));
            }
        }
        return issues;
    }

    private static List<Issue> usingIssues(List<Token> tokens) {
        List<Issue> issues = new ArrayList<>();
        for (int index = 0; index < tokens.size(); index++) {
            if (!tokens.get(index).text().equals("using")) continue;
            Token declaredType = tokenAt(tokens, index + 1);
            int cursor = index + 1;
            while (cursor < tokens.size() && !Set.of("=", "{", ";", "}").contains(tokens.get(cursor).text())) {
                cursor++;
            }
            if (cursor >= tokens.size() || !tokens.get(cursor).text().equals("=")) {
                Token target = tokenAt(tokens, index + 1);
                issues.add(new Issue("FLET1234", target == null ? tokens.get(index).range() : target.range(),
                    "A using declaration requires an initializer.", false));
            }
            if (declaredType != null && isIdentifier(declaredType) && isDeclaredClass(tokens, declaredType.text()) &&
                !implementsDisposable(tokens, declaredType.text())) {
                issues.add(new Issue("FLET1243", declaredType.range(),
                    "A using resource must implement Disposable.", false));
            }
        }
        return issues;
    }

    private static boolean isDeclaredClass(List<Token> tokens, String typeName) {
        return tokens.stream().anyMatch(token -> token.text().equals("class")) &&
            java.util.stream.IntStream.range(0, tokens.size() - 1).anyMatch(index ->
                tokens.get(index).text().equals("class") && tokens.get(index + 1).text().equals(typeName)
            );
    }

    private static boolean implementsDisposable(List<Token> tokens, String typeName) {
        java.util.Map<String, String> bases = new java.util.HashMap<>();
        java.util.Set<String> disposable = new java.util.HashSet<>();
        for (int index = 0; index + 1 < tokens.size(); index++) {
            if (!tokens.get(index).text().equals("class") || !isIdentifier(tokens.get(index + 1))) continue;
            String name = tokens.get(index + 1).text();
            for (int cursor = index + 2; cursor < tokens.size() && !tokens.get(cursor).text().equals("{"); cursor++) {
                if (tokens.get(cursor).text().equals("extends") && isIdentifier(tokenAt(tokens, cursor + 1))) {
                    bases.put(name, tokens.get(cursor + 1).text());
                }
                if (tokens.get(cursor).text().equals("Disposable")) disposable.add(name);
            }
        }
        java.util.Set<String> visited = new java.util.HashSet<>();
        String current = typeName;
        while (current != null && visited.add(current)) {
            if (disposable.contains(current)) return true;
            current = bases.get(current);
        }
        return false;
    }

    private static List<Issue> errorHandlingIssues(List<Token> tokens) {
        List<Issue> issues = new ArrayList<>();
        Set<Integer> catchBlocks = catchBlockOpens(tokens);
        List<Boolean> scopes = new ArrayList<>();
        for (int index = 0; index < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (token.type() == FrogletTokenTypes.RIGHT_BRACE && !scopes.isEmpty()) scopes.removeLast();
            if (token.type() == FrogletTokenTypes.LEFT_BRACE) scopes.add(catchBlocks.contains(index));
            if (token.text().equals("throw")) {
                Token expression = tokenAt(tokens, index + 1);
                if ((expression == null || expression.text().equals(";") || expression.text().equals("}")) &&
                    !scopes.contains(true)) {
                    issues.add(new Issue("FLET1240", token.range(),
                        "Bare throw is allowed only inside a catch block.", false));
                }
            }
            if (!token.text().equals("catch")) continue;
            Token open = tokenAt(tokens, index + 1);
            boolean reference = tokenAt(tokens, index + 2) != null && tokenAt(tokens, index + 2).text().equals("ref");
            int parameterIndex = reference ? index + 3 : index + 2;
            Token parameter = tokenAt(tokens, parameterIndex);
            Token colon = tokenAt(tokens, parameterIndex + 1);
            Token type = tokenAt(tokens, parameterIndex + 2);
            Token close = tokenAt(tokens, parameterIndex + 3);
            if (reference) {
                Token ref = tokenAt(tokens, index + 2);
                issues.add(new Issue("FLET1237", ref.range(), "A catch parameter cannot use ref.", false));
            }
            boolean valid = open != null && open.type() == FrogletTokenTypes.LEFT_PARENTHESIS &&
                isIdentifier(parameter) && colon != null && colon.type() == FrogletTokenTypes.COLON &&
                type != null && isErrorType(tokens, type.text()) && close != null &&
                close.type() == FrogletTokenTypes.RIGHT_PARENTHESIS;
            if (!valid && !reference) {
                issues.add(new Issue("FLET1238", new TextRange(token.start(), close == null ? token.end() : close.end()),
                    "A catch parameter must have type Error or an Error subclass.", false));
            }
        }
        return issues;
    }

    private static boolean isErrorType(List<Token> tokens, String typeName) {
        if (typeName.equals("Error")) return true;
        java.util.Map<String, String> bases = new java.util.HashMap<>();
        for (int index = 0; index + 3 < tokens.size(); index++) {
            if (tokens.get(index).text().equals("class") && isIdentifier(tokens.get(index + 1)) &&
                tokens.get(index + 2).text().equals("extends") && isIdentifier(tokens.get(index + 3))) {
                bases.put(tokens.get(index + 1).text(), tokens.get(index + 3).text());
            }
        }
        java.util.Set<String> visited = new java.util.HashSet<>();
        String current = typeName;
        while (current != null && visited.add(current)) {
            current = bases.get(current);
            if ("Error".equals(current)) return true;
        }
        return false;
    }

    private static List<Issue> isExpressionIssues(List<Token> tokens) {
        Set<String> knownTypes = new java.util.HashSet<>(FrogletGeneratedSyntax.TYPE_NAMES);
        for (int index = 0; index + 1 < tokens.size(); index++) {
            if ((tokens.get(index).text().equals("class") || tokens.get(index).text().equals("interface")) &&
                isIdentifier(tokens.get(index + 1))) {
                knownTypes.add(tokens.get(index + 1).text());
            }
        }
        List<Issue> issues = new ArrayList<>();
        for (int index = 0; index < tokens.size(); index++) {
            if (!tokens.get(index).text().equals("is")) continue;
            Token type = tokenAt(tokens, index + 1);
            if (type == null || !isIdentifier(type) || !knownTypes.contains(type.text())) {
                issues.add(new Issue("FLET1214", type == null ? tokens.get(index).range() : type.range(),
                    "Unknown annotation type.", false));
            }
            Token binding = tokenAt(tokens, index + 2);
            if (binding != null && isIdentifier(binding) && !isDirectConditionBinding(tokens, index)) {
                issues.add(new Issue("FLET1242", binding.range(),
                    "An is binding is only available as a direct if or while condition.", false));
            }
        }
        return issues;
    }

    private static boolean isDirectConditionBinding(List<Token> tokens, int isIndex) {
        for (int cursor = isIndex - 1; cursor >= 1; cursor--) {
            if (tokens.get(cursor).type() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                return Set.of("if", "while").contains(tokens.get(cursor - 1).text());
            }
        }
        return false;
    }

    private static List<Issue> safeMemberIssues(List<Token> tokens, CharSequence source) {
        List<Issue> issues = new ArrayList<>();
        for (int index = 0; index < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (token.text().equals("?.")) {
                boolean assignment = false;
                for (int cursor = index + 1; cursor < tokens.size() &&
                    !Set.of(";", "}").contains(tokens.get(cursor).text()); cursor++) {
                    assignment |= Set.of("=", "+=", "-=", "*=", "/=", "%=").contains(tokens.get(cursor).text());
                }
                if (assignment) issues.add(new Issue("FLET1244", token.range(),
                    "A safe member access cannot be assigned or used as a ref target.", false));
                continue;
            }
            if (token.type() != FrogletTokenTypes.DOT || index == 0 || !isIdentifier(tokens.get(index - 1))) continue;
            Token receiver = tokens.get(index - 1);
            FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, receiver.start());
            FrogletSymbolScanner.ValueSymbol value = symbols.visibleValues().get(receiver.text());
            if (value != null && value.typeName().endsWith("?") && !source.subSequence(0, receiver.start())
                .toString().matches("(?s).*\\b(?:if|while)\\s*\\(\\s*" + java.util.regex.Pattern.quote(receiver.text()) +
                    "\\s*!=\\s*null\\s*\\)\\s*\\{[^}]*$")) {
                issues.add(new Issue("FLET1245", receiver.range(),
                    "Optional member access requires ?. or a non-null flow check.", false));
            }
        }
        return issues;
    }

    private static Set<Integer> catchBlockOpens(List<Token> tokens) {
        Set<Integer> opens = new java.util.HashSet<>();
        for (int index = 0; index < tokens.size(); index++) {
            if (!tokens.get(index).text().equals("catch")) continue;
            int depth = 0;
            for (int cursor = index + 1; cursor < tokens.size(); cursor++) {
                Token token = tokens.get(cursor);
                if (token.type() == FrogletTokenTypes.LEFT_PARENTHESIS) depth++;
                else if (token.type() == FrogletTokenTypes.RIGHT_PARENTHESIS) depth--;
                else if (token.type() == FrogletTokenTypes.LEFT_BRACE && depth == 0) {
                    opens.add(cursor);
                    break;
                } else if ((token.type() == FrogletTokenTypes.SEMICOLON ||
                    token.type() == FrogletTokenTypes.RIGHT_BRACE) && depth == 0) break;
            }
        }
        return opens;
    }

    private static List<Issue> deferInTryIssues(List<Token> tokens) {
        List<Issue> issues = new ArrayList<>();
        Set<Integer> tryBlocks = new java.util.HashSet<>();
        List<Boolean> scopes = new ArrayList<>();
        for (int index = 0; index < tokens.size(); index++) {
            if (tokens.get(index).text().equals("try") && index + 1 < tokens.size() &&
                tokens.get(index + 1).type() == FrogletTokenTypes.LEFT_BRACE) {
                tryBlocks.add(index + 1);
            }
            if (tokens.get(index).type() == FrogletTokenTypes.LEFT_BRACE) scopes.add(tryBlocks.contains(index));
            if (tokens.get(index).text().equals("defer") && scopes.contains(true)) {
                issues.add(new Issue("FLET1239", tokens.get(index).range(),
                    "defer is not supported inside try until exception cleanup lowering is implemented.", false));
            }
            if (tokens.get(index).type() == FrogletTokenTypes.RIGHT_BRACE && !scopes.isEmpty()) {
                scopes.removeLast();
            }
        }
        return issues;
    }

    private static boolean coalescingAssignable(String actual, String expected) {
        if (actual.equals("Any") || expected.equals("Any") || actual.equals(expected)) return true;
        if (expected.equals("Number")) return FrogletNumericTypes.isNumeric(actual);
        return expected.equals("Float") && FrogletNumericTypes.isNumeric(actual) && !actual.equals("Number");
    }

    private static List<Issue> referenceIssues(List<Token> tokens, CharSequence source) {
        List<Issue> issues = new ArrayList<>();
        for (int index = 0; index < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (!token.text().equals("ref")) continue;
            Token next = tokenAt(tokens, index + 1);
            Token after = tokenAt(tokens, index + 2);
            boolean alias = next != null && next.text().equals("var") ||
                next != null && next.text().equals("const") ||
                isIdentifier(next) && after != null && after.text().equals("=");
            if (alias) {
                if (next != null && next.text().equals("const")) {
                    issues.add(new Issue("FLET1228", token.range(), "A ref alias cannot be const.", false));
                }
                if (!insideCallable(tokens, index)) {
                    issues.add(new Issue("FLET1228", token.range(),
                        "A ref alias is allowed only inside a function, constructor, or event.", false));
                }
                int equalsIndex = index + 1;
                while (equalsIndex < tokens.size() && !tokens.get(equalsIndex).text().equals("=") &&
                    !Set.of(",", ")", ";", "{").contains(tokens.get(equalsIndex).text())) equalsIndex++;
                if (equalsIndex < tokens.size() && tokens.get(equalsIndex).text().equals("=") &&
                    !isWritableReferenceTarget(tokens, equalsIndex + 1, source)) {
                    Token target = tokenAt(tokens, equalsIndex + 1);
                    if (target != null) issues.add(new Issue(
                        "FLET1231",
                        target.range(),
                        "A ref alias requires a mutable variable, mutable field, or writable native property.",
                        false
                    ));
                }
            }
        }
        java.util.regex.Matcher event = java.util.regex.Pattern.compile(
            "(?s)\\bon\\s+[\\p{L}_][\\p{L}\\p{Nd}_.]*\\s*\\([^)]*\\bref\\b"
        ).matcher(source);
        while (event.find()) {
            int offset = source.toString().indexOf("ref", event.start());
            issues.add(new Issue("FLET1229", new TextRange(offset, offset + 3),
                "Event parameters cannot be ref.", false));
        }
        issues.addAll(refCallIssues(tokens, source));
        return issues;
    }

    private static List<Issue> refCallIssues(List<Token> tokens, CharSequence source) {
        List<Issue> issues = new ArrayList<>();
        FrogletSymbolScanner.Symbols all = FrogletSymbolScanner.scan(source, source.length());
        for (int index = 0; index + 1 < tokens.size(); index++) {
            Token name = tokens.get(index);
            FrogletSymbolScanner.FunctionSymbol function = all.functions().get(name.text());
            if (!isIdentifier(name) || function == null || tokens.get(index + 1).type() != FrogletTokenTypes.LEFT_PARENTHESIS ||
                index > 0 && tokens.get(index - 1).text().equals("fun")) continue;
            int cursor = index + 2;
            for (int parameterIndex = 0; parameterIndex < function.parameters().size() && cursor < tokens.size();
                 parameterIndex++) {
                FrogletSymbolScanner.ValueSymbol parameter = function.parameters().get(parameterIndex);
                boolean actualRef = tokens.get(cursor).text().equals("ref");
                if (actualRef != parameter.reference()) {
                    Token argument = tokens.get(cursor);
                    issues.add(new Issue("FLET1233", argument.range(),
                        parameter.reference() ? "This argument requires the ref modifier." :
                            "This argument does not accept the ref modifier.", false));
                }
                if (actualRef && parameter.reference() && cursor + 1 < tokens.size()) {
                    Token target = tokens.get(cursor + 1);
                    FrogletSymbolScanner.ValueSymbol actual = FrogletSymbolScanner.scan(source, name.start())
                        .visibleValues().get(target.text());
                    if (actual != null && !parameter.typeName().equals("Any") &&
                        !actual.typeName().equals(parameter.typeName())) {
                        issues.add(new Issue(
                            "FLET1230",
                            target.range(),
                            "Ref argument type '" + actual.typeName() + "' must exactly match '" +
                                parameter.typeName() + "'.",
                            false
                        ));
                    }
                }
                int depth = 0;
                while (cursor < tokens.size()) {
                    String text = tokens.get(cursor).text();
                    if (text.equals("(") || text.equals("[") || text.equals("{")) depth++;
                    else if (text.equals(")") || text.equals("]") || text.equals("}")) {
                        if (depth == 0 || text.equals(")") && depth == 1) break;
                        depth--;
                    }
                    if (text.equals(",") && depth == 0) break;
                    cursor++;
                }
                if (cursor < tokens.size() && tokens.get(cursor).text().equals(",")) cursor++;
            }
        }
        return issues;
    }

    private static boolean insideCallable(List<Token> tokens, int tokenIndex) {
        java.util.ArrayDeque<Boolean> scopes = new java.util.ArrayDeque<>();
        scopes.push(false);
        Boolean pending = null;
        for (int index = 0; index < tokenIndex; index++) {
            String text = tokens.get(index).text();
            if (text.equals("fun") || text.equals("on") || text.equals("init")) pending = true;
            if (text.equals("{")) {
                scopes.push(pending == null ? scopes.peek() : pending);
                pending = null;
            } else if (text.equals("}") && scopes.size() > 1) scopes.pop();
        }
        return scopes.peek();
    }

    private static boolean isWritableReferenceTarget(List<Token> tokens, int index, CharSequence source) {
        Token target = tokenAt(tokens, index);
        if (!isIdentifier(target)) return false;
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, target.start());
        if (tokenAt(tokens, index + 1) != null &&
            tokenAt(tokens, index + 1).type() == FrogletTokenTypes.LEFT_BRACKET) {
            FrogletSymbolScanner.ValueSymbol receiver = symbols.visibleValues().get(target.text());
            String receiverType = receiver == null ? "Any" : FrogletSymbolScanner.runtimeType(receiver.typeName());
            return Set.of("List", "Map").contains(receiverType) && !indexContainsSlice(tokens, index + 1);
        }
        if (tokenAt(tokens, index + 1) == null ||
            tokenAt(tokens, index + 1).type() != FrogletTokenTypes.DOT) {
            FrogletSymbolScanner.ValueSymbol value = symbols.visibleValues().get(target.text());
            return value != null && !value.readOnly();
        }
        Token member = tokenAt(tokens, index + 2);
        if (!isIdentifier(member)) return false;
        if (target.text().equals("this")) {
            String enclosingClass = enclosingClassName(source, target.start());
            return enclosingClass != null && isMutableClassField(source, enclosingClass, member.text());
        }
        FrogletSymbolScanner.ValueSymbol receiver = symbols.visibleValues().get(target.text());
        if (receiver == null) return false;
        String runtimeType = FrogletSymbolScanner.runtimeType(receiver.typeName());
        return isMutableClassField(source, receiver.typeName(), member.text()) ||
            com.frogengine.froglet.generated.FrogletGeneratedSyntax.TYPE_MEMBERS.stream().anyMatch(candidate ->
                candidate.type().equals(runtimeType) && candidate.name().equals(member.text()) && candidate.isWritable());
    }

    private static boolean indexContainsSlice(List<Token> tokens, int openIndex) {
        int depth = 0;
        for (int index = openIndex; index < tokens.size(); index++) {
            IElementType type = tokens.get(index).type();
            if (type == FrogletTokenTypes.LEFT_BRACKET) depth++;
            else if (type == FrogletTokenTypes.RIGHT_BRACKET && --depth == 0) return false;
            else if (depth == 1 && type == FrogletTokenTypes.COLON) return true;
        }
        return true;
    }

    private static boolean isMutableClassField(CharSequence source, String className, String fieldName) {
        String classPattern = java.util.regex.Pattern.quote(FrogletSymbolScanner.runtimeType(className));
        String fieldPattern = java.util.regex.Pattern.quote(fieldName);
        String type = "[\\p{L}_][\\p{L}\\p{Nd}_]*(?:<[^;={}]+>)?";
        return java.util.regex.Pattern.compile(
            "(?sm)\\bclass\\s+" + classPattern + "\\s*\\{.*?^[\\t ]*" +
                "(?:(?:private|readonly)\\s+)*(?:(?:var|const)\\s+)?(?:" + type + "\\s+)?" +
                fieldPattern + "\\b(?:\\s*:\\s*" + type + ")?\\s*="
        ).matcher(source).find();
    }

    private static String enclosingClassName(CharSequence source, int offset) {
        java.util.regex.Matcher matcher = java.util.regex.Pattern.compile(
            "\\bclass\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\{"
        ).matcher(source.subSequence(0, Math.min(offset, source.length())));
        String result = null;
        while (matcher.find()) result = matcher.group(1);
        return result;
    }

    private static Set<Integer> constantDeclarationOffsets(List<Token> tokens) {
        Set<Integer> offsets = new java.util.HashSet<>();
        for (int index = 0; index < tokens.size(); index++) {
            if (!tokens.get(index).text().equals("const")) continue;
            for (int cursor = index + 1; cursor < tokens.size(); cursor++) {
                String text = tokens.get(cursor).text();
                if (text.equals(";") || text.equals("{") || text.equals("}")) break;
                if (text.equals("=") && cursor > index + 1 && isIdentifier(tokens.get(cursor - 1))) {
                    offsets.add(tokens.get(cursor - 1).start());
                    break;
                }
            }
        }
        return offsets;
    }

    private static Token tokenAt(List<Token> tokens, int index) {
        return index >= 0 && index < tokens.size() ? tokens.get(index) : null;
    }

    private static boolean isIdentifier(Token token) {
        return token != null && (token.type() == FrogletTokenTypes.IDENTIFIER ||
            token.type() == FrogletTokenTypes.TYPE_NAME);
    }

    private static String operandType(
        List<Token> tokens,
        int index,
        FrogletSymbolScanner.Symbols symbols,
        CharSequence source
    ) {
        if (index < 0 || index >= tokens.size()) return null;
        Token token = tokens.get(index);
        if (token.type() == FrogletTokenTypes.NUMBER) return token.text().contains(".") ? "Float" : "Int";
        if (token.type() == FrogletTokenTypes.STRING) return "String";
        if (token.type() == FrogletTokenTypes.LITERAL_KEYWORD) return "Bool";
        if (token.type() == FrogletTokenTypes.NULL_LITERAL) return "Null";
        if (token.type() == FrogletTokenTypes.RIGHT_BRACKET ||
            token.type() == FrogletTokenTypes.RIGHT_PARENTHESIS) {
            return FrogletSymbolScanner.inferTypeAt(source, token.end(), symbols);
        }
        if (token.type() == FrogletTokenTypes.IDENTIFIER || token.type() == FrogletTokenTypes.TYPE_NAME) {
            if (index + 1 < tokens.size() &&
                tokens.get(index + 1).type() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                FrogletSymbolScanner.FunctionSymbol function = symbols.functions().get(token.text());
                if (function != null) return function.returnType();
                return com.frogengine.froglet.generated.FrogletGeneratedSyntax.NATIVE_SYMBOLS.stream()
                    .filter(symbol -> symbol.name().equals(token.text()))
                    .map(com.frogengine.froglet.generated.FrogletGeneratedSyntax.NativeSymbol::returnType)
                    .findFirst().orElse("Any");
            }
            if (index >= 2 && tokens.get(index - 1).type() == FrogletTokenTypes.DOT) {
                if (tokens.get(index - 2).text().equals("this")) {
                    return declaredFieldType(source, token.text());
                }
                String receiverType = operandType(tokens, index - 2, symbols, source);
                return com.frogengine.froglet.generated.FrogletGeneratedSyntax.TYPE_MEMBERS.stream()
                    .filter(member -> member.type().equals(FrogletSymbolScanner.runtimeType(receiverType)) &&
                        member.name().equals(token.text()))
                    .map(member -> member.returnType().equals("T")
                        ? FrogletSymbolScanner.listElementType(receiverType)
                        : member.returnType())
                    .findFirst().orElse("Any");
            }
            FrogletSymbolScanner.ValueSymbol value = symbols.visibleValues().get(token.text());
            return value == null ? "Any" : value.typeName();
        }
        return null;
    }

    private static String declaredFieldType(CharSequence source, String name) {
        String identifier = java.util.regex.Pattern.quote(name);
        var nameFirst = java.util.regex.Pattern.compile(
            "\\b(?:var|const)\\s+" + identifier +
                "\\s*:\\s*([\\p{L}_][\\p{L}\\p{Nd}_]*)"
        ).matcher(source);
        if (nameFirst.find()) return nameFirst.group(1);
        var typeFirst = java.util.regex.Pattern.compile(
            "\\b(?:var|const\\s+)?([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s+" + identifier + "\\s*="
        ).matcher(source);
        return typeFirst.find() ? typeFirst.group(1) : "Any";
    }

    private static boolean isUnary(List<Token> tokens, int index) {
        String operator = tokens.get(index).text();
        if (!operator.equals("-") && !operator.equals("+")) return false;
        if (index == 0) return true;
        String previous = tokens.get(index - 1).text();
        return Set.of("(", "[", "{", "=", ",", ":", "return", "in").contains(previous);
    }

    private static boolean isListTypeAngle(List<Token> tokens, int index) {
        int openIndex = index;
        if (tokens.get(index).text().equals(">")) {
            int depth = 0;
            openIndex = -1;
            for (int cursor = index; cursor >= 0; cursor--) {
                if (tokens.get(cursor).text().equals(">")) depth++;
                else if (tokens.get(cursor).text().equals("<") && --depth == 0) {
                    openIndex = cursor;
                    break;
                }
            }
        }
        return openIndex > 0 && tokens.get(openIndex).text().equals("<") &&
            tokens.get(openIndex - 1).text().equals("List");
    }

    private static int matchingAngle(List<Token> tokens, int open) {
        int depth = 0;
        for (int index = open; index < tokens.size(); index++) {
            if (tokens.get(index).text().equals("<")) depth++;
            else if (tokens.get(index).text().equals(">") && --depth == 0) return index;
        }
        return -1;
    }

    private static boolean bothNumeric(String left, String right) {
        return FrogletNumericTypes.isNumeric(left) && FrogletNumericTypes.isNumeric(right);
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

    public record Issue(String code, TextRange range, String message, boolean warning) {
    }

    private record Token(IElementType type, String text, int start, int end) {
        TextRange range() {
            return new TextRange(start, end);
        }
    }
}
