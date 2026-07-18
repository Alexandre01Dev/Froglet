package com.frogengine.froglet.modules;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.classes.FrogletClassSupport;
import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.frogengine.froglet.project.FrogletProjectManifestSupport;
import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletElementTypes;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
import com.frogengine.froglet.psi.FrogletNativeDeclaration;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.openapi.project.ProjectUtil;
import com.intellij.openapi.util.TextRange;
import com.intellij.openapi.vfs.VfsUtilCore;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.PsiManager;
import com.intellij.psi.TokenType;
import com.intellij.psi.util.PsiTreeUtil;
import com.intellij.psi.tree.IElementType;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Deque;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

public final class FrogletModuleResolver {
    private FrogletModuleResolver() {
    }

    public static @NotNull List<ImportSpec> imports(@NotNull PsiFile file) {
        return parseImports(file.getText());
    }

    /** Source/native include declarations. Unlike import, an unaliased include exposes every
     * exported symbol in the module globally; an aliased include exposes only alias.member. */
    public static @NotNull List<IncludeSpec> includes(@NotNull PsiFile file) {
        return parseIncludes(file.getText());
    }

    public static boolean includesModule(@NotNull CharSequence source, @NotNull String module) {
        return parseIncludes(source).stream().anyMatch(spec -> module.equals(spec.moduleName()));
    }

    public static boolean includesUnaliasedModule(@NotNull PsiFile file, @NotNull String module) {
        return includes(file).stream().anyMatch(spec -> spec.alias() == null && module.equals(spec.moduleName()));
    }

    public static @Nullable IncludeSpec resolveIncludeAlias(@NotNull PsiFile file, @NotNull String alias) {
        return includes(file).stream().filter(spec -> alias.equals(spec.alias())).findFirst().orElse(null);
    }

    public static boolean importsQualifiedSymbol(@NotNull CharSequence source, @NotNull String qualifiedName) {
        int separator = qualifiedName.lastIndexOf('.');
        if (separator <= 0 || separator == qualifiedName.length() - 1) return false;
        String moduleName = qualifiedName.substring(0, separator);
        String symbolName = qualifiedName.substring(separator + 1);
        return parseImports(source).stream().anyMatch(spec ->
            String.join(".", spec.moduleSegments()).equals(moduleName) &&
                (spec.wildcard() || spec.importedNames().contains(symbolName))
        );
    }

    public static @Nullable AutoImportEdit autoImportEdit(
        @NotNull CharSequence source,
        @NotNull String qualifiedName
    ) {
        if (qualifiedName.startsWith("std.") || importsQualifiedSymbol(source, qualifiedName)) return null;
        List<ImportSpec> existing = parseImports(source);
        String newline = source.toString().contains("\r\n") ? "\r\n" : "\n";
        int offset = 0;
        if (!existing.isEmpty()) {
            ImportSpec last = existing.stream().max(java.util.Comparator.comparingInt(
                spec -> spec.range().getEndOffset())).orElseThrow();
            int lineEnd = source.toString().indexOf('\n', last.range().getEndOffset());
            offset = lineEnd < 0 ? source.length() : lineEnd + 1;
        }
        String separator = offset == 0 && !source.isEmpty() ? newline : "";
        return new AutoImportEdit(offset, "import " + qualifiedName + ";" + newline + separator);
    }

    public static @Nullable AutoImportEdit autoImportEdit(
        @NotNull PsiFile file,
        @NotNull CharSequence source,
        @NotNull String qualifiedName
    ) {
        int separator = qualifiedName.lastIndexOf('.');
        String module = separator > 0 ? qualifiedName.substring(0, separator) : "";
        if (FrogletProjectManifestSupport.isAutoIncluded(file, module) ||
            importsQualifiedSymbol(source, qualifiedName)) {
            return null;
        }
        return autoImportEditWithoutDefaults(source, qualifiedName);
    }

    private static @NotNull AutoImportEdit autoImportEditWithoutDefaults(
        CharSequence source,
        String qualifiedName
    ) {
        List<ImportSpec> existing = parseImports(source);
        String newline = source.toString().contains("\r\n") ? "\r\n" : "\n";
        int offset = 0;
        if (!existing.isEmpty()) {
            ImportSpec last = existing.stream().max(java.util.Comparator.comparingInt(
                spec -> spec.range().getEndOffset())).orElseThrow();
            int lineEnd = source.toString().indexOf('\n', last.range().getEndOffset());
            offset = lineEnd < 0 ? source.length() : lineEnd + 1;
        }
        String separator = offset == 0 && !source.isEmpty() ? newline : "";
        return new AutoImportEdit(offset, "import " + qualifiedName + ";" + newline + separator);
    }

    public static @NotNull List<AutoImportCandidate> sourceAutoImportCandidates(@NotNull PsiFile context) {
        List<VirtualFile> roots = candidateRoots(context);
        if (roots.isEmpty()) return List.of();
        VirtualFile root = roots.getFirst();
        Set<String> visibleNames = new HashSet<>();
        for (FrogletFunctionDeclaration function : PsiTreeUtil.findChildrenOfType(
            context, FrogletFunctionDeclaration.class)) {
            if (function.isAtModuleScope() && function.getName() != null) visibleNames.add(function.getName());
        }
        for (ImportSpec spec : imports(context)) {
            for (ResolvedSymbol symbol : resolveSymbols(context, spec)) visibleNames.add(symbol.name());
        }
        List<AutoImportCandidate> result = new ArrayList<>();
        collectSourceAutoImports(context, root, root, visibleNames, result, new HashSet<>());
        return List.copyOf(result);
    }

