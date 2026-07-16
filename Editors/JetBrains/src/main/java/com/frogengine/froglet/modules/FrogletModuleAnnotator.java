package com.frogengine.froglet.modules;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.classes.FrogletClassSupport;
import com.frogengine.froglet.intentions.AddFrogletImportIntention;
import com.frogengine.froglet.project.FrogletProjectManifestSupport;
import com.frogengine.froglet.psi.FrogletElementTypes;
import com.frogengine.froglet.psi.FrogletFile;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.psi.FrogletVariableDeclaration;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.psi.PsiElement;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;

import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class FrogletModuleAnnotator implements Annotator {
    @Override
    public void annotate(@NotNull PsiElement element, @NotNull AnnotationHolder holder) {
        if (!(element instanceof FrogletFile file) || file.getVirtualFile() == null) {
            return;
        }

        Matcher useMatcher = Pattern.compile("(?m)^\\s*use\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)")
            .matcher(file.getText());
        Set<String> usedFeatures = new HashSet<>();
        while (useMatcher.find()) {
            if (!usedFeatures.add(useMatcher.group(1))) {
                holder.newAnnotation(HighlightSeverity.ERROR,
                        "FLET1606 Feature '" + useMatcher.group(1) + "' is used more than once in this source module.")
                    .range(new com.intellij.openapi.util.TextRange(useMatcher.start(1), useMatcher.end(1)))
                    .create();
            }
        }

        Set<String> localNames = new HashSet<>();
        Set<String> exportedNames = new HashSet<>();
        for (FrogletFunctionDeclaration function :
            PsiTreeUtil.findChildrenOfType(file, FrogletFunctionDeclaration.class)) {
            if (function.isAtModuleScope() && function.getName() != null) {
                localNames.add(function.getName());
                if (function.isExported() && !exportedNames.add(function.getName()) &&
                    function.getNameIdentifier() != null) {
                    holder.newAnnotation(
                            HighlightSeverity.ERROR,
                            "FLET1304 Export '" + function.getName() + "' is already declared."
                        )
                        .range(function.getNameIdentifier())
                        .create();
                }
            }
        }
        for (FrogletClassDeclaration declaration : FrogletClassSupport.classes(file)) {
            if (declaration.getName() == null) continue;
            localNames.add(declaration.getName());
            if (declaration.isExported() && !exportedNames.add(declaration.getName()) &&
                declaration.getNameIdentifier() != null) {
                holder.newAnnotation(
                        HighlightSeverity.ERROR,
                        "FLET1304 Export '" + declaration.getName() + "' is already declared."
                    )
                    .range(declaration.getNameIdentifier())
                    .create();
            }
        }
        for (FrogletVariableDeclaration variable :
            PsiTreeUtil.findChildrenOfType(file, FrogletVariableDeclaration.class)) {
            if (!variable.isAtModuleScope() || variable.getName() == null) continue;
            localNames.add(variable.getName());
            if (variable.isExported() && !variable.hasExplicitType() && variable.getNameIdentifier() != null) {
                holder.newAnnotation(
                        HighlightSeverity.ERROR,
                        "FLET1305 Exported globals must have an explicit type."
                    )
                    .range(variable.getNameIdentifier())
                    .create();
            }
            if (variable.isExported() && !exportedNames.add(variable.getName()) &&
                variable.getNameIdentifier() != null) {
                holder.newAnnotation(
                        HighlightSeverity.ERROR,
                        "FLET1304 Export '" + variable.getName() + "' is already declared."
                    )
                    .range(variable.getNameIdentifier())
                    .create();
            }
        }

        FrogletModuleResolver.ImportSpec firstSourceImport = null;
        Set<String> explicitImportedNames = new HashSet<>();
        Map<String, com.intellij.psi.PsiFile> importedSourceTypes = new LinkedHashMap<>();
        for (FrogletModuleResolver.ImportSpec spec : FrogletModuleResolver.imports(file)) {
            if (spec.braceDepth() > 0) {
                error(holder, spec, "FLET1309 Import declarations are only allowed at module scope.");
                continue;
            }
            if (spec.grouped() && spec.importedNames().isEmpty()) {
                error(holder, spec, "FLET1105 A grouped import must contain at least one symbol.");
                continue;
            }
            if (spec.moduleSegments().isEmpty() || (!spec.wildcard() && spec.importedNames().isEmpty())) {
                error(holder, spec, "FLET1301 Import paths must contain a module and a symbol.");
                continue;
            }
            for (FrogletModuleResolver.ResolvedSymbol symbol : FrogletModuleResolver.resolveSymbols(file, spec)) {
                explicitImportedNames.add(symbol.name());
                if (!localNames.add(symbol.name())) {
                    error(holder, spec, "FLET1308 Imported name conflicts with another module-scope name.");
                    continue;
                }
                FrogletModuleResolver.ImportResolution resolution = symbol.resolution();
                switch (resolution.kind()) {
                case NATIVE -> {
                    // Exact native paths take precedence over source-module lookup.
                }
                case SOURCE_EXPORTED -> {
                    if (resolution.moduleFile() != null &&
                        FrogletModuleResolver.exportedTypes(resolution.moduleFile()).stream().anyMatch(type ->
                            type instanceof com.intellij.psi.PsiNamedElement named &&
                                symbol.name().equals(named.getName()))) {
                        com.intellij.psi.PsiFile previous = importedSourceTypes.putIfAbsent(
                            symbol.name(), resolution.moduleFile());
                        if (previous != null && previous != resolution.moduleFile()) {
                            error(holder, spec,
                                "FLET1310 Imported source type '" + symbol.name() +
                                    "' conflicts with a distinct source type from another module.");
                        }
                    }
                    if (firstSourceImport == null) {
                        firstSourceImport = spec;
                    }
                    if (resolution.moduleFile() != null &&
                        FrogletModuleResolver.hasInvalidImportedTopLevel(resolution.moduleFile())) {
                        error(holder, spec, "FLET1307 Imported modules may contain only imports and functions.");
                    }
                    if (resolution.moduleFile() != null &&
                        !FrogletClassSupport.exportedGlobals(resolution.moduleFile()).isEmpty()) {
                        error(
                            holder,
                            spec,
                            "FLET1305 Imported source modules can export functions, classes, structs, and interfaces; " +
                                "exported globals remain entry-only."
                        );
                    }
                }
                case SOURCE_PRIVATE -> error(
                    holder,
                    spec,
                    "FLET1306 Source function '" + symbol.name() + "' is private."
                );
                case MISSING_SYMBOL -> error(
                    holder,
                    spec,
                    "FLET1306 Source module does not export '" + symbol.name() + "'."
                );
                case MISSING_MODULE -> error(holder, spec, "FLET1302 Imported source module cannot be read.");
                case INVALID -> error(holder, spec, "FLET1301 Invalid import path.");
                }
            }
        }

        Set<String> includeAliases = new HashSet<>();
        for (FrogletModuleResolver.IncludeSpec include : FrogletModuleResolver.includes(file)) {
            if (include.braceDepth() > 0) {
                error(holder, include, "FLET1309 Include declarations are only allowed at module scope.");
                continue;
            }
            if (include.moduleSegments().isEmpty()) {
                error(holder, include, "FLET1301 Include paths must contain a module name.");
                continue;
            }
            if (include.alias() != null) {
                if (!includeAliases.add(include.alias()) || localNames.contains(include.alias())) {
                    error(holder, include,
                        "FLET1308 Include alias '" + include.alias() + "' conflicts with another name.");
                }
                continue;
            }
            for (FrogletModuleResolver.ResolvedSymbol symbol :
                FrogletModuleResolver.resolveIncludedSymbols(file, include)) {
                explicitImportedNames.add(symbol.name());
                if (includeAliases.contains(symbol.name()) || !localNames.add(symbol.name())) {
                    error(holder, include,
                        "FLET1308 Included name '" + symbol.name() + "' conflicts with another name.");
                }
            }
        }

        // Source types are identified by their declared name. Importing two
        // distinct declarations is ambiguous even when they came through
        // different module aliases (FLET1310).
        for (FrogletModuleResolver.IncludeSpec include : FrogletModuleResolver.includes(file)) {
            for (PsiElement type : FrogletModuleResolver.exportedTypesForInclude(file, include)) {
                if (!(type instanceof com.intellij.psi.PsiNamedElement named) || named.getName() == null) continue;
                com.intellij.psi.PsiFile moduleFile = type.getContainingFile();
                com.intellij.psi.PsiFile previous = importedSourceTypes.putIfAbsent(named.getName(), moduleFile);
                if (previous != null && previous != moduleFile) {
                    error(holder, include,
                        "FLET1310 Imported source type '" + named.getName() +
                            "' conflicts with a distinct source type from another module.");
                }
            }
        }

        // Include aliases are module-wide namespaces and cannot be shadowed by a local
        // variable, parameter, or ref alias (the compiler reports FLET1308 in all scopes).
        for (String alias : includeAliases) {
            java.util.regex.Pattern shadow = java.util.regex.Pattern.compile(
                "(?m)(?:\\b(?:var|const|ref|using|private|readonly|static)\\s+(?:[\\p{L}_][\\p{L}\\p{Nd}_]*\\s+)?|" +
                    "\\b(?:fun|on|init|event|catch|for)\\s*(?:[\\p{L}_][\\p{L}\\p{Nd}_]*\\s*)?\\([^)]*|" +
                    "\\b(?:[A-Z][\\p{L}\\p{Nd}_]*(?:<[^>]+>)?\\??)\\s+)\\b" +
                    java.util.regex.Pattern.quote(alias) + "\\b"
            );
            java.util.regex.Matcher matcher = shadow.matcher(file.getText());
            while (matcher.find()) {
                int start = matcher.start() + matcher.group().lastIndexOf(alias);
                holder.newAnnotation(
                        HighlightSeverity.ERROR,
                        "FLET1308 Local declaration '" + alias + "' conflicts with an include alias."
                    )
                    .range(new com.intellij.openapi.util.TextRange(start, start + alias.length()))
                    .create();
            }
        }

        Set<String> automaticNames = new LinkedHashSet<>();
        for (String includedModule : FrogletProjectManifestSupport.effectiveManifest(file).autoIncludes()) {
            if (FrogletProjectManifestSupport.isExcluded(file.getText(), includedModule)) continue;
            for (FrogletGeneratedSyntax.NativeSymbol symbol : FrogletGeneratedSyntax.NATIVE_SYMBOLS) {
                if (!symbol.module().equals(includedModule) || explicitImportedNames.contains(symbol.name())) continue;
                if (!automaticNames.add(symbol.name())) {
                    int end = Math.min(1, file.getTextLength());
                    holder.newAnnotation(
                            HighlightSeverity.ERROR,
                            "FLET1308 Auto-included function name '" + symbol.name() + "' is ambiguous."
                        )
                        .range(new com.intellij.openapi.util.TextRange(0, end))
                        .create();
                }
            }
        }

        for (PsiElement exclude : PsiTreeUtil.collectElements(file, candidate ->
            candidate.getNode() != null && candidate.getNode().getElementType() ==
                FrogletElementTypes.EXCLUDE_DECLARATION)) {
            if (!(exclude.getParent() instanceof FrogletFile)) {
                holder.newAnnotation(
                        HighlightSeverity.ERROR,
                        "FLET1309 Exclude declarations are only allowed at module scope."
                    )
                    .range(exclude)
                    .create();
            }
        }

        if (firstSourceImport != null && FrogletModuleResolver.hasImportCycle(file)) {
            error(holder, firstSourceImport, "FLET1303 Source import cycle detected.");
        }
        validateCalls(file, holder);
    }

    private static void validateCalls(FrogletFile file, AnnotationHolder holder) {
        List<FrogletModuleResolver.AutoImportCandidate> sourceCandidates =
            FrogletModuleResolver.sourceAutoImportCandidates(file);
        for (PsiElement element : PsiTreeUtil.collectElements(file, candidate ->
            candidate.getFirstChild() == null && candidate.getNode() != null &&
                (candidate.getNode().getElementType() == com.frogengine.froglet.psi.FrogletTokenTypes.IDENTIFIER ||
                    candidate.getNode().getElementType() == com.frogengine.froglet.psi.FrogletTokenTypes.TYPE_NAME))) {
            if (!isDirectCallTarget(element) || isDeclarationName(element) ||
                isEventCall(file, element) || isVisibleCall(file, element.getText())) {
                continue;
            }
            var annotation = holder.newAnnotation(
                HighlightSeverity.ERROR,
                "FLET1204 Undefined function '" + element.getText() + "'."
            ).range(element);
            for (FrogletGeneratedSyntax.NativeSymbol symbol : FrogletGeneratedSyntax.NATIVE_SYMBOLS) {
                if (symbol.name().equals(element.getText())) {
                    annotation = annotation.withFix(new AddFrogletImportIntention(
                        symbol.module() + "." + symbol.name()
                    ));
                }
            }
            for (FrogletModuleResolver.AutoImportCandidate candidate : sourceCandidates) {
                if (candidate.name().equals(element.getText())) {
                    annotation = annotation.withFix(new AddFrogletImportIntention(candidate.qualifiedName()));
                }
            }
                annotation.create();
            }
        // Qualified calls are resolved through include aliases. They are intentionally
        // checked separately from direct calls (the latter must remain compatible with
        // instance/member calls and type-qualified static members).
        for (PsiElement element : PsiTreeUtil.collectElements(file, candidate ->
            candidate.getFirstChild() == null && candidate.getNode() != null &&
                (candidate.getNode().getElementType() == com.frogengine.froglet.psi.FrogletTokenTypes.IDENTIFIER ||
                    candidate.getNode().getElementType() == com.frogengine.froglet.psi.FrogletTokenTypes.TYPE_NAME))) {
            if (!isQualifiedCallTarget(element) || isEventCall(file, element)) continue;
            String receiver = qualifiedReceiver(file, element);
            if (receiver == null || FrogletModuleResolver.resolveIncludeAlias(file, receiver) == null) continue;
            if (FrogletModuleResolver.resolveAliasMember(file, receiver, element.getText()) != null) continue;
            holder.newAnnotation(
                    HighlightSeverity.ERROR,
                    "FLET1204 Undefined function '" + receiver + "." + element.getText() + "'."
                )
                .range(element)
                .create();
        }
    }

    private static boolean isVisibleCall(FrogletFile file, String name) {
        if (FrogletModuleResolver.findLocalFunction(file, name) != null ||
            FrogletModuleResolver.resolveImportedElement(file, name) != null ||
            FrogletClassSupport.findClass(file, name) != null) {
            return true;
        }
        return FrogletGeneratedSyntax.NATIVE_SYMBOLS.stream().anyMatch(symbol ->
            symbol.name().equals(name) && FrogletProjectManifestSupport.isAutoIncluded(file, symbol.module()));
    }

    private static boolean isEventCall(FrogletFile file, PsiElement element) {
        String source = file.getText();
        int start = element.getTextOffset();
        int lineStart = source.lastIndexOf('\n', Math.max(0, start - 1)) + 1;
        String prefix = source.substring(lineStart, start);
        if (prefix.matches("(?s).*\\b(?:on|emit)\\s*$")) return true;
        if (prefix.matches("(?s).*\\b(?:on|emit)\\s+[\\p{L}_][\\p{L}\\p{Nd}_]*\\s*\\.$")) return true;
        return source.substring(0, Math.min(source.length(), start + element.getTextLength()))
            .matches("(?s).*\\b(?:export\\s+)?event\\s+" +
                java.util.regex.Pattern.quote(element.getText()) + "\\s*\\([^)]*$");
    }

    private static boolean isDeclarationName(PsiElement element) {
        FrogletFunctionDeclaration function = PsiTreeUtil.getParentOfType(
            element,
            FrogletFunctionDeclaration.class,
            false
        );
        return function != null && function.getNameIdentifier() == element;
    }

    private static boolean isDirectCallTarget(PsiElement element) {
        String source = element.getContainingFile().getText();
        int after = element.getTextRange().getEndOffset();
        while (after < source.length() && Character.isWhitespace(source.charAt(after))) after++;
        if (after >= source.length() || source.charAt(after) != '(') return false;
        int lineStart = source.lastIndexOf('\n', Math.max(0, element.getTextOffset() - 1)) + 1;
        String prefix = source.substring(lineStart, element.getTextOffset());
        return !prefix.matches("(?s).*\\.\\s*$") && !prefix.matches("(?s).*\\bfun\\s*$");
    }

    private static boolean isQualifiedCallTarget(PsiElement element) {
        String source = element.getContainingFile().getText();
        int after = element.getTextRange().getEndOffset();
        while (after < source.length() && Character.isWhitespace(source.charAt(after))) after++;
        if (after >= source.length() || source.charAt(after) != '(') return false;
        int before = element.getTextRange().getStartOffset() - 1;
        while (before >= 0 && Character.isWhitespace(source.charAt(before))) before--;
        return before >= 0 && source.charAt(before) == '.';
    }

    private static String qualifiedReceiver(FrogletFile file, PsiElement element) {
        String source = file.getText();
        int cursor = element.getTextRange().getStartOffset() - 1;
        while (cursor >= 0 && Character.isWhitespace(source.charAt(cursor))) cursor--;
        if (cursor < 0 || source.charAt(cursor) != '.') return null;
        cursor--;
        while (cursor >= 0 && Character.isWhitespace(source.charAt(cursor))) cursor--;
        int end = cursor + 1;
        while (cursor >= 0 && (Character.isLetterOrDigit(source.charAt(cursor)) || source.charAt(cursor) == '_')) cursor--;
        return source.substring(cursor + 1, end);
    }

    private static void error(
        AnnotationHolder holder,
        FrogletModuleResolver.ImportSpec spec,
        String message
    ) {
        holder.newAnnotation(HighlightSeverity.ERROR, message)
            .range(spec.range())
            .create();
    }

    private static void error(
        AnnotationHolder holder,
        FrogletModuleResolver.IncludeSpec spec,
        String message
    ) {
        holder.newAnnotation(HighlightSeverity.ERROR, message)
            .range(spec.range())
            .create();
    }
}
