package com.frogengine.froglet.modules;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.frogengine.froglet.project.FrogletProjectManifestSupport;
import com.frogengine.froglet.psi.FrogletFile;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.PsiElement;
import org.jetbrains.annotations.NotNull;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Local event-contract diagnostics. Native event availability is read from physical .fleti files when present. */
public final class FrogletEventAnnotator implements Annotator {
    private static final Pattern CONTRACT = Pattern.compile(
        "(?m)\\b(?:export\\s+)?event\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\(([^)]*)\\)"
    );
    private static final Pattern HANDLER = Pattern.compile(
        "(?s)\\bon\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)\\s*\\(([^)]*)\\)\\s*\\{(.*?)\\}"
    );
    private static final Pattern EMIT = Pattern.compile(
        "(?s)\\bemit\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)\\s*\\(([^)]*)\\)"
    );

    @Override
    public void annotate(@NotNull PsiElement element, @NotNull AnnotationHolder holder) {
        if (!(element instanceof FrogletFile file) || file.getName().endsWith(".fleti")) return;
        String source = file.getText();
        Map<String, List<String>> contracts = new LinkedHashMap<>();
        Matcher contractMatcher = CONTRACT.matcher(source);
        while (contractMatcher.find()) {
            String name = contractMatcher.group(1);
            if (contracts.containsKey(name)) {
                error(holder, contractMatcher.start(1), contractMatcher.end(1),
                    "FLET1260 Event contract '" + name + "' is declared more than once.");
                continue;
            }
            List<String> types = parameterTypes(contractMatcher.group(2), holder,
                contractMatcher.start(2));
            contracts.put(name, types);
        }
        Map<String, List<String>> available = new LinkedHashMap<>(contracts);
        for (FrogletModuleResolver.ImportSpec spec : FrogletModuleResolver.imports(file)) {
            for (String importedName : spec.importedNames()) {
                PsiElement importedEvent = FrogletModuleResolver.resolveImportedEvent(file, importedName);
                if (importedEvent != null) {
                    String importedSource = importedEvent.getContainingFile().getText();
                    int declarationStart = importedSource.lastIndexOf("event", importedEvent.getTextOffset());
                    int open = importedSource.indexOf('(', importedEvent.getTextOffset());
                    int close = importedSource.indexOf(')', open);
                    if (open >= 0 && close > open) available.putIfAbsent(importedName,
                        parameterTypes(importedSource.substring(open + 1, close), null, 0, false));
                }
            }
        }
        for (FrogletGeneratedSyntax.EventSymbol symbol : FrogletGeneratedSyntax.EVENT_SYMBOLS) {
            String module = symbol.name().startsWith("runtime.") ? "runtime" : "core";
            if (module.equals("runtime") || FrogletProjectManifestSupport.isAutoIncluded(file, module) ||
                FrogletModuleResolver.includesUnaliasedModule(file, module) || source.contains("import " + module + ".")) {
                available.putIfAbsent(symbol.name(), symbol.parameters().stream().map(parameter -> parameter.type()).toList());
            }
        }
        for (FrogletModuleResolver.IncludeSpec include : FrogletModuleResolver.includes(file)) {
            if (include.alias() != null) {
                for (FrogletGeneratedSyntax.EventSymbol symbol : FrogletGeneratedSyntax.EVENT_SYMBOLS) {
                    String module = symbol.name().startsWith("runtime.") ? "runtime" : "core";
                    if (!module.equals(include.moduleName())) continue;
                    String member = symbol.name();
                    available.putIfAbsent(include.alias() + "." + member,
                        symbol.parameters().stream().map(parameter -> parameter.type()).toList());
                }
                for (FrogletModuleResolver.ResolvedSymbol symbol :
                    FrogletModuleResolver.resolveIncludedSymbols(file, include.withAlias(null))) {
                    PsiElement declaration = FrogletModuleResolver.resolveAliasEvent(file, include.alias(), symbol.name());
                    if (declaration == null) continue;
                    String text = declaration.getContainingFile().getText();
                    int open = text.indexOf('(', declaration.getTextOffset());
                    int close = text.indexOf(')', open);
                    if (open >= 0 && close > open) {
                        available.putIfAbsent(include.alias() + "." + symbol.name(),
                            nativeParameterTypes(text.substring(open, close + 1)));
                    }
                }
            } else {
                for (FrogletModuleResolver.ResolvedSymbol symbol :
                    FrogletModuleResolver.resolveIncludedSymbols(file, include)) {
                    PsiElement declaration = FrogletModuleResolver.resolveIncludedElement(file, symbol.name());
                    if (declaration == null) continue;
                    String text = declaration.getContainingFile().getText();
                    int open = text.indexOf('(', declaration.getTextOffset());
                    int close = text.indexOf(')', open);
                    if (open >= 0 && close > open) {
                        available.putIfAbsent(symbol.name(), nativeParameterTypes(text.substring(open, close + 1)));
                    }
                }
            }
        }
        for (String module : FrogletInterfaceSupport.registeredModules(file.getProject()).keySet()) {
            if (!FrogletProjectManifestSupport.isAutoIncluded(file, module) &&
                !FrogletModuleResolver.includesUnaliasedModule(file, module) &&
                !source.contains("import " + module + ".")) continue;
            for (var declaration : FrogletInterfaceSupport.events(file.getProject(), module)) {
                if (declaration.getName() != null) available.putIfAbsent(declaration.getName(),
                    nativeParameterTypes(declaration.getText()));
            }
        }
        Matcher handlerMatcher = HANDLER.matcher(source);
        while (handlerMatcher.find()) {
            String name = handlerMatcher.group(1);
            List<String> expected = available.get(name);
            if (expected == null) {
                error(holder, handlerMatcher.start(1), handlerMatcher.end(1),
                    "FLET1262 Event '" + name + "' is not available in this module.");
                continue;
            }
            List<String> actual = parameterTypes(handlerMatcher.group(2), holder,
                handlerMatcher.start(2), false);
            if (actual.size() != expected.size()) {
                error(holder, handlerMatcher.start(1), handlerMatcher.end(1),
                    "FLET1263 Event '" + name + "' parameter count does not match its contract.");
            }
            for (int index = 0; index < Math.min(actual.size(), expected.size()); index++) {
                if (!actual.get(index).equals("Any") && !actual.get(index).equals(expected.get(index))) {
                    error(holder, handlerMatcher.start(1), handlerMatcher.end(1),
                        "FLET1264 Event handler parameter type must be " + expected.get(index) + ".");
                }
            }
            if (Pattern.compile("(?s)\\breturn\\s+(?![;}])").matcher(handlerMatcher.group(3)).find()) {
                error(holder, handlerMatcher.start(1), handlerMatcher.end(1),
                    "FLET1266 Event handlers cannot return a value.");
            }
        }
        Matcher emitMatcher = EMIT.matcher(source);
        while (emitMatcher.find()) {
            String name = emitMatcher.group(1);
            List<String> expected = available.get(name);
            if (expected == null) {
                error(holder, emitMatcher.start(1), emitMatcher.end(1),
                    "FLET1262 Event '" + name + "' is not available in this module.");
            } else if (name.startsWith("game.") || name.startsWith("runtime.") ||
                isAliasedNativeEvent(file, name)) {
                error(holder, emitMatcher.start(1), emitMatcher.end(1),
                    "FLET1265 Native event '" + name + "' cannot be emitted by Froglet code.");
            } else if (source.matches("(?s).*\\bimport\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*\\." +
                Pattern.quote(name) + "\\s*;?.*") || isAliasedImportedEvent(file, name)) {
                error(holder, emitMatcher.start(1), emitMatcher.end(1),
                    "FLET1267 Event '" + name + "' can only be emitted by its declaring module.");
            }
            if (expected != null && argumentCount(emitMatcher.group(2)) != expected.size()) {
                error(holder, emitMatcher.start(1), emitMatcher.end(1),
                    "FLET1263 Event '" + name + "' argument count does not match its contract.");
            }
        }
    }