    static @NotNull List<ImportSpec> parseImports(@NotNull CharSequence source) {
        List<Token> tokens = lex(source);
        List<ImportSpec> imports = new ArrayList<>();
        int braceDepth = 0;
        for (int index = 0; index < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (token.type() == FrogletTokenTypes.LEFT_BRACE) {
                braceDepth++;
                continue;
            }
            if (token.type() == FrogletTokenTypes.RIGHT_BRACE) {
                braceDepth = Math.max(0, braceDepth - 1);
                continue;
            }
            if (token.type() != FrogletTokenTypes.IMPORT_KEYWORD) {
                continue;
            }

            List<Segment> path = new ArrayList<>();
            List<Segment> groupedNames = new ArrayList<>();
            boolean wildcard = false;
            boolean grouped = false;
            boolean inGroup = false;
            int cursor = index + 1;
            boolean expectSegment = true;
            while (cursor < tokens.size() && tokens.get(cursor).type() != FrogletTokenTypes.NEW_LINE &&
                tokens.get(cursor).type() != FrogletTokenTypes.SEMICOLON &&
                tokens.get(cursor).type() != FrogletTokenTypes.RIGHT_BRACE) {
                Token candidate = tokens.get(cursor);
                if (candidate.type() == FrogletTokenTypes.LEFT_BRACE) {
                    grouped = true;
                    inGroup = true;
                    expectSegment = true;
                } else if (candidate.type() == FrogletTokenTypes.RIGHT_BRACE) {
                    inGroup = false;
                    expectSegment = false;
                } else if (expectSegment && "*".equals(candidate.text())) {
                    wildcard = true;
                    expectSegment = false;
                } else if (expectSegment && isIdentifier(candidate.type())) {
                    (inGroup ? groupedNames : path).add(
                        new Segment(candidate.text(), new TextRange(candidate.start(), candidate.end()))
                    );
                    expectSegment = false;
                } else if (!expectSegment &&
                    (candidate.type() == FrogletTokenTypes.DOT || candidate.type() == FrogletTokenTypes.COMMA)) {
                    expectSegment = true;
                } else {
                    break;
                }
                cursor++;
            }
            List<Segment> all = new ArrayList<>(path);
            all.addAll(groupedNames);
            TextRange range = new TextRange(token.start(), all.isEmpty() ? token.end() :
                all.get(all.size() - 1).range().getEndOffset());
            if (grouped || wildcard) {
                imports.add(new ImportSpec(path, groupedNames, grouped, wildcard, range, braceDepth));
            } else if (path.size() >= 1) {
                imports.add(new ImportSpec(
                    path.subList(0, Math.max(0, path.size() - 1)),
                    path.subList(path.size() - 1, path.size()),
                    false,
                    false,
                    range,
                    braceDepth
                ));
            } else {
                imports.add(new ImportSpec(List.of(), List.of(), false, false, range, braceDepth));
            }
        }
        return imports;
    }

    static @NotNull List<IncludeSpec> parseIncludes(@NotNull CharSequence source) {
        List<Token> tokens = lex(source);
        List<IncludeSpec> includes = new ArrayList<>();
        int braceDepth = 0;
        for (int index = 0; index < tokens.size(); index++) {
            Token token = tokens.get(index);
            if (token.type() == FrogletTokenTypes.LEFT_BRACE) {
                braceDepth++;
                continue;
            }
            if (token.type() == FrogletTokenTypes.RIGHT_BRACE) {
                braceDepth = Math.max(0, braceDepth - 1);
                continue;
            }
            if (token.type() != FrogletTokenTypes.INCLUDE_KEYWORD) continue;

            List<Segment> path = new ArrayList<>();
            String alias = null;
            int cursor = index + 1;
            boolean expectSegment = true;
            while (cursor < tokens.size() && tokens.get(cursor).type() != FrogletTokenTypes.NEW_LINE &&
                tokens.get(cursor).type() != FrogletTokenTypes.SEMICOLON &&
                tokens.get(cursor).type() != FrogletTokenTypes.RIGHT_BRACE) {
                Token candidate = tokens.get(cursor);
                if (expectSegment && isIdentifier(candidate.type())) {
                    path.add(new Segment(candidate.text(), new TextRange(candidate.start(), candidate.end())));
                    expectSegment = false;
                } else if (!expectSegment && candidate.type() == FrogletTokenTypes.DOT) {
                    expectSegment = true;
                } else if (!expectSegment && (candidate.type() == FrogletTokenTypes.AS_KEYWORD ||
                    "as".equals(candidate.text()))) {
                    cursor++;
                    if (cursor < tokens.size() && isIdentifier(tokens.get(cursor).type())) {
                        alias = tokens.get(cursor).text();
                        cursor++;
                    }
                    break;
                } else {
                    break;
                }
                cursor++;
            }
            TextRange range = new TextRange(token.start(), path.isEmpty() ? token.end() :
                path.get(path.size() - 1).range().getEndOffset());
            includes.add(new IncludeSpec(path, alias, range, braceDepth));
        }
        return includes;
    }

    static @NotNull List<CompletionCandidate> nativeCompletionCandidates(
        @NotNull List<String> completedSegments
    ) {
        Map<String, CompletionCandidate> candidates = new LinkedHashMap<>();
        addNativeCandidates(completedSegments, candidates);
        return List.copyOf(candidates.values());
    }

    public static @Nullable FrogletFunctionDeclaration findLocalFunction(
        @NotNull PsiFile file,
        @NotNull String name
    ) {
        for (FrogletFunctionDeclaration function :
            PsiTreeUtil.findChildrenOfType(file, FrogletFunctionDeclaration.class)) {
            if (function.isAtModuleScope() && name.equals(function.getName())) {
                return function;
            }
        }
        return null;
    }

