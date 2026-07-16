package com.frogengine.froglet.project;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VfsUtilCore;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.psi.PsiFile;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

import java.io.IOException;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class FrogletProjectManifestSupport {
    private static final Pattern INCLUDE = Pattern.compile(
        "^include\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)\\s*;?$"
    );
    private static final Pattern EXCLUDE = Pattern.compile(
        "(?m)^\\s*exclude\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)\\s*;?"
    );
    private static final Pattern STARTUP = Pattern.compile(
        "^startup\\s+(\\S+)\\s+(root|function|event)(?:\\s+(\\S+))?\\s*;?$"
    );
    private static final Pattern IDENTIFIER = Pattern.compile("[\\p{L}_][\\p{L}\\p{Nd}_]*");
    private static final Pattern QUALIFIED_NAME = Pattern.compile(
        "[\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*"
    );

    private FrogletProjectManifestSupport() {
    }

    public static @NotNull Result effectiveManifest(@NotNull PsiFile sourceFile) {
        VirtualFile directory = sourceFile.getVirtualFile() == null ? null : sourceFile.getVirtualFile().getParent();
        while (directory != null) {
            VirtualFile manifest = directory.findChild(FrogletGeneratedSyntax.MODULES.projectManifest().fileName());
            if (manifest != null && !manifest.isDirectory()) return read(manifest, sourceFile.getProject());
            directory = directory.getParent();
        }
        return new Result(
            null,
            FrogletGeneratedSyntax.MODULES.projectManifest().defaultAutoIncludes(),
            List.of(),
            null
        );
    }

    public static boolean isAutoIncluded(@NotNull PsiFile file, @NotNull String module) {
        return effectiveManifest(file).autoIncludes().contains(module) && !isExcluded(file.getText(), module);
    }

    public static boolean isExcluded(@NotNull CharSequence source, @NotNull String module) {
        Matcher matcher = EXCLUDE.matcher(source);
        while (matcher.find()) if (matcher.group(1).equals(module)) return true;
        return false;
    }

    public static @NotNull Result parse(@NotNull CharSequence source, @Nullable VirtualFile file) {
        Set<String> registered = FrogletGeneratedSyntax.INTERFACES.modules().stream()
            .map(FrogletGeneratedSyntax.InterfaceModule::name)
            .collect(java.util.stream.Collectors.toSet());
        return parse(source, file, registered);
    }

    public static @NotNull Result parse(
        @NotNull CharSequence source,
        @Nullable VirtualFile file,
        @NotNull Set<String> registeredModules
    ) {
        Set<String> includes = new LinkedHashSet<>();
        List<Issue> issues = new ArrayList<>();
        Startup startup = null;
        int offset = 0;
        for (String rawLine : source.toString().split("(?<=\\n)", -1)) {
            String line = rawLine.replaceFirst("\\r?\\n$", "");
            String code = line.split("#", 2)[0].strip();
            if (!code.isEmpty()) {
                Matcher matcher = INCLUDE.matcher(code);
                Matcher startupMatcher = STARTUP.matcher(code);
                if (code.startsWith("startup")) {
                    if (startup != null) {
                        issues.add(new Issue("FLET1506", offset, Math.max(1, line.length()),
                            "Only one project startup declaration is allowed."));
                    } else if (!startupMatcher.matches()) {
                        issues.add(new Issue("FLET1505", offset, Math.max(1, line.length()),
                            "Invalid project startup declaration or unsafe startup file path."));
                    } else {
                        String relativePath = startupMatcher.group(1);
                        String targetKind = startupMatcher.group(2);
                        String target = startupMatcher.group(3);
                        if (!validStartupPath(relativePath) || !validStartupTarget(targetKind, target) ||
                            (file != null && !startupFileExists(file, relativePath))) {
                            issues.add(new Issue("FLET1505", offset, Math.max(1, line.length()),
                                "Invalid project startup declaration or unsafe startup file path."));
                        } else {
                            startup = new Startup(relativePath, targetKind, target);
                        }
                    }
                } else if (!matcher.matches()) {
                    issues.add(new Issue("FLET1501", offset, Math.max(1, line.length()),
                        "Invalid project manifest declaration or module name."));
                } else if (!includes.add(matcher.group(1))) {
                    issues.add(new Issue("FLET1502", offset, Math.max(1, line.length()),
                        "Duplicate project auto-include '" + matcher.group(1) + "'."));
                } else if (!registeredModules.contains(matcher.group(1))) {
                    issues.add(new Issue("FLET1504", offset, Math.max(1, line.length()),
                        "Auto-included native module '" + matcher.group(1) + "' is not registered."));
                }
            }
            offset += rawLine.length();
        }
        return new Result(file, List.copyOf(includes), List.copyOf(issues), startup);
    }

    private static @NotNull Result read(VirtualFile file, Project project) {
        try {
            return parse(VfsUtilCore.loadText(file), file,
                FrogletInterfaceSupport.registeredModules(project).keySet());
        } catch (IOException exception) {
            return new Result(file, List.of(), List.of(new Issue(
                "FLET1503", 0, 1, "Project manifest cannot be read."
            )), null);
        }
    }

    private static boolean validStartupPath(String path) {
        if (path == null || path.isBlank() || !path.endsWith(".flet") || path.startsWith("/") ||
            path.startsWith("\\") || path.contains(":") || path.contains("\\")) return false;
        for (String segment : path.split("/", -1)) {
            if (segment.isBlank() || segment.equals(".") || segment.equals("..")) return false;
            if (!IDENTIFIER.matcher(segment.replaceFirst("\\.flet$", "")).matches() &&
                !segment.matches("[\\p{L}_][\\p{L}\\p{Nd}_-]*\\.flet")) return false;
        }
        return true;
    }

    private static boolean validStartupTarget(String kind, String target) {
        if ("root".equals(kind)) return target == null;
        if (target == null || target.isBlank()) return false;
        return "function".equals(kind) ? IDENTIFIER.matcher(target).matches()
            : "event".equals(kind) && QUALIFIED_NAME.matcher(target).matches();
    }

    private static boolean startupFileExists(VirtualFile manifest, String path) {
        VirtualFile parent = manifest.getParent();
        return parent != null && parent.findFileByRelativePath(path) != null;
    }

    public record Result(
        @Nullable VirtualFile file,
        List<String> autoIncludes,
        List<Issue> issues,
        @Nullable Startup startup
    ) {
    }

    public record Startup(String relativePath, String targetKind, @Nullable String target) {
        public boolean isRoot() { return "root".equals(targetKind); }
        public boolean isFunction() { return "function".equals(targetKind); }
        public boolean isEvent() { return "event".equals(targetKind); }
    }

    public record Issue(String code, int offset, int length, String message) {
    }
}
