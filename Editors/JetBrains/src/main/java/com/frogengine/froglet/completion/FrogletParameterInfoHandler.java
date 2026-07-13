package com.frogengine.froglet.completion;

import com.frogengine.froglet.classes.FrogletClassSupport;
import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletConstructorDeclaration;
import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.lang.parameterInfo.CreateParameterInfoContext;
import com.intellij.lang.parameterInfo.ParameterInfoHandler;
import com.intellij.lang.parameterInfo.ParameterInfoUIContext;
import com.intellij.lang.parameterInfo.UpdateParameterInfoContext;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.Nullable;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Deque;
import java.util.List;

public final class FrogletParameterInfoHandler
    implements ParameterInfoHandler<PsiElement, FrogletParameterInfoHandler.SignatureInfo> {
    @Override
    public @Nullable PsiElement findElementForParameterInfo(CreateParameterInfoContext context) {
        CallSite call = findCall(context.getFile().getText(), context.getOffset());
        SignatureInfo signature = call == null ? null : signature(context.getFile(), call.name());
        if (call == null || signature == null) {
            return null;
        }
        context.setItemsToShow(new Object[]{signature});
        return context.getFile().findElementAt(call.openParenthesis());
    }

    @Override
    public void showParameterInfo(PsiElement element, CreateParameterInfoContext context) {
        context.showHint(element, element.getTextOffset() + 1, this);
    }

    @Override
    public @Nullable PsiElement findElementForUpdatingParameterInfo(UpdateParameterInfoContext context) {
        CallSite call = findCall(context.getFile().getText(), context.getOffset());
        return call == null || signature(context.getFile(), call.name()) == null
            ? null
            : context.getFile().findElementAt(call.openParenthesis());
    }

    @Override
    public void updateParameterInfo(PsiElement element, UpdateParameterInfoContext context) {
        CallSite call = findCall(context.getFile().getText(), context.getOffset());
        if (call == null) {
            context.removeHint();
            return;
        }
        context.setCurrentParameter(call.parameterIndex());
        context.setParameterOwner(element);
    }

    @Override
    public void updateUI(
        SignatureInfo signatureInfo,
        ParameterInfoUIContext context
    ) {
        String signature = signatureInfo.signature();
        int parameterIndex = context.getCurrentParameterIndex();
        int highlightStart = -1;
        int highlightEnd = -1;
        if (parameterIndex >= 0 && parameterIndex < signatureInfo.parameterNames().size()) {
            String parameterName = signatureInfo.parameterNames().get(parameterIndex);
            highlightStart = signature.indexOf(parameterName, signature.indexOf('('));
            if (highlightStart >= 0) {
                int comma = signature.indexOf(',', highlightStart);
                int close = signature.indexOf(')', highlightStart);
                highlightEnd = comma >= 0 && comma < close ? comma : close;
            }
        }
        context.setupUIComponentPresentation(
            signature,
            highlightStart,
            highlightEnd,
            false,
            false,
            false,
            context.getDefaultParameterColor()
        );
    }

    private static @Nullable SignatureInfo signature(PsiFile file, String name) {
        FrogletClassDeclaration declaration = FrogletClassSupport.findClass(file, name);
        if (declaration != null) {
            FrogletConstructorDeclaration constructor = FrogletClassSupport.constructor(declaration);
            return constructor == null
                ? new SignatureInfo(name + "(): " + name, List.of())
                : new SignatureInfo(
                    constructor.getSignature(name),
                    constructor.getParameters().stream().map(FrogletConstructorDeclaration.Parameter::name).toList()
                );
        }
        FrogletSymbolScanner.FunctionSymbol sourceFunction = FrogletSymbolScanner.scan(
            file.getText(), file.getTextLength()
        ).functions().get(name);
        if (sourceFunction != null) {
            return new SignatureInfo(
                sourceFunction.signature(),
                sourceFunction.parameters().stream().map(FrogletSymbolScanner.ValueSymbol::name).toList()
            );
        }
        FrogletGeneratedSyntax.NativeSymbol nativeSymbol = FrogletGeneratedSyntax.NATIVE_SYMBOLS.stream()
            .filter(symbol -> symbol.name().equals(name))
            .findFirst()
            .orElse(null);
        return nativeSymbol == null
            ? null
            : new SignatureInfo(
                nativeSymbol.signature(),
                nativeSymbol.parameters().stream().map(FrogletGeneratedSyntax.NativeParameter::name).toList()
            );
    }

    static @Nullable CallSite findCall(String source, int caretOffset) {
        List<Token> tokens = lex(source);
        Deque<Integer> openParentheses = new ArrayDeque<>();
        for (int index = 0; index < tokens.size() && tokens.get(index).start() < caretOffset; index++) {
            if (tokens.get(index).type() == FrogletTokenTypes.LEFT_PARENTHESIS) {
                openParentheses.push(index);
            } else if (tokens.get(index).type() == FrogletTokenTypes.RIGHT_PARENTHESIS &&
                !openParentheses.isEmpty()) {
                openParentheses.pop();
            }
        }
        if (openParentheses.isEmpty()) {
            return null;
        }
        int openIndex = openParentheses.peek();
        int nameIndex = openIndex - 1;
        if (nameIndex < 0 || !isIdentifier(tokens.get(nameIndex).type()) ||
            nameIndex > 0 && tokens.get(nameIndex - 1).type() == FrogletTokenTypes.DOT) {
            return null;
        }
        if (nameIndex > 0 && List.of("fun", "init", "on").contains(tokens.get(nameIndex - 1).text())) {
            return null;
        }
        int parameterIndex = 0;
        int depth = 0;
        for (int index = openIndex + 1; index < tokens.size() && tokens.get(index).start() < caretOffset; index++) {
            IElementType type = tokens.get(index).type();
            if (type == FrogletTokenTypes.LEFT_PARENTHESIS) {
                depth++;
            } else if (type == FrogletTokenTypes.RIGHT_PARENTHESIS && depth > 0) {
                depth--;
            } else if (type == FrogletTokenTypes.COMMA && depth == 0) {
                parameterIndex++;
            }
        }
        return new CallSite(tokens.get(nameIndex).text(), tokens.get(openIndex).start(), parameterIndex);
    }

    private static List<Token> lex(CharSequence source) {
        FrogletLexer lexer = new FrogletLexer();
        lexer.start(source);
        List<Token> tokens = new ArrayList<>();
        while (lexer.getTokenType() != null) {
            IElementType type = lexer.getTokenType();
            if (type != TokenType.WHITE_SPACE && type != FrogletTokenTypes.NEW_LINE &&
                type != FrogletTokenTypes.LINE_COMMENT && type != FrogletTokenTypes.BLOCK_COMMENT &&
                type != FrogletTokenTypes.STRING) {
                tokens.add(new Token(type, lexer.getTokenText(), lexer.getTokenStart()));
            }
            lexer.advance();
        }
        return tokens;
    }

    private static boolean isIdentifier(IElementType type) {
        return type == FrogletTokenTypes.IDENTIFIER || type == FrogletTokenTypes.TYPE_NAME;
    }

    record CallSite(String name, int openParenthesis, int parameterIndex) {
    }

    record SignatureInfo(String signature, List<String> parameterNames) {
    }

    private record Token(IElementType type, String text, int start) {
    }
}