    public static @NotNull List<FrogletFunctionDeclaration> exportedFunctions(@NotNull PsiFile file) {
        List<FrogletFunctionDeclaration> functions = new ArrayList<>();
        for (FrogletFunctionDeclaration function :
            PsiTreeUtil.findChildrenOfType(file, FrogletFunctionDeclaration.class)) {
            if (function.isAtModuleScope() && function.isExported()) {
                functions.add(function);
            }
        }
        return functions;
    }

    /** Returns exported source classes, structs, and interfaces from a module.
     * Native module type imports are intentionally not included here. */
    public static @NotNull List<PsiElement> exportedTypes(@NotNull PsiFile file) {
        List<PsiElement> result = new ArrayList<>();
        for (FrogletClassDeclaration declaration : FrogletClassSupport.classes(file)) {
            if (declaration.isExported() && declaration.getName() != null) result.add(declaration);
        }
        for (com.frogengine.froglet.psi.FrogletInterfaceDeclaration declaration :
            FrogletClassSupport.interfaces(file)) {
            if (declaration.isExported() && declaration.getName() != null) result.add(declaration);
        }
        return List.copyOf(result);
    }

    /** Resolves a source type by its complete qualified path or local import name. */
    public static @Nullable PsiElement resolveType(
        @NotNull PsiFile context,
        @NotNull String qualifiedName
    ) {
        String name = qualifiedName.strip();
        while (name.endsWith("?") || name.endsWith(">")) {
            if (name.endsWith("?")) name = name.substring(0, name.length() - 1).strip();
            else break;
        }
        int generic = name.indexOf('<');
        if (generic >= 0) name = name.substring(0, generic).strip();
        PsiElement local = FrogletClassSupport.findType(context, name);
        if (local != null) return local;
        PsiElement imported = resolveImportedType(context, name);
        if (imported != null) return imported;
        int separator = name.lastIndexOf('.');
        if (separator > 0) {
            String receiver = name.substring(0, separator);
            String member = name.substring(separator + 1);
            PsiElement aliasType = resolveAliasType(context, receiver, member);
            if (aliasType != null) return aliasType;
            ModuleLocation location = resolveModule(context, List.of(receiver.split("\\.")));
            if (location != null) {
                PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
                if (moduleFile != null) return findExportedType(moduleFile, member);
            }
        }
        return null;
    }

    public static @Nullable PsiElement resolveImportedType(
        @NotNull PsiFile context,
        @NotNull String localName
    ) {
        for (ImportSpec spec : imports(context)) {
            ModuleLocation location = resolveModule(context, spec.moduleSegments());
            if (location == null) continue;
            PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
            if (moduleFile == null) continue;
            if (spec.wildcard() || spec.importedNames().contains(localName)) {
                PsiElement declaration = findExportedType(moduleFile, localName);
                if (declaration != null) return declaration;
            }
        }
        for (IncludeSpec include : includes(context)) {
            if (include.alias() != null) continue;
            ModuleLocation location = resolveModule(context, include.moduleSegments());
            if (location == null) continue;
            PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
            PsiElement declaration = moduleFile == null ? null : findExportedType(moduleFile, localName);
            if (declaration != null) return declaration;
        }
        return null;
    }

    public static @Nullable PsiElement resolveAliasType(
        @NotNull PsiFile context,
        @NotNull String alias,
        @NotNull String member
    ) {
        IncludeSpec include = resolveIncludeAlias(context, alias);
        if (include == null) return null;
        FrogletNativeDeclaration nativeType = FrogletInterfaceSupport.findType(
            context.getProject(), include.moduleName(), member);
        if (nativeType != null) return nativeType;
        ModuleLocation location = resolveModule(context, include.moduleSegments());
        if (location == null) return null;
        PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
        return moduleFile == null ? null : findExportedType(moduleFile, member);
    }

    public static @NotNull List<SourceTypeCandidate> sourceTypeCandidates(@NotNull PsiFile context) {
        Map<String, SourceTypeCandidate> result = new LinkedHashMap<>();
        for (VirtualFile root : candidateRoots(context)) {
            collectSourceTypes(context, root, root, result, new HashSet<>());
        }
        for (ImportSpec spec : imports(context)) {
            ModuleLocation location = resolveModule(context, spec.moduleSegments());
            if (location == null) continue;
            PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
            if (moduleFile == null) continue;
            for (PsiElement declaration : exportedTypes(moduleFile)) {
                String name = declaration instanceof com.intellij.psi.PsiNamedElement named ? named.getName() : null;
                if (name != null && (spec.wildcard() || spec.importedNames().contains(name))) {
                    result.putIfAbsent(name, new SourceTypeCandidate(name,
                        String.join(".", spec.moduleSegments()) + "." + name, declaration));
                }
            }
        }
        return List.copyOf(result.values());
    }

    private static @Nullable PsiElement findExportedType(PsiFile file, String name) {
        for (PsiElement declaration : exportedTypes(file)) {
            if (declaration instanceof com.intellij.psi.PsiNamedElement named && name.equals(named.getName())) {
                return declaration;
            }
        }
        return null;
    }

