package com.frogengine.froglet.completion;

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
        List<Issue> issues = new ArrayList<>(assignmentIssues(tokens, source));
        issues.addAll(numericLiteralRangeIssues(tokens));
        issues.addAll(referenceIssues(tokens, source));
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
            if (leftType.equals("Any") || rightType.equals("Any")) {
                Token dynamic = leftType.equals("Any") ? left : right;
                issues.add(new Issue(
                    "FLET-ANY001",
                    dynamic.range(),
                    "Operand '" + dynamic.text() + "' has type Any; operator '" + operator.text() +
                        "' is checked only at runtime.",
                    true
                ));
                continue;
            }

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
                issues.add(new Issue(
                    "FLET-ANY001",
                    operand.range(),
                    "Operand '" + operand.text() + "' has type Any; operator '-' is checked only at runtime.",
                    true
                ));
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
            boolean compound = Set.of("+=", "-=", "*=", "/=", "%=").contains(operator.text());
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
        return java.util.regex.Pattern.compile(
            "(?s)\\bclass\\s+" + classPattern + "\\s*\\{.*?(?:\\bvar\\s+" +
                "(?:(?:[\\p{L}_][\\p{L}\\p{Nd}_]*(?:<[^;={}]+>)?)\\s+)?" + fieldPattern +
                "\\b|\\b[\\p{L}_][\\p{L}\\p{Nd}_]*(?:<[^;={}]+>)?\\s+" + fieldPattern + "\\s*=)"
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
