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
            if (builder.getTokenType() == FrogletTokenTypes.IMPORT_KEYWORD) {
                if (!moduleScope) {
                    builder.error("FLET1309 Import declarations are only allowed at module scope.");
                }
                parseImport(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.EXPORT_KEYWORD) {
                if (!moduleScope) {
                    builder.error("FLET1309 Export declarations are only allowed at module scope.");
                }
                parseExport(builder);
            } else if (isText(builder, "fun")) {
                parseFunction(builder);
            } else if (builder.getTokenType() == FrogletTokenTypes.CLASS_KEYWORD) {
                parseClass(builder, moduleScope);
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
                parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
            } else if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                parseBlock(builder, FrogletTokenTypes.RIGHT_PARENTHESIS);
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

    private void parseClass(PsiBuilder builder, boolean moduleScope) {
        PsiBuilder.Marker marker = builder.mark();
        if (!moduleScope) {
            builder.error("FLET1401 Classes are only allowed at module scope.");
        }
        builder.advanceLexer();
        if (isIdentifier(builder.getTokenType())) {
            builder.advanceLexer();
        } else {
            builder.error("Expected a class name.");
        }
        if (builder.getTokenType() != FrogletTokenTypes.LEFT_BRACE) {
            builder.error("Expected a class body.");
            marker.done(FrogletElementTypes.CLASS_DECLARATION);
            return;
        }
        builder.advanceLexer();
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            if (isText(builder, "fun")) {
                parseFunction(builder);
            } else if (isText(builder, "var") || isText(builder, "const")) {
                parseField(builder);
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
        marker.done(FrogletElementTypes.CLASS_DECLARATION);
    }

    private void parseField(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        if (isIdentifier(builder.getTokenType())) {
            builder.advanceLexer();
        }
        while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
            builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
            builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
            if (builder.getTokenType() == FrogletTokenTypes.COLON) {
                parseTypeReference(builder);
            } else {
                builder.advanceLexer();
            }
        }
        marker.done(FrogletElementTypes.FIELD_DECLARATION);
    }

    private void parseExport(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        if (isText(builder, "fun")) {
            parseFunction(builder);
        } else {
            builder.error("FLET1305 Only functions can be exported.");
            while (!builder.eof() && builder.getTokenType() != FrogletTokenTypes.NEW_LINE &&
                builder.getTokenType() != FrogletTokenTypes.SEMICOLON &&
                builder.getTokenType() != FrogletTokenTypes.RIGHT_BRACE) {
                builder.advanceLexer();
            }
        }
        marker.done(FrogletElementTypes.EXPORT_DECLARATION);
    }

    private void parseFunction(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        if (isIdentifier(builder.getTokenType())) {
            builder.advanceLexer();
        } else {
            builder.error("Expected a function name.");
        }
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_PARENTHESIS) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_PARENTHESIS);
        } else {
            builder.error("Expected '(' after the function name.");
        }
        if (builder.getTokenType() == FrogletTokenTypes.COLON) {
            parseTypeReference(builder);
        }
        while (builder.getTokenType() == FrogletTokenTypes.NEW_LINE) {
            builder.advanceLexer();
        }
        if (builder.getTokenType() == FrogletTokenTypes.LEFT_BRACE) {
            parseBlock(builder, FrogletTokenTypes.RIGHT_BRACE);
        } else {
            builder.error("Expected a function body.");
        }
        marker.done(FrogletElementTypes.FUNCTION_DECLARATION);
    }

    private void parseTypeReference(PsiBuilder builder) {
        PsiBuilder.Marker marker = builder.mark();
        builder.advanceLexer();
        if (builder.getTokenType() == FrogletTokenTypes.IDENTIFIER ||
            builder.getTokenType() == FrogletTokenTypes.TYPE_NAME) {
            builder.advanceLexer();
        } else {
            builder.error("Expected a type name after ':'.");
        }
        marker.done(FrogletElementTypes.TYPE_REFERENCE);
    }

    private static boolean isIdentifier(IElementType type) {
        return type == FrogletTokenTypes.IDENTIFIER || type == FrogletTokenTypes.TYPE_NAME;
    }

    private static boolean isText(PsiBuilder builder, String text) {
        return text.equals(builder.getTokenText());
    }
}
