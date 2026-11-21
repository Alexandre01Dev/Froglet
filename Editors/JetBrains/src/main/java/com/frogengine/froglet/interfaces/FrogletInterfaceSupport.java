package com.frogengine.froglet.interfaces;

import com.frogengine.froglet.psi.FrogletNativeDeclaration;
import com.frogengine.froglet.FrogletInterfaceFileType;
import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.psi.PsiFile;
import com.intellij.psi.PsiManager;
import com.intellij.psi.PsiFileFactory;
import com.intellij.psi.search.FilenameIndex;
import com.intellij.psi.search.GlobalSearchScope;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import java.util.List;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.LinkedHashMap;
import java.util.Map;
import java.nio.charset.StandardCharsets;
import java.util.regex.Pattern;

public final class FrogletInterfaceSupport {
    private static final Pattern MODULE_DECLARATION = Pattern.compile(
        "(?m)^\\s*module\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)\\s*;"
    );

    private FrogletInterfaceSupport() { }

    public static @Nullable FrogletNativeDeclaration findFunction(Project project, String module, String name) {
        return declarations(project, module).stream()
            .filter(FrogletNativeDeclaration::isFunctionDeclaration)
            .filter(declaration -> name.equals(declaration.getName()))
            .filter(declaration -> !(declaration.getParent() instanceof FrogletNativeDeclaration))
            .findFirst().orElse(null);
    }

    public static @Nullable FrogletNativeDeclaration findEvent(Project project, String module, String name) {
        return declarations(project, module).stream()
            .filter(FrogletNativeDeclaration::isEventDeclaration)
            .filter(declaration -> name.equals(declaration.getName()) ||
                name.equals(declaration.getName() == null ? null : declaration.getName().substring(
                    declaration.getName().lastIndexOf('.') + 1)))
            .findFirst().orElse(null);
    }

    public static @NotNull List<FrogletNativeDeclaration> events(Project project, String module) {
        return declarations(project, module).stream()
            .filter(FrogletNativeDeclaration::isEventDeclaration).toList();
    }

    public static @NotNull List<FrogletNativeDeclaration> nativeFunctions(Project project, String module) {
        return declarations(project, module).stream()
            .filter(FrogletNativeDeclaration::isFunctionDeclaration)
            .filter(declaration -> !(declaration.getParent() instanceof FrogletNativeDeclaration))
            .toList();
    }

    public static @Nullable PsiFile findModuleFile(Project project, String module) {
        for (VirtualFile file : interfaceFiles(project)) {
            if (module.equals(declaredModule(file))) return PsiManager.getInstance(project).findFile(file);
        }
        return declarations(project, module).stream()
            .map(FrogletNativeDeclaration::getContainingFile)
            .findFirst().orElse(null);
    }

    public static @NotNull Map<String, String> registeredModules(Project project) {
        Map<String, String> modules = new LinkedHashMap<>();
        for (FrogletGeneratedSyntax.InterfaceModule module : FrogletGeneratedSyntax.INTERFACES.modules()) {
            modules.put(module.name(), module.fileName());
        }
        List<VirtualFile> physicalFiles = interfaceFiles(project);
        for (int index = physicalFiles.size() - 1; index >= 0; index--) {
            VirtualFile file = physicalFiles.get(index);
            String module = declaredModule(file);
            if (module != null) modules.put(module, file.getName());
        }
        return Map.copyOf(modules);
    }

    public static @Nullable FrogletNativeDeclaration findType(Project project, String name) {
        for (VirtualFile file : interfaceFiles(project)) {
            PsiFile psiFile = PsiManager.getInstance(project).findFile(file);
            if (psiFile == null) continue;
            for (FrogletNativeDeclaration declaration : PsiTreeUtil.findChildrenOfType(
                psiFile, FrogletNativeDeclaration.class)) {
                if (declaration.isTypeDeclaration() && name.equals(declaration.getName())) return declaration;
            }
        }
        for (FrogletGeneratedSyntax.InterfaceModule module : FrogletGeneratedSyntax.INTERFACES.modules()) {
            for (FrogletNativeDeclaration declaration : declarations(project, module.name())) {
                if (declaration.isTypeDeclaration() && name.equals(declaration.getName())) return declaration;
            }
        }
        return null;
    }

    /** Finds a physical native type only within the requested module. */
    public static @Nullable FrogletNativeDeclaration findType(Project project, String module, String name) {
        return declarations(project, module).stream()
            .filter(FrogletNativeDeclaration::isTypeDeclaration)
            .filter(declaration -> name.equals(declaration.getName()))
            .findFirst().orElse(null);
    }

    public static @Nullable FrogletNativeDeclaration findConstructor(Project project, String typeName) {
        FrogletNativeDeclaration type = findType(project, typeName);
        if (type == null) return null;
        return PsiTreeUtil.findChildrenOfType(type, FrogletNativeDeclaration.class).stream()
            .filter(FrogletNativeDeclaration::isConstructorDeclaration)
            .findFirst().orElse(null);
    }

    public static @NotNull List<FrogletNativeDeclaration> nativeTypes(Project project) {
        List<FrogletNativeDeclaration> result = new ArrayList<>();
        for (VirtualFile file : interfaceFiles(project)) {
            PsiFile psiFile = PsiManager.getInstance(project).findFile(file);
            if (psiFile == null) continue;
            result.addAll(PsiTreeUtil.findChildrenOfType(psiFile, FrogletNativeDeclaration.class).stream()
                .filter(FrogletNativeDeclaration::isTypeDeclaration)
                .toList());
        }
        return result;
    }

