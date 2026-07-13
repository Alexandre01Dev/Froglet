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
    private static final Set<String> NUMERIC_TYPES = Set.of("Int", "Float", "Number");
    private static final Set<String> NUMERIC_OPERATORS = Set.of("-", "*", "/", "%", "<", "<=", ">", ">=");

    private FrogletTypeAnalyzer() {
    }

    public static @NotNull List<Issue> analyze(@NotNull CharSequence source) {
        List<Token> tokens = lex(source);
        List<Issue> issues = new ArrayList<>(assignmentIssues(tokens, source));
        for (int index = 1; index + 1 < tokens.size(); index++) {
            Token operator = tokens.get(index);
            if (!NUMERIC_OPERATORS.contains(operator.text()) && !operator.text().equals("+")) continue;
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
            } else if (!NUMERIC_TYPES.contains(operandType)) {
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

    private static List<Issue> assignmentIssues(List<Token> tokens, CharSequence source) {
        List<Issue> issues = new ArrayList<>();
        Set<Integer> declarationOffsets = constantDeclarationOffsets(tokens);
        for (int index = 0; index < tokens.size(); index++) {
            Token name = tokens.get(index);
            if (!isIdentifier(name) || declarationOffsets.contains(name.start())) continue;
            Token operator = tokenAt(tokens, index + 1);
            Token equals = tokenAt(tokens, index + 2);
            boolean compound = operator != null && Set.of("+", "-", "*", "/", "%").contains(operator.text()) &&
                equals != null && equals.text().equals("=") && operator.end() == equals.start();
            boolean direct = operator != null && operator.text().equals("=");
            if (!compound && !direct) continue;

            FrogletSymbolScanner.ValueSymbol symbol = FrogletSymbolScanner.scan(source, name.start())
                .visibleValues().get(name.text());
            if (symbol != null && symbol.readOnly()) {
                issues.add(new Issue(
                    "FLET1206",
                    new TextRange(name.start(), compound ? equals.end() : operator.end()),
                    "Cannot assign to constant '" + name.text() + "'.",
                    false
                ));
            } else if (compound) {
                issues.add(new Issue(
                    "FLET1102",
                    new TextRange(operator.start(), equals.end()),
                    "Compound assignment '" + operator.text() +
                        "=' is not implemented; use an explicit '=' assignment.",
                    false
                ));
            }
        }
        return issues;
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
        String previous = tokens.get(index - 1).text();
        return Set.of("(", "[", "{", "=", ",", ":", "return", "in").contains(previous);
    }

    private static boolean bothNumeric(String left, String right) {
        return NUMERIC_TYPES.contains(left) && NUMERIC_TYPES.contains(right);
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