    private static void collectSourceTypes(
        PsiFile context,
        VirtualFile root,
        VirtualFile current,
        Map<String, SourceTypeCandidate> result,
        Set<String> visited
    ) {
        if (!visited.add(current.getPath())) return;
        for (VirtualFile child : current.getChildren()) {
            if (child.isDirectory()) {
                if (!child.getName().startsWith(".") && !Set.of("bin", "obj", "build", "node_modules")
                    .contains(child.getName())) collectSourceTypes(context, root, child, result, visited);
                continue;
            }
            if (!child.getName().endsWith(FrogletGeneratedSyntax.MODULES.sourceExtension()) ||
                child.equals(context.getVirtualFile())) continue;
            PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(child);
            if (moduleFile == null) continue;
            String relative = VfsUtilCore.getRelativePath(child, root, '.');
            if (relative == null) continue;
            String module = relative.substring(0,
                relative.length() - FrogletGeneratedSyntax.MODULES.sourceExtension().length());
            for (PsiElement declaration : exportedTypes(moduleFile)) {
                if (!(declaration instanceof com.intellij.psi.PsiNamedElement named) || named.getName() == null) continue;
                String qualified = module + "." + named.getName();
                result.putIfAbsent(named.getName(), new SourceTypeCandidate(named.getName(), qualified, declaration));
            }
        }
    }

    public static @NotNull ImportResolution resolveImport(@NotNull PsiFile context, @NotNull ImportSpec spec) {
        String qualifiedName = spec.qualifiedName();
        if (FrogletGeneratedSyntax.NATIVE_IMPORT_PATHS.contains(qualifiedName)) {
            return new ImportResolution(ResolutionKind.NATIVE, null, null);
        }
        if (spec.moduleSegments().isEmpty() || spec.importedNames().size() != 1) {
            return new ImportResolution(ResolutionKind.INVALID, null, null);
        }
        ModuleLocation location = resolveModule(context, spec.moduleSegments());
        if (location == null) {
            return new ImportResolution(ResolutionKind.MISSING_MODULE, null, null);
        }
        PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
        if (moduleFile == null) {
            return new ImportResolution(ResolutionKind.MISSING_MODULE, null, null);
        }
        String importedName = spec.importedName();
        for (FrogletFunctionDeclaration function :
            PsiTreeUtil.findChildrenOfType(moduleFile, FrogletFunctionDeclaration.class)) {
            if (!function.isAtModuleScope() || !importedName.equals(function.getName())) {
                continue;
            }
            return function.isExported()
                ? new ImportResolution(ResolutionKind.SOURCE_EXPORTED, moduleFile, function)
                : new ImportResolution(ResolutionKind.SOURCE_PRIVATE, moduleFile, function);
        }
        PsiElement type = findExportedType(moduleFile, importedName);
        if (type != null) return new ImportResolution(ResolutionKind.SOURCE_EXPORTED, moduleFile, null);
        return new ImportResolution(ResolutionKind.MISSING_SYMBOL, moduleFile, null);
    }

    public static @Nullable PsiElement resolveImportSegment(
        @NotNull PsiFile context,
        @NotNull ImportSpec spec,
        int segmentIndex
    ) {
        if (segmentIndex < 0 || segmentIndex >= spec.allSegments().size()) {
            return null;
        }
        if (segmentIndex >= spec.moduleSegments().size()) {
            String name = spec.allSegments().get(segmentIndex).name();
            for (ResolvedSymbol symbol : resolveSymbols(context, spec)) {
                if (name.equals(symbol.name())) {
                    if (symbol.resolution().kind() == ResolutionKind.SOURCE_EXPORTED)
                        return symbol.resolution().function() != null ? symbol.resolution().function() :
                            (resolveImportedEvent(context, name) != null ? resolveImportedEvent(context, name) :
                                resolveImportedType(context, name));
                    if (symbol.resolution().kind() == ResolutionKind.NATIVE)
                        return FrogletInterfaceSupport.findFunction(
                            context.getProject(), String.join(".", spec.moduleSegments()), name);
                }
            }
            return null;
        }
        ModuleLocation location = resolveModule(context, spec.moduleSegments());
        if (location == null) {
            return null;
        }
        if (segmentIndex == spec.moduleSegments().size() - 1) {
            return PsiManager.getInstance(context.getProject()).findFile(location.file());
        }
        VirtualFile directory = navigate(
            location.root(),
            spec.moduleSegments().subList(0, segmentIndex + 1),
            false
        );
        return directory == null ? null : PsiManager.getInstance(context.getProject()).findDirectory(directory);
    }

    public static @Nullable FrogletFunctionDeclaration resolveImportedCall(
        @NotNull PsiFile context,
        @NotNull String localName
    ) {
        for (ImportSpec spec : imports(context)) {
            for (ResolvedSymbol symbol : resolveSymbols(context, spec)) {
                if (localName.equals(symbol.name()) &&
                    symbol.resolution().kind() == ResolutionKind.SOURCE_EXPORTED) {
                    return symbol.resolution().function();
                }
            }
        }
        return null;
    }

    public static @Nullable PsiElement resolveImportedElement(@NotNull PsiFile context, @NotNull String localName) {
        FrogletFunctionDeclaration source = resolveImportedCall(context, localName);
        if (source != null) return source;
        PsiElement sourceType = resolveImportedType(context, localName);
        if (sourceType != null) return sourceType;
        for (ImportSpec spec : imports(context)) {
            for (ResolvedSymbol symbol : resolveSymbols(context, spec)) {
                if (localName.equals(symbol.name()) && symbol.resolution().kind() == ResolutionKind.NATIVE) {
                    return FrogletInterfaceSupport.findFunction(
                        context.getProject(), String.join(".", spec.moduleSegments()), localName);
                }
            }
        }
        return resolveIncludedElement(context, localName);
    }

    /** Resolves a globally exposed symbol from an unaliased include. */
    public static @Nullable PsiElement resolveIncludedElement(
        @NotNull PsiFile context,
        @NotNull String localName
    ) {
        for (IncludeSpec include : includes(context)) {
            if (include.alias() != null) continue;
            PsiElement element = resolveIncludedMember(context, include, localName);
            if (element != null) return element;
        }
        return null;
    }

