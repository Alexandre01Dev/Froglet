package com.frogengine.froglet.completion;

import com.frogengine.froglet.classes.FrogletClassSupport;
import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.project.FrogletProjectManifestSupport;
import com.frogengine.froglet.modules.FrogletModuleResolver;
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
        if (name.contains(".")) {
            int dot = name.lastIndexOf('.');
            PsiElement declaration = com.frogengine.froglet.modules.FrogletModuleResolver.resolveAliasMember(
                file, name.substring(0, dot), name.substring(dot + 1));
            if (declaration instanceof com.frogengine.froglet.psi.FrogletFunctionDeclaration function) {
                return new SignatureInfo(function.getSignature(), parameterNamesFromSignature(function.getSignature()));
            }
            if (declaration instanceof com.frogengine.froglet.psi.FrogletNativeDeclaration nativeDeclaration) {
                String text = nativeDeclaration.getText().replaceFirst("(?s).*?native\\s+(?:fun|event|init)\\s+", "")
                    .replace(";", "").trim();
                if (nativeDeclaration.isConstructorDeclaration()) {
                    text = nativeDeclaration.getText()
                        .replaceFirst("(?s).*?native\\s+init\\s*", "init")
                        .replace(";", "")
                        .trim();
                    int open = text.indexOf('('), close = text.indexOf(')', open);
                    String parameters = close > open ? text.substring(open + 1, close).trim() : "";
                    String typeName = name.substring(dot + 1);
                    return new SignatureInfo(typeName + "(" + parameters + "): " + typeName,
                        close > open ? parameterNames(parameters) : List.of());
                }
                int open = text.indexOf('('), close = text.indexOf(')', open);
                List<String> parameters = close > open
                    ? parameterNames(text.substring(open + 1, close))
                    : List.of();
                return new SignatureInfo(text, parameters);
            }
        }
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
        com.frogengine.froglet.psi.FrogletNativeDeclaration nativeType =
            com.frogengine.froglet.interfaces.FrogletInterfaceSupport.findType(file.getProject(), name);
        if (nativeType != null) {
            com.frogengine.froglet.psi.FrogletNativeDeclaration constructor =
                com.frogengine.froglet.interfaces.FrogletInterfaceSupport.findConstructor(file.getProject(), name);
            if (constructor != null) {
                String text = constructor.getText().replaceFirst("(?s).*?native\\s+init\\s*", "init");
                int open = text.indexOf('('), close = text.indexOf(')', open);
                String parameters = close > open ? text.substring(open + 1, close).trim() : "";
                return new SignatureInfo(name + "(" + parameters + "): " + name,
                    close > open ? parameterNames(parameters) : List.of());
            }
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
        String source = file.getText();
        java.util.regex.Matcher event = java.util.regex.Pattern.compile(
            "(?m)\\b(?:export\\s+)?event\\s+" + java.util.regex.Pattern.quote(name) + "\\s*\\(([^)]*)\\)"
        ).matcher(source);
        if (event.find()) {
            return new SignatureInfo(name + "(" + event.group(1).trim() + ")",
                parameterNames(event.group(1)));
        }
        for (String module : com.frogengine.froglet.interfaces.FrogletInterfaceSupport
            .registeredModules(file.getProject()).keySet()) {
            if (!FrogletProjectManifestSupport.isAutoIncluded(file, module) &&
                !FrogletModuleResolver.includesUnaliasedModule(file, module) &&
                !source.contains("import " + module + ".")) continue;
            var eventDeclaration = com.frogengine.froglet.interfaces.FrogletInterfaceSupport
                .findEvent(file.getProject(), module, name);
            if (eventDeclaration != null) {
                String text = eventDeclaration.getText().replaceFirst("(?s).*?native\\s+event\\s+", "")
                    .replace(";", "").trim();
                int open = text.indexOf('('), close = text.indexOf(')', open);
                List<String> parameters = close > open
                    ? parameterNames(text.substring(open + 1, close))
                    : List.of();
                return new SignatureInfo(text, parameters);
            }
            var nativeFunction = com.frogengine.froglet.interfaces.FrogletInterfaceSupport
                .findFunction(file.getProject(), module, name);
            if (nativeFunction != null) {
                String text = nativeFunction.getText().replaceFirst("(?s).*?native\\s+fun\\s+", "")
                    .replace(";", "").trim();
                int open = text.indexOf('('), close = text.indexOf(')', open);
                List<String> parameters = close > open
                    ? parameterNames(text.substring(open + 1, close))
                    : List.of();
                return new SignatureInfo(text, parameters);
            }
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

    private static List<String> parameterNamesFromSignature(String signature) {
        int open = signature.indexOf('('), close = signature.indexOf(')', open);
        return close > open ? parameterNames(signature.substring(open + 1, close)) : List.of();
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
        if (nameIndex < 0 || !isIdentifier(tokens.get(nameIndex).type())) {
            return null;
        }
        if (nameIndex > 0 && List.of("fun", "init").contains(tokens.get(nameIndex - 1).text())) {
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
        int firstName = nameIndex;
        while (firstName >= 2 && tokens.get(firstName - 1).type() == FrogletTokenTypes.DOT &&
            isIdentifier(tokens.get(firstName - 2).type())) {
            firstName -= 2;
        }
        StringBuilder callName = new StringBuilder(tokens.get(firstName).text());
        for (int index = firstName + 1; index < nameIndex; index += 2) {
            callName.append('.').append(tokens.get(index + 1).text());
        }
        return new CallSite(callName.toString(), tokens.get(openIndex).start(), parameterIndex);
    }

    private static List<String> parameterNames(String text) {
        if (text == null || text.isBlank()) return List.of();
        return java.util.Arrays.stream(text.split(","))
            .map(parameter -> parameter.trim().replaceFirst("^ref\\s+", "")
                .split("\\s*:\\s*", 2)[0].replace("?", "").trim())
            .filter(name -> !name.isBlank()).toList();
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