    public static @NotNull List<FrogletNativeDeclaration> nativeTypes(Project project, String module) {
        return declarations(project, module).stream()
            .filter(FrogletNativeDeclaration::isTypeDeclaration)
            .toList();
    }

    public static @Nullable String moduleForType(String typeName) {
        return FrogletGeneratedSyntax.TYPE_MEMBERS.stream()
            .filter(member -> member.type().equals(typeName))
            .map(FrogletGeneratedSyntax.TypeMember::module)
            .findFirst().orElse(typeName.equals("Sprite") ||
                List.of("String", "List", "Map", "Set", "Deque", "PriorityQueue", "PersistentList", "PersistentMap",
                    "SortedSet", "SortedMap", "SlotMap", "Optional").contains(typeName)
                ? (typeName.equals("Sprite") ? "core" : "std") : null);
    }

    public static @NotNull String interfaceFileNameForModule(String module) {
        return interfaceFileName(module);
    }

    public static @Nullable FrogletNativeDeclaration findMember(Project project, String type, String name) {
        FrogletNativeDeclaration typeDeclaration = findType(project, type);
        if (typeDeclaration == null) return null;
        return PsiTreeUtil.findChildrenOfType(typeDeclaration, FrogletNativeDeclaration.class).stream()
            .filter(member -> !member.isTypeDeclaration() && !member.isConstructorDeclaration() &&
                name.equals(member.getName()))
            .findFirst().orElse(null);
    }

    public static @NotNull String documentation(FrogletNativeDeclaration declaration) {
        String source = declaration.getContainingFile().getText();
        int lineStart = source.lastIndexOf('\n', Math.max(0, declaration.getTextOffset() - 1)) + 1;
        java.util.ArrayList<String> lines = new java.util.ArrayList<>();
        while (lineStart > 0) {
            int previousEnd = lineStart - 1;
            int previousStart = source.lastIndexOf('\n', Math.max(0, previousEnd - 1)) + 1;
            String line = source.substring(previousStart, previousEnd).strip();
            if (!line.startsWith("///")) break;
            lines.addFirst(line.substring(3).strip());
            lineStart = previousStart;
        }
        return String.join("\n", lines);
    }

    private static List<FrogletNativeDeclaration> declarations(Project project, String module) {
        java.util.ArrayList<FrogletNativeDeclaration> result = new java.util.ArrayList<>();
        String expectedFileName = interfaceFileName(module);
        for (VirtualFile file : interfaceFiles(project)) {
            // InterfaceFileName may be customized by the native generator. The module header is
            // therefore authoritative whenever a physical .fleti does not use <module>.fleti.
            if (!expectedFileName.equals(file.getName()) && !module.equals(declaredModule(file))) continue;
            PsiFile psiFile = PsiManager.getInstance(project).findFile(file);
            if (psiFile != null) result.addAll(PsiTreeUtil.findChildrenOfType(
                psiFile, FrogletNativeDeclaration.class));
        }
        if (result.isEmpty()) {
            String resource = "/froglet-interfaces/" + interfaceFileName(module);
            try (java.io.InputStream stream = FrogletInterfaceSupport.class.getResourceAsStream(resource)) {
                if (stream != null) {
                    String source = new String(stream.readAllBytes(), StandardCharsets.UTF_8);
                    PsiFile psiFile = PsiFileFactory.getInstance(project).createFileFromText(
                        interfaceFileName(module), FrogletInterfaceFileType.INSTANCE, source);
                    result.addAll(PsiTreeUtil.findChildrenOfType(psiFile, FrogletNativeDeclaration.class));
                }
            } catch (java.io.IOException ignored) {
                // Generated host descriptors remain the completion/documentation fallback.
            }
        }
        return result;
    }

    private static String interfaceFileName(String module) {
        return FrogletGeneratedSyntax.INTERFACES.modules().stream()
            .filter(candidate -> candidate.name().equals(module))
            .map(FrogletGeneratedSyntax.InterfaceModule::fileName)
            .findFirst().orElse(module + FrogletGeneratedSyntax.INTERFACES.extension());
    }

    private static @Nullable String declaredModule(VirtualFile file) {
        try {
            var matcher = MODULE_DECLARATION.matcher(com.intellij.openapi.vfs.VfsUtilCore.loadText(file));
            return matcher.find() ? matcher.group(1) : null;
        } catch (java.io.IOException ignored) {
            return null;
        }
    }

    private static List<VirtualFile> interfaceFiles(Project project) {
        List<VirtualFile> files = new ArrayList<>(FilenameIndex.getAllFilesByExt(
            project, FrogletGeneratedSyntax.INTERFACES.extension().substring(1),
            GlobalSearchScope.allScope(project)));
        files.sort(Comparator.comparingInt(FrogletInterfaceSupport::interfacePriority).reversed()
            .thenComparing(VirtualFile::getPath));
        return files;
    }

    private static int interfacePriority(VirtualFile file) {
        String normalized = file.getPath().replace('\\', '/');
        return normalized.contains("/obj/Froglet/interfaces/") ? 3 : 2;
    }
}