    /** Resolves alias.member for an include alias. The alias itself is not a runtime value. */
    public static @Nullable PsiElement resolveAliasMember(
        @NotNull PsiFile context,
        @NotNull String alias,
        @NotNull String member
    ) {
        IncludeSpec include = resolveIncludeAlias(context, alias);
        return include == null ? null : resolveIncludedMember(context, include, member);
    }

    public static @Nullable PsiElement resolveAliasEvent(
        @NotNull PsiFile context,
        @NotNull String alias,
        @NotNull String member
    ) {
        IncludeSpec include = resolveIncludeAlias(context, alias);
        if (include == null) return null;
        PsiElement declaration = resolveIncludedMember(context, include, member);
        if (declaration instanceof FrogletNativeDeclaration nativeDeclaration &&
            nativeDeclaration.isEventDeclaration()) return declaration;
        if (declaration != null && declaration.getContainingFile() != null) {
            String text = declaration.getContainingFile().getText();
            java.util.regex.Matcher matcher = java.util.regex.Pattern.compile(
                "(?m)\\bexport\\s+event\\s+" + java.util.regex.Pattern.quote(member) + "\\s*\\("
            ).matcher(text);
            if (matcher.find()) return declaration.getContainingFile().findElementAt(
                matcher.start() + matcher.group().lastIndexOf(member));
        }
        return null;
    }

    private static @Nullable PsiElement resolveIncludedMember(
        @NotNull PsiFile context,
        @NotNull IncludeSpec include,
        @NotNull String member
    ) {
        String module = include.moduleName();
        FrogletNativeDeclaration nativeType = FrogletInterfaceSupport.findType(
            context.getProject(), module, member);
        if (nativeType != null) return nativeType;
        FrogletNativeDeclaration nativeFunction = FrogletInterfaceSupport.findFunction(
            context.getProject(), module, member);
        if (nativeFunction != null) return nativeFunction;
        for (FrogletGeneratedSyntax.NativeSymbol symbol : FrogletGeneratedSyntax.NATIVE_SYMBOLS) {
            if (symbol.module().equals(module) && symbol.name().equals(member)) {
                return FrogletInterfaceSupport.findFunction(context.getProject(), module, member);
            }
        }
        if (FrogletGeneratedSyntax.EVENT_SYMBOLS.stream().anyMatch(symbol ->
            symbol.name().equals(member) && ((symbol.name().startsWith("game.") && module.equals("core")) ||
                (symbol.name().startsWith("runtime.") && module.equals("runtime"))))) {
            return FrogletInterfaceSupport.findEvent(context.getProject(), module, member);
        }
        ModuleLocation location = resolveModule(context, include.moduleSegments());
        if (location == null) return null;
        PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
        if (moduleFile == null) return null;
        for (FrogletFunctionDeclaration function :
            PsiTreeUtil.findChildrenOfType(moduleFile, FrogletFunctionDeclaration.class)) {
            if (function.isAtModuleScope() && function.isExported() && member.equals(function.getName())) {
                return function;
            }
        }
        PsiElement type = findExportedType(moduleFile, member);
        if (type != null) return type;
        String source = moduleFile.getText();
        java.util.regex.Matcher event = java.util.regex.Pattern.compile(
            "(?m)\\bexport\\s+event\\s+" + java.util.regex.Pattern.quote(member) + "\\s*\\("
        ).matcher(source);
        return event.find() ? moduleFile.findElementAt(event.start() + event.group().lastIndexOf(member)) : null;
    }

    public static @NotNull List<ResolvedSymbol> resolveIncludedSymbols(
        @NotNull PsiFile context,
        @NotNull IncludeSpec include
    ) {
        List<ResolvedSymbol> result = new ArrayList<>();
        if (include.alias() != null) return result;
        String module = include.moduleName();
        for (FrogletGeneratedSyntax.NativeSymbol symbol : FrogletGeneratedSyntax.NATIVE_SYMBOLS) {
            if (symbol.module().equals(module)) result.add(new ResolvedSymbol(symbol.name(),
                new ImportResolution(ResolutionKind.NATIVE, null, null)));
        }
        for (FrogletNativeDeclaration function : FrogletInterfaceSupport.nativeFunctions(
            context.getProject(), module)) {
            if (function.getName() != null) {
                result.add(new ResolvedSymbol(function.getName(), new ImportResolution(
                    ResolutionKind.NATIVE, null, null)));
            }
        }
        for (FrogletNativeDeclaration type : FrogletInterfaceSupport.nativeTypes(
            context.getProject(), module)) {
            if (type.getName() != null) {
                result.add(new ResolvedSymbol(type.getName(), new ImportResolution(
                    ResolutionKind.NATIVE, null, null)));
            }
        }
        for (FrogletGeneratedSyntax.EventSymbol symbol : FrogletGeneratedSyntax.EVENT_SYMBOLS) {
            if ((module.equals("core") && symbol.name().startsWith("game.")) ||
                (module.equals("runtime") && symbol.name().startsWith("runtime."))) {
                result.add(new ResolvedSymbol(symbol.name(), new ImportResolution(
                    ResolutionKind.NATIVE, null, null)));
            }
        }
        ModuleLocation location = resolveModule(context, include.moduleSegments());
        if (location == null) return result;
        PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
        if (moduleFile == null) return result;
        for (FrogletFunctionDeclaration function : exportedFunctions(moduleFile)) {
            result.add(new ResolvedSymbol(function.getName(), new ImportResolution(
                ResolutionKind.SOURCE_EXPORTED, moduleFile, function)));
        }
        for (PsiElement type : exportedTypes(moduleFile)) {
            if (type instanceof com.intellij.psi.PsiNamedElement named && named.getName() != null) {
                result.add(new ResolvedSymbol(named.getName(), new ImportResolution(
                    ResolutionKind.SOURCE_EXPORTED, moduleFile, null)));
            }
        }
        java.util.regex.Matcher events = java.util.regex.Pattern.compile(
            "(?m)\\bexport\\s+event\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\("
        ).matcher(moduleFile.getText());
        while (events.find()) {
            String name = events.group(1);
            result.add(new ResolvedSymbol(name, new ImportResolution(
                ResolutionKind.SOURCE_EXPORTED, moduleFile, null)));
        }
        return result;
    }