    private static List<String> parameterTypes(String text, AnnotationHolder holder, int baseOffset) {
        return parameterTypes(text, holder, baseOffset, true);
    }

    private static List<String> parameterTypes(String text, AnnotationHolder holder, int baseOffset, boolean requireType) {
        List<String> result = new ArrayList<>();
        if (text.strip().isEmpty()) return result;
        for (String parameter : text.split(",")) {
            String[] parts = parameter.trim().split("\\s*:\\s*", 2);
            if (parts.length < 2) {
                result.add("Any");
                if (requireType) error(holder, baseOffset, Math.max(1, parameter.trim().length()),
                    "FLET1261 Event contract parameters require types.");
            } else result.add(parts[1].trim());
        }
        return result;
    }

    private static List<String> nativeParameterTypes(String declaration) {
        int open = declaration.indexOf('('), close = declaration.indexOf(')', open);
        if (open < 0 || close < 0) return List.of();
        return parameterTypes(declaration.substring(open + 1, close), null, 0, false);
    }

    private static int argumentCount(String text) {
        if (text.strip().isEmpty()) return 0;
        return text.split(",").length;
    }

    private static boolean isAliasedNativeEvent(FrogletFile file, String name) {
        int dot = name.indexOf('.');
        if (dot <= 0) return false;
        PsiElement declaration = FrogletModuleResolver.resolveAliasEvent(file,
            name.substring(0, dot), name.substring(dot + 1));
        return declaration instanceof com.frogengine.froglet.psi.FrogletNativeDeclaration nativeDeclaration &&
            nativeDeclaration.isEventDeclaration();
    }

    private static boolean isAliasedImportedEvent(FrogletFile file, String name) {
        int dot = name.indexOf('.');
        if (dot <= 0) return false;
        return FrogletModuleResolver.resolveAliasEvent(file,
            name.substring(0, dot), name.substring(dot + 1)) != null;
    }

    private static void error(AnnotationHolder holder, int start, int end, String message) {
        if (holder == null) return;
        holder.newAnnotation(HighlightSeverity.ERROR, message)
            .range(new TextRange(start, Math.max(start + 1, end))).create();
    }
}
