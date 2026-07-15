package com.frogengine.froglet.modules;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.classes.FrogletClassSupport;
import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.frogengine.froglet.project.FrogletProjectManifestSupport;
import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletElementTypes;
import com.frogengine.froglet.psi.FrogletFunctionDeclaration;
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
                        return symbol.resolution().function();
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
        for (ImportSpec spec : imports(context)) {
            for (ResolvedSymbol symbol : resolveSymbols(context, spec)) {
                if (localName.equals(symbol.name()) && symbol.resolution().kind() == ResolutionKind.NATIVE) {
                    return FrogletInterfaceSupport.findFunction(
                        context.getProject(), String.join(".", spec.moduleSegments()), localName);
                }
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
        List<String> names = spec.wildcard()
            ? exportedFunctions(moduleFile).stream().map(FrogletFunctionDeclaration::getName).toList()
            : spec.importedNames();
        for (String name : names) {
            FrogletFunctionDeclaration function = all.get(name);
            ResolutionKind kind = function == null ? ResolutionKind.MISSING_SYMBOL :
                function.isExported() ? ResolutionKind.SOURCE_EXPORTED : ResolutionKind.SOURCE_PRIVATE;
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

    public record ResolvedSymbol(String name, ImportResolution resolution) {
    }

    private record ModuleLocation(VirtualFile root, VirtualFile file) {
    }

    private record Token(IElementType type, String text, int start, int end) {
    }
}