    public static @NotNull List<PsiElement> exportedTypesForInclude(
        @NotNull PsiFile context,
        @NotNull IncludeSpec include
    ) {
        ModuleLocation location = resolveModule(context, include.moduleSegments());
        if (location == null) return List.of();
        PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
        return moduleFile == null ? List.of() : exportedTypes(moduleFile);
    }

    public static @Nullable PsiElement resolveImportedEvent(@NotNull PsiFile context, @NotNull String localName) {
        for (ImportSpec spec : imports(context)) {
            ModuleLocation location = resolveModule(context, spec.moduleSegments());
            if (location == null) continue;
            PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
            if (moduleFile == null) continue;
            String source = moduleFile.getText();
            java.util.regex.Matcher matcher = java.util.regex.Pattern.compile(
                "\\b(?:export\\s+)?event\\s+" + java.util.regex.Pattern.quote(localName) + "\\s*\\("
            ).matcher(source);
            if (matcher.find() && matcher.group().contains("export")) {
                int nameStart = source.indexOf(localName, matcher.start());
                return moduleFile.findElementAt(nameStart);
            }
        }
        return null;
    }

    public static @NotNull List<ResolvedSymbol> resolveSymbols(PsiFile context, ImportSpec spec) {
        List<ResolvedSymbol> results = new ArrayList<>();
        String module = String.join(".", spec.moduleSegments());
        String nativePrefix = module + ".";
        boolean nativeModule = FrogletGeneratedSyntax.NATIVE_IMPORT_PATHS.stream()
            .anyMatch(path -> path.startsWith(nativePrefix));
        if (nativeModule && spec.wildcard()) {
            for (String path : FrogletGeneratedSyntax.NATIVE_IMPORT_PATHS) {
                if (path.startsWith(nativePrefix)) {
                    results.add(new ResolvedSymbol(
                        path.substring(module.length() + 1),
                        new ImportResolution(ResolutionKind.NATIVE, null, null)
                    ));
                }
            }
            return results;
        } else if (nativeModule) {
            for (String name : spec.importedNames()) {
                ResolutionKind kind = FrogletGeneratedSyntax.NATIVE_IMPORT_PATHS.contains(nativePrefix + name)
                    ? ResolutionKind.NATIVE
                    : ResolutionKind.MISSING_SYMBOL;
                results.add(new ResolvedSymbol(name, new ImportResolution(kind, null, null)));
            }
            return results;
        }

        ModuleLocation location = resolveModule(context, spec.moduleSegments());
        if (location == null) {
            List<String> missingNames = spec.wildcard() ? List.of("*") : spec.importedNames();
            for (String name : missingNames) {
                results.add(new ResolvedSymbol(name, new ImportResolution(ResolutionKind.MISSING_MODULE, null, null)));
            }
            return results;
        }
        PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(location.file());
        if (moduleFile == null) {
            List<String> missingNames = spec.wildcard() ? List.of("*") : spec.importedNames();
            for (String name : missingNames) {
                results.add(new ResolvedSymbol(name, new ImportResolution(ResolutionKind.MISSING_MODULE, null, null)));
            }
            return results;
        }
        Map<String, FrogletFunctionDeclaration> all = new LinkedHashMap<>();
        for (FrogletFunctionDeclaration function :
            PsiTreeUtil.findChildrenOfType(moduleFile, FrogletFunctionDeclaration.class)) {
            if (function.isAtModuleScope() && function.getName() != null) all.put(function.getName(), function);
        }
        Set<String> exportedEvents = new java.util.LinkedHashSet<>();
        java.util.regex.Matcher eventMatcher = java.util.regex.Pattern.compile(
            "(?m)\\bexport\\s+event\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\("
        ).matcher(moduleFile.getText());
        while (eventMatcher.find()) exportedEvents.add(eventMatcher.group(1));
        Map<String, PsiElement> exportedTypes = new LinkedHashMap<>();
        for (PsiElement type : exportedTypes(moduleFile)) {
            if (type instanceof com.intellij.psi.PsiNamedElement named && named.getName() != null) {
                exportedTypes.put(named.getName(), type);
            }
        }
        List<String> names = spec.wildcard()
            ? java.util.stream.Stream.concat(
                exportedFunctions(moduleFile).stream().map(FrogletFunctionDeclaration::getName),
                java.util.stream.Stream.concat(exportedEvents.stream(), exportedTypes.keySet().stream())).toList()
            : spec.importedNames();
        for (String name : names) {
            FrogletFunctionDeclaration function = all.get(name);
            ResolutionKind kind = function == null
                ? (exportedEvents.contains(name) || exportedTypes.containsKey(name)
                    ? ResolutionKind.SOURCE_EXPORTED : ResolutionKind.MISSING_SYMBOL)
                : function.isExported() ? ResolutionKind.SOURCE_EXPORTED : ResolutionKind.SOURCE_PRIVATE;
            results.add(new ResolvedSymbol(name, new ImportResolution(kind, moduleFile, function)));
        }
        return results;
    }

