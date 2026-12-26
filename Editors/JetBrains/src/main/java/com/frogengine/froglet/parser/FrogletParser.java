package com.frogengine.froglet.parser;

import com.frogengine.froglet.psi.FrogletElementTypes;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.lang.ASTNode;
import com.intellij.lang.PsiBuilder;
import com.intellij.lang.PsiParser;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;

public final class FrogletParser implements PsiParser {
    @Override
    public @NotNull ASTNode parse(@NotNull IElementType root, @NotNull PsiBuilder builder) {
        PsiBuilder.Marker rootMarker = builder.mark();
        parseUntil(builder, null, true);
        rootMarker.done(root);
        return builder.getTreeBuilt();
    }

    private void parseUntil(PsiBuilder builder, IElementType closingToken, boolean moduleScope) {
        while (!builder.eof() && builder.getTokenType() != closingToken) {
            if (isText(builder, "module")) {
                parseInterfaceModule(builder);
            } else if (isText(builder, "native")) {
                parseNativeDeclaration(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.IMPORT_KEYWORD) {
                if (!moduleScope) {
                    builder.error("FLET1309 Import declarations are only allowed at module scope.");
                }
                parseImport(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.INCLUDE_KEYWORD) {
                if (!moduleScope) builder.error("FLET1309 Include declarations are only allowed at module scope.");
                parseExtensionDeclaration(builder, true);
            } else if (builder.getTokenType() == FrogletTokenTypes.USE_KEYWORD) {
                if (!moduleScope) builder.error("FLET1309 Use declarations are only allowed at module scope.");
                parseExtensionDeclaration(builder, false);
            } else if (builder.getTokenType() == FrogletTokenTypes.ANNOTATION_PREFIX) {
                parseAnnotation(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.EXCLUDE_KEYWORD) {
                if (!moduleScope) {
                    builder.error("FLET1309 Exclude declarations are only allowed at module scope.");
                }
                parseExclude(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.EXPORT_KEYWORD) {
                if (!moduleScope) {
                    builder.error("FLET1309 Export declarations are only allowed at module scope.");
                }
                parseExport(builder);
            } else if (isText(builder, "abstract") && (lookAheadText(builder, 1, "class") ||
                lookAheadText(builder, 1, "struct"))) {
                parseClass(builder, moduleScope);
            } else if (isText(builder, "interface")) {
                parseInterface(builder, moduleScope);
            } else if (isText(builder, "event")) {
                parseEventContract(builder, moduleScope);
            } else if (isFunctionDeclarationStart(builder)) {
                parseFunction(builder, FunctionContext.ORDINARY);
            } else if (isText(builder, "on")) {
                parseEvent(builder);
            } else if (isText(builder, "emit")) {
                parseEmitStatement(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.CLASS_KEYWORD || isText(builder, "class") ||
                isText(builder, "struct")) {
                parseClass(builder, moduleScope);
            } else if (builder.getTokenType() == FrogletTokenTypes.INIT_KEYWORD) {
                parseConstructor(builder, false);
            } else if (builder.getTokenType() == FrogletTokenTypes.FOR_KEYWORD) {
                parseForStatement(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.BREAK_KEYWORD) {
                parseLoopControlStatement(builder, FrogletElementTypes.BREAK_STATEMENT);
            } else if (builder.getTokenType() == FrogletTokenTypes.CONTINUE_KEYWORD) {
                parseLoopControlStatement(builder, FrogletElementTypes.CONTINUE_STATEMENT);
            } else if (isText(builder, "defer")) {
                parseDeferStatement(builder);
            } else if (isText(builder, "using")) {
                parseUsingStatement(builder);
            } else if (isText(builder, "throw")) {
                parseThrowStatement(builder);
            } else if (isText(builder, "try")) {
                parseTryStatement(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.REF_KEYWORD &&
                !isVariableDeclarationStart(builder)) {
                parseReferenceExpression(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.SUPER_KEYWORD) {
                parseSuperExpression(builder);
            } else if (closingToken != FrogletTokenTypes.RIGHT_PARENTHESIS &&
                isVariableDeclarationStart(builder)) {
                parseVariable(builder, FrogletElementTypes.VARIABLE_DECLARATION);
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
                if (isLiteralStart(builder)) parseMap(builder);
                else parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                parseBlock(builder, FrogletTokenTypes.RIGHT_PARENTHESIS);
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACKET) {
                parseBracket(builder, isIndexStart(builder));
            } else if (builder.getTokenType() == FrogletTokenTypes.COLON) {
                parseTypeReference(builder);
            } else {
                builder.advanceLexer();
            }
        }
    }

    private void parseBlock(PsiBuilder builder, IElementType closingToken) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        parseUntil(builder, closingToken, false);
        if (builder.getTokenType() == closingToken) {
            builder.advanceLexer();
        }
        marker.done(FrogletElementTypes.BLOCK);
    }

    private void parseForStatement(PsiBuilder builder) {
        PsiBuilder.Marker statement = builder.mark();
        builder.advanceLexer();
        if (builder.getTokenType() != FrogletTokenTypes.LEFT_PARENTHESIS) {
            builder.error("Expected '(' after 'for'.");
            statement.done(FrogletElementTypes.FOR_STATEMENT);
            return;
        }
        builder.advanceLexer();

        PsiBuilder.Marker binding = builder.mark();
        if (isIdentifier(builder.getTokenType())) {
            builder.advanceLexer();
        } else {
            builder.error("Expected an item name in the for-in loop.");
        }
        binding.done(FrogletElementTypes.FOR_BINDING);

        if (builder.getTokenType() == FrogletTokenTypes.IN_KEYWORD) {
            builder.advanceLexer();
        } else {
            builder.error("Expected 'in' after the for-loop item name.");
        }
        parseForValue(builder);
        if (builder.getTokenType() == FrogletTokenTypes.RIGHT_PARENTHESIS) {
            builder.advanceLexer();
        } else {
            builder.error("Expected ')' after the for-in collection.");
        }
        while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE) {
            builder.advanceLexer();
        }
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
        } else {
            builder.error("Expected a for-loop body.");
        }
        statement.done(FrogletElementTypes.FOR_STATEMENT);
    }

    private static void parseLoopControlStatement(PsiBuilder builder, IElementType statementType) {
        PsiBuilder.Marker statement = builder.mark();
        builder.advanceLexer();
        statement.done(statementType);
    }

    private static void parseDeferStatement(PsiBuilder builder) {
        PsiBuilder.Marker statement = builder.mark();
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
            builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
            builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            builder.advanceLexer();
        }
        statement.done(FrogletElementTypes.DEFER_STATEMENT);
    }

    private void parseUsingStatement(PsiBuilder builder) {
        PsiBuilder.Marker statement = builder.mark();
        builder.advanceLexer();
        boolean initializer = false;
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.LEFT_BRACE &&
            builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
            builder.getTokenType() != FrogletTokenTypes.SEMICOLON) {
            initializer |= isOperator(builder, "=");
            builder.advanceLexer();
        }
        if (!initializer) builder.error("FLET1234 A using declaration requires an initializer.");
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
        } else {
            builder.error("Expected a block after a using declaration.");
        }
        statement.done(FrogletElementTypes.USING_STATEMENT);
    }

    private static void parseThrowStatement(PsiBuilder builder) {
        PsiBuilder.Marker statement = builder.mark();
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
            builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
            builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            builder.advanceLexer();
        }
        statement.done(FrogletElementTypes.THROW_STATEMENT);
    }

    private void parseTryStatement(PsiBuilder builder) {
        PsiBuilder.Marker statement = builder.mark();
        builder.advanceLexer();
        while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE) builder.advanceLexer();
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
        } else {
            builder.error("Expected a block after 'try'.");
        }
        while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE) builder.advanceLexer();
        boolean handled = false;
        while (isText(builder, "catch")) {
            parseCatchClause(builder);
            handled = true;
            while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE) builder.advanceLexer();
        }
        if (isText(builder, "finally")) {
            parseFinallyClause(builder);
            handled = true;
        }
        if (!handled) {
            builder.error("Expected a catch or finally clause after a try block.");
        }
        statement.done(FrogletElementTypes.TRY_STATEMENT);
    }

    private void parseCatchClause(PsiBuilder builder) {
        PsiBuilder.Marker clause = builder.mark();
        builder.advanceLexer();
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
            builder.advanceLexer();
            while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.RIGHT_PARENTHESIS) {
                builder.advanceLexer();
            }
            if (builder.getTokenType() == FrogletTokenTypes.RIGHT_PARENTHESIS) builder.advanceLexer();
        } else {
            builder.error("Expected a catch parameter list.");
        }
        while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE) builder.advanceLexer();
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
        } else {
            builder.error("Expected a catch block.");
        }
        clause.done(FrogletElementTypes.CATCH_CLAUSE);
    }

    private void parseFinallyClause(PsiBuilder builder) {
        PsiBuilder.Marker clause = builder.mark();
        builder.advanceLexer();
        while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE) builder.advanceLexer();
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
        } else {
            builder.error("Expected a finally block.");
        }
        clause.done(FrogletElementTypes.FINALLY_CLAUSE);
    }

    private void parseForValue(PsiBuilder builder) {
        RangeShape shape = inspectRange(builder);
        if (!shape.range()) {
            parseUntil(builder, FrogletTokenTypes.RIGHT_PARENTHESIS, false);
            return;
        }

        PsiBuilder.Marker range = builder.mark();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.RIGHT_PARENTHESIS) {
            if (builder.getCurrentOffset() == shape.stepOffset()) {
                PsiBuilder.Marker stepKeyword = builder.mark();
                builder.advanceLexer();
                stepKeyword.done(FrogletElementTypes.RANGE_STEP_KEYWORD);
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACKET) {
                parseBracket(builder, isIndexStart(builder));
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
                parseMap(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                parseBlock(builder, FrogletTokenTypes.RIGHT_PARENTHESIS);
            } else {
                builder.advanceLexer();
            }
        }
        range.done(FrogletElementTypes.RANGE_EXPRESSION);
    }

    private static RangeShape inspectRange(PsiBuilder builder) {
        PsiBuilder.Marker probe = builder.mark();
        boolean range = false;
        boolean endTokenSeen = false;
        int stepOffset = -1;
        int parenthesisDepth = 0;
        int bracketDepth = 0;
        int braceDepth = 0;
        IElementType previous = null;
        while (!builder.eof()) {
            IElementType type = builder.getTokenType();
            boolean topLevel = parenthesisDepth == 0 && bracketDepth == 0 && braceDepth == 0;
            if (topLevel && type == FrogletTokenTypes.RIGHT_PARENTHESIS) break;
            if (topLevel && type == FrogletTokenTypes.DOT_DOT) {
                range = true;
                endTokenSeen = false;
                previous = type;
                builder.advanceLexer();
                continue;
            }
            if (range && topLevel && stepOffset < 0 && isText(builder, "step") && endTokenSeen &&
                previous != FrogletTokenTypes.DOT && previous != FrogletTokenTypes.OPERATOR) {
                int candidateOffset = builder.getCurrentOffset();
                builder.advanceLexer();
                while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE) builder.advanceLexer();
                if (canStartExpression(builder.getTokenType(), builder.getTokenText())) {
                    stepOffset = candidateOffset;
                    continue;
                }
                previous = FrogletTokenTypes.IDENTIFIER;
                continue;
            }
            if (type == FrogletTokenTypes.LEFT_PARENTHESIS) parenthesisDepth++;
            else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS) parenthesisDepth--;
            else if (type == FrogletTokenTypes.LEFT_BRACKET) bracketDepth++;
            else if (type == FrogletTokenTypes.RIGHT_BRACKET) bracketDepth--;
            else if (type == FrogletTokenTypes.LEFT_BRACE) braceDepth++;
            else if (type == FrogletTokenTypes.RIGHT_BRACE) braceDepth--;
            if (range && topLevel && type != FrogletTokenTypes.NEW_LINE) endTokenSeen = true;
            previous = type;
            builder.advanceLexer();
        }
        probe.rollbackTo();
        return new RangeShape(range, stepOffset);
    }

    private static boolean canStartExpression(IElementType type, String text) {
        return isIdentifier(type) || type == FrogletTokenTypes.NUMBER || type == FrogletTokenTypes.STRING ||
            type == FrogletTokenTypes.LITERAL_KEYWORD || type == FrogletTokenTypes.NULL_LITERAL ||
            type == FrogletTokenTypes.LEFT_PARENTHESIS || type == FrogletTokenTypes.LEFT_BRACKET ||
            type == FrogletTokenTypes.LEFT_BRACE || type == FrogletTokenTypes.OPERATOR &&
                ("-".equals(text) || "+".equals(text) || "!".equals(text));
    }

    private void parseImport(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        int segmentCount = 0;
        boolean expectSegment = true;
        boolean grouped = false;
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
            builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
            builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            if (expectSegment && builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
                grouped = true;
                builder.advanceLexer();
                int names = 0;
                while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
                    if (isIdentifier(builder.getTokenType())) {
                        builder.advanceLexer();
                        names++;
                    } else if (builder.getTokenType() == FrogletTokenTypes.COMMA) {
                        builder.advanceLexer();
                    } else {
                        builder.error("Expected a grouped import name.");
                        builder.advanceLexer();
                    }
                }
                if (names == 0) {
                    builder.error("FLET1105 A grouped import must contain at least one symbol.");
                }
                if (builder.getTokenType() == FrogletTokenTypes.RIGHT_BRACE) {
                    builder.advanceLexer();
                }
                expectSegment = false;
                break;
            } else if (expectSegment && "*".equals(builder.getTokenText())) {
                grouped = true;
                builder.advanceLexer();
                expectSegment = false;
                break;
            } else if (expectSegment && isIdentifier(builder.getTokenType())) {
                builder.advanceLexer();
                segmentCount++;
                expectSegment = false;
            } else if (!expectSegment && builder.getTokenType() == FrogletTokenTypes.DOT) {
                builder.advanceLexer();
                expectSegment = true;
            } else if (!expectSegment && (isText(builder, "using") || isText(builder, "as"))) {
                if (parseModuleSuffix(builder)) {
                    marker.done(FrogletElementTypes.INCLUDE_DECLARATION);
                    return;
                }
                break;
            } else {
                builder.error("FLET1301 Expected an import path segment.");
                builder.advanceLexer();
            }
        }
        if ((!grouped && segmentCount < 2) || expectSegment) {
            builder.error("FLET1301 Import paths must contain a module and a symbol.");
        }
        marker.done(FrogletElementTypes.IMPORT_DECLARATION);
    }

    private boolean parseModuleSuffix(PsiBuilder builder) {
        if (isText(builder, "using")) {
            builder.advanceLexer();
            while (isIdentifier(builder.getTokenType())) {
                builder.advanceLexer();
                if (builder.getTokenType() != FrogletTokenTypes.DOT) break;
                builder.advanceLexer();
            }
        }
        boolean aliased = isText(builder, "as");
        if (aliased) {
            builder.advanceLexer();
            if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
            else builder.error("Expected a module alias after 'as'.");
        }
        if ((isText(builder, "with") || isText(builder, "without")) && lookAheadText(builder, 1, "syntax")) {
            builder.advanceLexer();
            builder.advanceLexer();
        }
        return aliased;
    }

    private void parseExclude(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        boolean expectSegment = true;
        int segments = 0;
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
            builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
            builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            if (expectSegment && isIdentifier(builder.getTokenType())) {
                builder.advanceLexer();
                segments++;
                expectSegment = false;
            } else if (!expectSegment && builder.getTokenType() == FrogletTokenTypes.DOT) {
                builder.advanceLexer();
                expectSegment = true;
            } else {
                builder.error("Expected a native module name after 'exclude'.");
                builder.advanceLexer();
            }
        }
        if (segments == 0 || expectSegment) builder.error("Expected a native module name after 'exclude'.");
        if (builder.getTokenType() == FrogletTokenTypes.SEMICOLON) builder.advanceLexer();
        marker.done(FrogletElementTypes.EXCLUDE_DECLARATION);
    }

    private void parseExtensionDeclaration(PsiBuilder builder, boolean include) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        boolean expectSegment = true;
        int segments = 0;
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
            builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
            builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            if (expectSegment && isIdentifier(builder.getTokenType())) {
                builder.advanceLexer();
                segments++;
                expectSegment = false;
            } else if (!expectSegment && builder.getTokenType() == FrogletTokenTypes.DOT) {
                builder.advanceLexer();
                expectSegment = true;
            } else if (include && !expectSegment && (isText(builder, "using") || isText(builder, "as"))) {
                parseModuleSuffix(builder);
                break;
            } else {
                builder.error("Expected a qualified extension module name.");
                builder.advanceLexer();
            }
        }
        if (segments == 0 || expectSegment) builder.error("Expected a qualified extension module name.");
        if (builder.getTokenType() == FrogletTokenTypes.SEMICOLON) builder.advanceLexer();
        marker.done(include ? FrogletElementTypes.INCLUDE_DECLARATION : FrogletElementTypes.USE_DECLARATION);
    }

    private void parseAnnotation(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
        else builder.error("Expected an annotation name after '@'.");
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_PARENTHESIS);
        }
        marker.done(FrogletElementTypes.ANNOTATION);
    }

    private void parseClass(PsiBuilder builder, boolean moduleScope) {
        PsiBuilder.Marker marker = builder.mark();
        if (!moduleScope) {
            builder.error("FLET1401 Classes are only allowed at module scope.");
        }
        boolean abstractClass = isText(builder, "abstract");
        if (abstractClass) builder.advanceLexer();
        boolean struct = isText(builder, "struct");
        if (isText(builder, "class") || struct) builder.advanceLexer();
        else builder.error("Expected 'class' or 'struct' after modifiers.");
        if (isIdentifier(builder.getTokenType())) {
            builder.advanceLexer();
        } else {
            builder.error("Expected a class name.");
        }
        if (isText(builder, "extends")) {
            if (struct) builder.error("FLET1436 A struct cannot be abstract or extend a base class.");
            builder.advanceLexer();
            parseTypeReference(builder);
        }
        if (builder.getTokenType() == FrogletTokenTypes.COLON) {
            builder.advanceLexer();
            parseTypeList(builder);
        }
        if (builder.getTokenType() != FrogletTokenTypes.LEFT_BRACE) {
            builder.error("Expected a class body.");
            marker.done(FrogletElementTypes.CLASS_DECLARATION);
            return;
        }
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            if (isFunctionDeclarationStart(builder)) {
                parseFunction(
                    builder,
                    struct ? FunctionContext.STRUCT : abstractClass ? FunctionContext.ABSTRACT_CLASS :
                        FunctionContext.CONCRETE_CLASS
                );
            } else if (builder.getTokenType() == FrogletTokenTypes.INIT_KEYWORD) {
                parseConstructor(builder, true);
            } else if (isClassFieldDeclarationStart(builder)) {
                parseVariable(builder, FrogletElementTypes.FIELD_DECLARATION);
            } else if (builder.getTokenType() == FrogletTokenTypes.NEW_LINE ||
                builder.getTokenType() == FrogletTokenTypes.SEMICOLON) {
                builder.advanceLexer();
            } else {
                builder.error("FLET1106 A class body can contain only fields and methods.");
                builder.advanceLexer();
            }
        }
        if (builder.getTokenType() == FrogletTokenTypes.RIGHT_BRACE) {
            builder.advanceLexer();
        }
        if (struct && abstractClass) builder.error("FLET1436 A struct cannot be abstract or extend a base class.");
        marker.done(struct ? FrogletElementTypes.STRUCT_DECLARATION : FrogletElementTypes.CLASS_DECLARATION);
    }

    private void parseInterface(PsiBuilder builder, boolean moduleScope) {
        PsiBuilder.Marker marker = builder.mark();
        if (!moduleScope) {
            builder.error("FLET1401 Interfaces are only allowed at module scope.");
        }
        builder.advanceLexer();
        if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
        else builder.error("Expected an interface name.");
        if (builder.getTokenType() == FrogletTokenTypes.COLON) {
            builder.advanceLexer();
            parseTypeList(builder);
        }
        if (builder.getTokenType() != FrogletTokenTypes.LEFT_BRACE) {
            builder.error("Expected an interface body.");
            marker.done(FrogletElementTypes.INTERFACE_DECLARATION);
            return;
        }
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            if (isFunctionDeclarationStart(builder)) {
                parseFunction(builder, FunctionContext.INTERFACE);
            } else if (builder.getTokenType() == FrogletTokenTypes.INIT_KEYWORD) {
                builder.error("FLET1419 An interface cannot declare a constructor.");
                parseConstructor(builder, true);
            } else if (builder.getTokenType() == FrogletTokenTypes.NEW_LINE ||
                builder.getTokenType() == FrogletTokenTypes.SEMICOLON) {
                builder.advanceLexer();
            } else {
                builder.error("FLET1106 An interface body can contain only methods.");
                builder.advanceLexer();
            }
        }
        if (builder.getTokenType() == FrogletTokenTypes.RIGHT_BRACE) builder.advanceLexer();
        marker.done(FrogletElementTypes.INTERFACE_DECLARATION);
    }

    private void parseTypeList(PsiBuilder builder) {
        if (!isIdentifier(builder.getTokenType())) {
            builder.error("Expected a type name.");
            return;
        }
        parseTypeReference(builder);
        while (builder.getTokenType() == FrogletTokenTypes.COMMA) {
            builder.advanceLexer();
            parseTypeReference(builder);
        }
    }

    private void parseConstructor(PsiBuilder builder, boolean classMember) {
        PsiBuilder.Marker marker = builder.mark();
        if (!classMember) {
            builder.error("FLET1407 Constructors are only allowed directly inside a class.");
        }
        builder.advanceLexer();
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
            parseCallableParameters(builder, false);
        } else {
            builder.error("Expected '(' after 'init'.");
        }
        while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE) {
            builder.advanceLexer();
        }
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
        } else {
            builder.error("Expected a constructor body.");
        }
        marker.done(FrogletElementTypes.CONSTRUCTOR_DECLARATION);
    }

    private void parseVariable(PsiBuilder builder, IElementType declarationType) {
        PsiBuilder.Marker marker = builder.mark();
        while (isText(builder, "private") || isText(builder, "readonly") || isText(builder, "static")) {
            builder.advanceLexer();
        }
        if (builder.getTokenType() == FrogletTokenTypes.REF_KEYWORD) {
            builder.advanceLexer();
        }
        if (isText(builder, "var") || isText(builder, "const")) {
            builder.advanceLexer();
        }
        if (isTypeFirstVariableStart(builder)) {
            parseTypeReference(builder);
            if (isIdentifier(builder.getTokenType())) {
                builder.advanceLexer();
            } else {
                builder.error("Expected a variable name after the type.");
            }
        } else if (isIdentifier(builder.getTokenType())) {
            builder.advanceLexer();
        } else {
            builder.error("Expected a variable name or type.");
            marker.done(declarationType);
            return;
        }
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
            builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
            builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            if (builder.getTokenType() == FrogletTokenTypes.COLON) {
                parseTypeReference(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACKET) {
                parseBracket(builder, isIndexStart(builder));
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE && isLiteralStart(builder)) {
                parseMap(builder);
            } else {
                builder.advanceLexer();
            }
        }
        marker.done(declarationType);
    }

    private void parseBracket(PsiBuilder builder, boolean indexExpression) {
        PsiBuilder.Marker marker = builder.mark();
        boolean sliceExpression = indexExpression && bracketContainsTopLevelColon(builder);
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACKET) {
            if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACKET) {
                parseBracket(builder, isIndexStart(builder));
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                parseBlock(builder, FrogletTokenTypes.RIGHT_PARENTHESIS);
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
                parseMap(builder);
            } else {
                builder.advanceLexer();
            }
        }
        if (builder.getTokenType() == FrogletTokenTypes.RIGHT_BRACKET) builder.advanceLexer();
        if (indexExpression && !sliceExpression && builder.getTokenType() == FrogletTokenTypes.OPERATOR &&
            builder.getTokenText() != null && builder.getTokenText().endsWith("=")) {
            builder.advanceLexer();
            marker.done(FrogletElementTypes.INDEX_ASSIGNMENT);
        } else if (sliceExpression) {
            marker.done(FrogletElementTypes.SLICE_EXPRESSION);
        } else {
            marker.done(indexExpression ? FrogletElementTypes.INDEX_EXPRESSION : FrogletElementTypes.LIST_EXPRESSION);
        }
    }

    private void parseMap(PsiBuilder builder) {
        PsiBuilder.Marker map = builder.mark();
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            if (builder.getTokenType() == FrogletTokenTypes.COMMA ||
                builder.getTokenType() == FrogletTokenTypes.NEW_LINE) {
                builder.advanceLexer();
                continue;
            }
            PsiBuilder.Marker entry = builder.mark();
            while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.COLON &&
                builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) builder.advanceLexer();
            if (builder.getTokenType() == FrogletTokenTypes.COLON) builder.advanceLexer();
            while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.COMMA &&
                builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
                if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACKET) parseBracket(builder, isIndexStart(builder));
                else if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) parseMap(builder);
                else if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS)
                    parseBlock(builder, FrogletTokenTypes.RIGHT_PARENTHESIS);
                else builder.advanceLexer();
            }
            entry.done(FrogletElementTypes.MAP_ENTRY);
            if (builder.getTokenType() == FrogletTokenTypes.COMMA) builder.advanceLexer();
        }
        if (builder.getTokenType() == FrogletTokenTypes.RIGHT_BRACE) builder.advanceLexer();
        map.done(FrogletElementTypes.MAP_EXPRESSION);
    }

    private void parseInterfaceModule(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
        while (builder.getTokenType() == FrogletTokenTypes.DOT) {
            builder.advanceLexer();
            if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
            else builder.error("Expected an interface module name segment.");
        }
        if (builder.getTokenType() == FrogletTokenTypes.SEMICOLON) builder.advanceLexer();
        marker.done(FrogletElementTypes.INTERFACE_MODULE);
    }

    private void parseNativeDeclaration(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        if (isText(builder, "type")) {
            builder.advanceLexer();
            if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
            if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
                builder.advanceLexer();
                while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
                    if (isText(builder, "native")) parseNativeDeclaration(builder);
                    else builder.advanceLexer();
                }
                if (builder.getTokenType() == FrogletTokenTypes.RIGHT_BRACE) builder.advanceLexer();
            }
            marker.done(FrogletElementTypes.NATIVE_TYPE);
            return;
        }
        boolean constructor = isText(builder, "init");
        boolean property = isText(builder, "property");
        boolean event = isText(builder, "event");
        if (constructor || property || event || isText(builder, "fun")) builder.advanceLexer();
        if (isIdentifier(builder.getTokenType())) {
            builder.advanceLexer();
            while (event && builder.getTokenType() == FrogletTokenTypes.DOT) {
                builder.advanceLexer();
                if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
                else builder.error("Expected an event name segment.");
            }
        }
        if ((!property || event || constructor) && builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_PARENTHESIS);
        }
        if (!constructor && builder.getTokenType() == FrogletTokenTypes.COLON) parseTypeReference(builder);
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
            builder.getTokenType() != FrogletTokenTypes.NEW_LINE) builder.advanceLexer();
        if (builder.getTokenType() == FrogletTokenTypes.SEMICOLON) builder.advanceLexer();
        marker.done(constructor ? FrogletElementTypes.NATIVE_CONSTRUCTOR : property
            ? FrogletElementTypes.NATIVE_PROPERTY : event
            ? FrogletElementTypes.NATIVE_EVENT : FrogletElementTypes.NATIVE_FUNCTION);
    }

    private void parseExport(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        if (isFunctionDeclarationStart(builder)) {
            parseFunction(builder, FunctionContext.ORDINARY);
        } else if (isText(builder, "event")) {
            parseEventContract(builder, true);
        } else if (isText(builder, "interface")) {
            parseInterface(builder, true);
        } else if (builder.getTokenType() == FrogletTokenTypes.CLASS_KEYWORD || isText(builder, "struct") ||
            isText(builder, "abstract") && (lookAheadText(builder, 1, "class") ||
                lookAheadText(builder, 1, "struct"))) {
            parseClass(builder, true);
        } else if (isVariableDeclarationStart(builder)) {
            parseVariable(builder, FrogletElementTypes.VARIABLE_DECLARATION);
        } else {
            builder.error("FLET1305 Only functions, entry classes, and typed entry globals can be exported.");
            while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
                builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
                builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
                builder.advanceLexer();
            }
        }
        marker.done(FrogletElementTypes.EXPORT_DECLARATION);
    }

    private void parseFunction(PsiBuilder builder, FunctionContext context) {
        PsiBuilder.Marker marker = builder.mark();
        boolean abstractMethod = false;
        boolean overrideMethod = false;
        // Both modifiers are order-independent: abstract override fun ... and
        // override abstract fun ... are equivalent in Froglet.
        boolean staticMethod = false;
        while (isText(builder, "abstract") || isText(builder, "override") || isText(builder, "static")) {
            if (isText(builder, "abstract")) abstractMethod = true;
            if (isText(builder, "override")) overrideMethod = true;
            if (isText(builder, "static")) staticMethod = true;
            builder.advanceLexer();
        }
        if (!isText(builder, "fun")) {
            builder.error("Expected 'fun' after method modifiers.");
            marker.done(FrogletElementTypes.FUNCTION_DECLARATION);
            return;
        }
        builder.advanceLexer();
        if (isIdentifier(builder.getTokenType())) {
            builder.advanceLexer();
        } else {
            builder.error("Expected a function name.");
        }
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
            parseCallableParameters(builder, false);
        } else {
            builder.error("Expected '(' after the function name.");
        }
        if (builder.getTokenType() == FrogletTokenTypes.COLON) {
            parseTypeReference(builder);
        }
        boolean bodyFollows = bodyFollowsSeparators(builder);
        if (bodyFollows) {
            while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE ||
                builder.getTokenType() == FrogletTokenTypes.SEMICOLON) builder.advanceLexer();
        }
        boolean hasBody = builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE;
        if (hasBody) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
        }
        if (abstractMethod && hasBody) {
            builder.error("FLET1415 An abstract method cannot declare a body.");
        }
        if (context == FunctionContext.INTERFACE && hasBody) {
            builder.error("FLET1416 An interface method cannot declare a body.");
        }
        if (!abstractMethod && !hasBody && context != FunctionContext.INTERFACE) {
            builder.error("FLET1417 A non-abstract function or method requires a body.");
        }
        if (abstractMethod && context == FunctionContext.STRUCT) {
            builder.error("FLET1436 A struct cannot be abstract or extend a base class.");
        } else if (abstractMethod && context != FunctionContext.ABSTRACT_CLASS && context != FunctionContext.INTERFACE) {
            builder.error("FLET1418 Abstract methods are allowed only in abstract classes or interfaces.");
        }
        if (staticMethod && (abstractMethod || overrideMethod)) {
            builder.error("FLET1437 A static method cannot be abstract or override an instance method.");
        }
        if (overrideMethod && context == FunctionContext.INTERFACE) {
            builder.error("FLET1431 An interface method cannot use the override modifier.");
        } else if (overrideMethod && context != FunctionContext.CONCRETE_CLASS &&
            context != FunctionContext.ABSTRACT_CLASS) {
            builder.error("FLET1432 The override modifier is only valid on class methods.");
        }
        marker.done(FrogletElementTypes.FUNCTION_DECLARATION);
    }

    private static boolean bodyFollowsSeparators(PsiBuilder builder) {
        PsiBuilder.Marker probe = builder.mark();
        while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE ||
            builder.getTokenType() == FrogletTokenTypes.SEMICOLON) builder.advanceLexer();
        boolean result = builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE;
        probe.rollbackTo();
        return result;
    }

    private void parseEvent(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.LEFT_PARENTHESIS &&
            builder.getTokenType() != FrogletTokenTypes.NEW_LINE) {
            builder.advanceLexer();
        }
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
            parseCallableParameters(builder, true);
        } else {
            builder.error("Expected event parameters.");
        }
        while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE) builder.advanceLexer();
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
        } else {
            builder.error("Expected an event body.");
        }
        marker.done(FrogletElementTypes.EVENT_DECLARATION);
    }

    private void parseEventContract(PsiBuilder builder, boolean moduleScope) {
        PsiBuilder.Marker marker = builder.mark();
        if (!moduleScope) builder.error("FLET1309 Event contracts are only allowed at module scope.");
        builder.advanceLexer();
        if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
        else builder.error("FLET1262 Expected an event name.");
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
            parseCallableParameters(builder, false);
        } else {
            builder.error("Expected event parameters.");
        }
        if (builder.getTokenType() == FrogletTokenTypes.SEMICOLON) builder.advanceLexer();
        marker.done(FrogletElementTypes.EVENT_DECLARATION);
    }

    private static void parseEmitStatement(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
            builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
            builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            builder.advanceLexer();
        }
        if (builder.getTokenType() == FrogletTokenTypes.SEMICOLON) builder.advanceLexer();
        marker.done(FrogletElementTypes.EMIT_STATEMENT);
    }

    private void parseCallableParameters(PsiBuilder builder, boolean event) {
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.RIGHT_PARENTHESIS) {
            PsiBuilder.Marker parameter = builder.mark();
            if (builder.getTokenType() == FrogletTokenTypes.REF_KEYWORD) {
                if (event) builder.error("FLET1229 Event parameters cannot be ref.");
                builder.advanceLexer();
            }
            if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
            else builder.error("Expected a parameter name.");
            if (builder.getTokenType() == FrogletTokenTypes.COLON) parseTypeReference(builder);
            parameter.done(FrogletElementTypes.PARAMETER);
            if (builder.getTokenType() == FrogletTokenTypes.COMMA) builder.advanceLexer();
            else break;
        }
        if (builder.getTokenType() == FrogletTokenTypes.RIGHT_PARENTHESIS) builder.advanceLexer();
        else builder.error("Expected ')' after parameters.");
    }

    private static void parseReferenceExpression(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.COMMA &&
            builder.getTokenType() != FrogletTokenTypes.RIGHT_PARENTHESIS &&
            builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
            builder.getTokenType() != FrogletTokenTypes.SEMICOLON) {
            builder.advanceLexer();
        }
        marker.done(FrogletElementTypes.REFERENCE_EXPRESSION);
    }

    private void parseSuperExpression(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        if (builder.getTokenType() == FrogletTokenTypes.DOT) {
            builder.advanceLexer();
            if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
            else builder.error("Expected a method name after 'super.'.");
            if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                parseBlock(builder, FrogletTokenTypes.RIGHT_PARENTHESIS);
            }
        }
        marker.done(FrogletElementTypes.SUPER_EXPRESSION);
    }

    private void parseTypeReference(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        if (builder.getTokenType() == FrogletTokenTypes.COLON) {
            builder.advanceLexer();
        }
        String baseName = builder.getTokenText();
        if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
        else builder.error("Expected a type name.");
        // Qualified source types (for example models.Player) are represented by
        // one TYPE_REFERENCE node. Keep the dots in the node so navigation and
        // diagnostics can resolve the complete name instead of only its leaf.
        while (builder.getTokenType() == FrogletTokenTypes.DOT) {
            builder.advanceLexer();
            if (isIdentifier(builder.getTokenType())) builder.advanceLexer();
            else {
                builder.error("Expected a type name after '.'.");
                break;
            }
        }
        if (isOperator(builder, "<")) {
            builder.advanceLexer();
            while (!builder.eof() && !isOperator(builder, ">")) {
                parseTypeReference(builder);
                if (builder.getTokenType() != FrogletTokenTypes.COMMA) break;
                builder.advanceLexer();
            }
            if (isOperator(builder, ">")) builder.advanceLexer();
            else builder.error("Expected '>' after generic type arguments.");
        }
        if (builder.getTokenType() == FrogletTokenTypes.QUESTION) {
            builder.advanceLexer();
            if ("Null".equals(baseName) || "Void".equals(baseName)) {
                builder.error("FLET1235 Null? and Void? are invalid nullable types.");
            }
            if (builder.getTokenType() == FrogletTokenTypes.QUESTION) {
                builder.error("FLET1235 A type can have only one nullable suffix.");
                builder.advanceLexer();
            }
        }
        marker.done(FrogletElementTypes.TYPE_REFERENCE);
    }

    private static boolean isTypeFirstVariableStart(PsiBuilder builder) {
        PsiBuilder.Marker probe = builder.mark();
        boolean typeReference = consumeTypeReferenceProbe(builder);
        boolean result = typeReference && isIdentifier(builder.getTokenType());
        if (result) {
            builder.advanceLexer();
            result = builder.getTokenType() == FrogletTokenTypes.OPERATOR && "=".equals(builder.getTokenText()) ||
                builder.getTokenType() == FrogletTokenTypes.NEW_LINE ||
                builder.getTokenType() == FrogletTokenTypes.SEMICOLON ||
                builder.getTokenType() == FrogletTokenTypes.RIGHT_BRACE || builder.eof();
        }
        probe.rollbackTo();
        return result;
    }

    private static boolean consumeTypeReferenceProbe(PsiBuilder builder) {
        if (!isIdentifier(builder.getTokenType())) return false;
        builder.advanceLexer();
        while (builder.getTokenType() == FrogletTokenTypes.DOT) {
            builder.advanceLexer();
            if (!isIdentifier(builder.getTokenType())) return false;
            builder.advanceLexer();
        }
        if (builder.getTokenType() == FrogletTokenTypes.QUESTION) builder.advanceLexer();
        if (!isOperator(builder, "<")) return true;
        builder.advanceLexer();
        if (!consumeTypeReferenceProbe(builder)) return false;
        while (builder.getTokenType() == FrogletTokenTypes.COMMA) {
            builder.advanceLexer();
            if (!consumeTypeReferenceProbe(builder)) return false;
        }
        if (!isOperator(builder, ">")) return false;
        builder.advanceLexer();
        if (builder.getTokenType() == FrogletTokenTypes.QUESTION) builder.advanceLexer();
        return true;
    }

    private static boolean bracketContainsTopLevelColon(PsiBuilder builder) {
        PsiBuilder.Marker probe = builder.mark();
        int depth = 0;
        boolean colon = false;
        while (!builder.eof()) {
            IElementType type = builder.getTokenType();
            if (type == FrogletTokenTypes.LEFT_BRACKET) depth++;
            else if (type == FrogletTokenTypes.RIGHT_BRACKET && --depth == 0) break;
            else if (depth == 1 && type == FrogletTokenTypes.COLON) colon = true;
            builder.advanceLexer();
        }
        probe.rollbackTo();
        return colon;
    }

    private static boolean isOperator(PsiBuilder builder, String text) {
        return builder.getTokenType() == FrogletTokenTypes.OPERATOR && text.equals(builder.getTokenText());
    }

    private static boolean isIdentifier(IElementType type) {
        return type == FrogletTokenTypes.IDENTIFIER || type == FrogletTokenTypes.TYPE_NAME;
    }

    private static boolean isText(PsiBuilder builder, String text) {
        return text.equals(builder.getTokenText());
    }

    private static boolean lookAheadText(PsiBuilder builder, int steps, String text) {
        PsiBuilder.Marker probe = builder.mark();
        for (int index = 0; index < steps && !builder.eof(); index++) builder.advanceLexer();
        boolean result = isText(builder, text);
        probe.rollbackTo();
        return result;
    }

    private static boolean isLiteralStart(PsiBuilder builder) {
        int offset = builder.getCurrentOffset() - 1;
        CharSequence source = builder.getOriginalText();
        while (offset >= 0 && Character.isWhitespace(source.charAt(offset))) offset--;
        if (offset >= 0 && "=,([:{".indexOf(source.charAt(offset)) >= 0) return true;
        int end = offset + 1;
        while (offset >= 0 && Character.isLetter(source.charAt(offset))) offset--;
        String previousWord = source.subSequence(offset + 1, end).toString();
        return previousWord.equals("return") || previousWord.equals("in");
    }

    private static boolean isIndexStart(PsiBuilder builder) {
        return !isLiteralStart(builder);
    }

    private static boolean isVariableDeclarationStart(PsiBuilder builder) {
        PsiBuilder.Marker probe = builder.mark();
        boolean reference = builder.getTokenType() == FrogletTokenTypes.REF_KEYWORD;
        if (reference) builder.advanceLexer();
        boolean modifier = isText(builder, "var") || isText(builder, "const");
        if (modifier) {
            builder.advanceLexer();
        }
        if (!isIdentifier(builder.getTokenType())) {
            probe.rollbackTo();
            return false;
        }
        PsiBuilder.Marker typeProbe = builder.mark();
        boolean typeReference = consumeTypeReferenceProbe(builder);
        boolean typeFirst = typeReference && isIdentifier(builder.getTokenType());
        if (typeFirst) builder.advanceLexer();
        boolean declaration = typeFirst && isDeclarationBoundary(builder);
        typeProbe.rollbackTo();
        if (!declaration && (modifier || reference)) {
            builder.advanceLexer();
            declaration = builder.getTokenType() == FrogletTokenTypes.COLON ||
                isDeclarationBoundary(builder);
        }
        probe.rollbackTo();
        return declaration;
    }

    private static boolean isClassFieldDeclarationStart(PsiBuilder builder) {
        return isText(builder, "private") || isText(builder, "readonly") || isText(builder, "static") ||
            isVariableDeclarationStart(builder);
    }

    private static boolean isDeclarationBoundary(PsiBuilder builder) {
        return isOperator(builder, "=") || builder.getTokenType() == FrogletTokenTypes.NEW_LINE ||
            builder.getTokenType() == FrogletTokenTypes.SEMICOLON ||
            builder.getTokenType() == FrogletTokenTypes.RIGHT_BRACE || builder.eof();
    }

    private static boolean isFunctionDeclarationStart(PsiBuilder builder) {
        PsiBuilder.Marker probe = builder.mark();
        boolean foundModifier = false;
        while (isText(builder, "abstract") || isText(builder, "override") || isText(builder, "static")) {
            foundModifier = true;
            builder.advanceLexer();
        }
        boolean result = foundModifier || isText(builder, "fun");
        // A modifier must be followed by fun; an identifier named abstract or
        // override remains an ordinary expression/declaration when malformed.
        if (foundModifier) result = isText(builder, "fun");
        probe.rollbackTo();
        return result;
    }

    private record RangeShape(boolean range, int stepOffset) {
    }

    private enum FunctionContext {
        ORDINARY,
        CONCRETE_CLASS,
        ABSTRACT_CLASS,
        STRUCT,
        INTERFACE
    }
}