    public static @NotNull List<CompletionCandidate> completionCandidates(
        @NotNull PsiFile context,
        @NotNull List<String> completedSegments
    ) {
        Map<String, CompletionCandidate> candidates = new LinkedHashMap<>();
        addNativeCandidates(completedSegments, candidates);
        for (VirtualFile root : candidateRoots(context)) {
            VirtualFile directory = navigate(root, completedSegments, false);
            if (directory != null && directory.isDirectory()) {
                for (VirtualFile child : directory.getChildren()) {
                    if (child.isDirectory()) {
                        candidates.putIfAbsent(
                            child.getName(),
                            new CompletionCandidate(child.getName(), "source module path")
                        );
                    } else if (child.getName().endsWith(FrogletGeneratedSyntax.MODULES.sourceExtension())) {
                        String name = child.getNameWithoutExtension();
                        candidates.putIfAbsent(name, new CompletionCandidate(name, "source module"));
                    }
                }
            }

            VirtualFile moduleFile = navigate(root, completedSegments, true);
            if (moduleFile != null && !moduleFile.isDirectory()) {
                PsiFile psiFile = PsiManager.getInstance(context.getProject()).findFile(moduleFile);
                if (psiFile != null) {
                    for (FrogletFunctionDeclaration function : exportedFunctions(psiFile)) {
                        String name = function.getName();
                        if (name != null) {
                            candidates.putIfAbsent(name, new CompletionCandidate(name, function.getSignature()));
                        }
                    }
                    for (PsiElement type : exportedTypes(psiFile)) {
                        if (type instanceof com.intellij.psi.PsiNamedElement named && named.getName() != null) {
                            candidates.putIfAbsent(named.getName(), new CompletionCandidate(
                                named.getName(), "exported source type"));
                        }
                    }
                }
            }
        }
        return List.copyOf(candidates.values());
    }

    public static boolean hasImportCycle(@NotNull PsiFile file) {
        return hasImportCycle(file, new HashSet<>(), new HashSet<>());
    }

    public static boolean hasInvalidImportedTopLevel(@NotNull PsiFile file) {
        for (PsiElement child : file.getChildren()) {
            IElementType type = child.getNode() == null ? null : child.getNode().getElementType();
            if (type == FrogletElementTypes.IMPORT_DECLARATION || type == FrogletElementTypes.INCLUDE_DECLARATION ||
                type == FrogletElementTypes.USE_DECLARATION || type == FrogletElementTypes.ANNOTATION ||
                type == FrogletElementTypes.EXCLUDE_DECLARATION ||
                type == FrogletElementTypes.FUNCTION_DECLARATION ||
                type == FrogletElementTypes.EVENT_DECLARATION ||
                type == FrogletElementTypes.CLASS_DECLARATION ||
                type == FrogletElementTypes.STRUCT_DECLARATION ||
                type == FrogletElementTypes.INTERFACE_DECLARATION ||
                type == FrogletElementTypes.EXPORT_DECLARATION || type == FrogletTokenTypes.NEW_LINE ||
                type == FrogletTokenTypes.SEMICOLON || type == FrogletTokenTypes.LINE_COMMENT ||
                type == FrogletTokenTypes.BLOCK_COMMENT || type == TokenType.WHITE_SPACE) {
                continue;
            }
            if (!child.getText().isBlank()) {
                return true;
            }
        }
        return false;
    }

    public static boolean hasEntryInteropExports(@NotNull PsiFile file) {
        return !FrogletClassSupport.exportedClasses(file).isEmpty() ||
            !FrogletClassSupport.exportedGlobals(file).isEmpty();
    }

    private static boolean hasImportCycle(PsiFile file, Set<VirtualFile> visiting, Set<VirtualFile> visited) {
        VirtualFile virtualFile = file.getVirtualFile();
        if (virtualFile == null || visited.contains(virtualFile)) {
            return false;
        }
        if (!visiting.add(virtualFile)) {
            return true;
        }
        for (ImportSpec spec : imports(file)) {
            for (ResolvedSymbol symbol : resolveSymbols(file, spec)) {
                if (symbol.resolution().moduleFile() != null &&
                    hasImportCycle(symbol.resolution().moduleFile(), visiting, visited)) {
                    return true;
                }
            }
        }
        visiting.remove(virtualFile);
        visited.add(virtualFile);
        return false;
    }

    private static void collectSourceAutoImports(
        PsiFile context,
        VirtualFile root,
        VirtualFile current,
        Set<String> visibleNames,
        List<AutoImportCandidate> result,
        Set<String> qualifiedNames
    ) {
        for (VirtualFile child : current.getChildren()) {
            if (child.isDirectory()) {
                if (!child.getName().startsWith(".") && !Set.of("bin", "obj", "build", "node_modules")
                    .contains(child.getName())) {
                    collectSourceAutoImports(context, root, child, visibleNames, result, qualifiedNames);
                }
                continue;
            }
            if (!child.getName().endsWith(FrogletGeneratedSyntax.MODULES.sourceExtension()) ||
                child.equals(context.getVirtualFile())) {
                continue;
            }
            String relative = VfsUtilCore.getRelativePath(child, root, '.');
            if (relative == null) continue;
            String moduleName = relative.substring(
                0,
                relative.length() - FrogletGeneratedSyntax.MODULES.sourceExtension().length()
            );
            PsiFile moduleFile = PsiManager.getInstance(context.getProject()).findFile(child);
            if (moduleFile == null) continue;
            for (FrogletFunctionDeclaration function : exportedFunctions(moduleFile)) {
                String name = function.getName();
                if (name == null || visibleNames.contains(name)) continue;
                String qualifiedName = moduleName + "." + name;
                if (qualifiedNames.add(qualifiedName)) {
                    result.add(new AutoImportCandidate(name, qualifiedName, moduleName, function.getSignature()));
                }
            }
        }
    }

    private static void addNativeCandidates(
        List<String> completedSegments,
        Map<String, CompletionCandidate> candidates
    ) {
        for (String path : FrogletGeneratedSyntax.NATIVE_IMPORT_PATHS) {
            String[] segments = path.split("\\.");
            if (completedSegments.size() >= segments.length) {
                continue;
            }
            boolean matches = true;
            for (int index = 0; index < completedSegments.size(); index++) {
                if (!segments[index].equals(completedSegments.get(index))) {
                    matches = false;
                    break;
                }
            }
            if (matches) {
                String candidate = segments[completedSegments.size()];
                String detail = completedSegments.isEmpty() ? "native module" : "native function";
                candidates.putIfAbsent(candidate, new CompletionCandidate(candidate, detail));
            }
        }
    }

    private static @Nullable ModuleLocation resolveModule(PsiFile context, List<String> moduleSegments) {
        for (VirtualFile root : candidateRoots(context)) {
            VirtualFile file = navigate(root, moduleSegments, true);
            if (file != null && !file.isDirectory()) {
                return new ModuleLocation(root, file);
            }
        }
        return null;
    }

    private static @NotNull List<VirtualFile> candidateRoots(PsiFile context) {
        List<VirtualFile> roots = new ArrayList<>();
        List<VirtualFile> fallbacks = new ArrayList<>();
        VirtualFile current = context.getVirtualFile() == null ? null : context.getVirtualFile().getParent();
        VirtualFile projectRoot = ProjectUtil.guessProjectDir(context.getProject());
        while (current != null) {
            if (projectRoot != null && !VfsUtilCore.isAncestor(projectRoot, current, false)) {
                break;
            }
            if (current.findChild("main" + FrogletGeneratedSyntax.MODULES.sourceExtension()) != null) {
                roots.add(current);
            } else {
                fallbacks.add(current);
            }
            if (current.equals(projectRoot)) {
                break;
            }
            current = current.getParent();
        }
        roots.addAll(fallbacks);
        return roots;
    }

    private static @Nullable VirtualFile navigate(
        VirtualFile root,
        List<String> segments,
        boolean moduleFile
    ) {
        if (segments.isEmpty()) {
            return moduleFile ? null : root;
        }
        VirtualFile current = root;
        for (int index = 0; index < segments.size(); index++) {
            String name = segments.get(index);
            boolean last = index == segments.size() - 1;
            current = current.findChild(last && moduleFile
                ? name + FrogletGeneratedSyntax.MODULES.sourceExtension()
                : name);
            if (current == null) {
                return null;
            }
        }
        return current;
    }

    private static boolean isIdentifier(IElementType type) {
        return type == FrogletTokenTypes.IDENTIFIER || type == FrogletTokenTypes.TYPE_NAME;
    }

    private static List<Token> lex(CharSequence source) {
        FrogletLexer lexer = new FrogletLexer();
        lexer.start(source);
        List<Token> tokens = new ArrayList<>();
        while (lexer.getTokenType() != null) {
            IElementType type = lexer.getTokenType();
            if (type != TokenType.WHITE_SPACE && type != FrogletTokenTypes.LINE_COMMENT &&
                type != FrogletTokenTypes.BLOCK_COMMENT) {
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

    public enum ResolutionKind {
        NATIVE,
        SOURCE_EXPORTED,
        SOURCE_PRIVATE,
        MISSING_MODULE,
        MISSING_SYMBOL,
        INVALID
    }

    public record Segment(String name, TextRange range) {
    }

    public record ImportSpec(
        List<Segment> modulePath,
        List<Segment> selections,
        boolean grouped,
        boolean wildcard,
        TextRange range,
        int braceDepth
    ) {
        public String qualifiedName() {
            return importedNames().size() == 1
                ? String.join(".", moduleSegments()) + "." + importedNames().getFirst()
                : String.join(".", moduleSegments()) + (wildcard ? ".*" : ".{...}");
        }

        public String importedName() {
            return importedNames().size() == 1 ? importedNames().getFirst() : "";
        }

        public List<String> moduleSegments() {
            return modulePath.stream().map(Segment::name).toList();
        }

        public List<String> importedNames() {
            return selections.stream().map(Segment::name).toList();
        }

        public List<Segment> allSegments() {
            List<Segment> result = new ArrayList<>(modulePath);
            result.addAll(selections);
            return result;
        }

        public int segmentIndexAt(int offset) {
            List<Segment> segments = allSegments();
            for (int index = 0; index < segments.size(); index++) {
                if (segments.get(index).range().containsOffset(offset)) {
                    return index;
                }
            }
            return -1;
        }
    }

    public record IncludeSpec(
        List<Segment> modulePath,
        @Nullable String alias,
        TextRange range,
        int braceDepth
    ) {
        public String moduleName() {
            return String.join(".", moduleSegments());
        }

        public List<String> moduleSegments() {
            return modulePath.stream().map(Segment::name).toList();
        }

        public IncludeSpec withAlias(@Nullable String replacement) {
            return new IncludeSpec(modulePath, replacement, range, braceDepth);
        }
    }

    public record ImportResolution(
        ResolutionKind kind,
        @Nullable PsiFile moduleFile,
        @Nullable FrogletFunctionDeclaration function
    ) {
    }

    public record CompletionCandidate(String lookup, String detail) {
    }

    public record AutoImportCandidate(String name, String qualifiedName, String module, String signature) {
    }

    public record AutoImportEdit(int offset, String text) {
    }

    public record SourceTypeCandidate(String name, String qualifiedName, PsiElement declaration) {
    }

    public record ResolvedSymbol(String name, ImportResolution resolution) {
    }

    private record ModuleLocation(VirtualFile root, VirtualFile file) {
    }

    private record Token(IElementType type, String text, int start, int end) {
    }
}
