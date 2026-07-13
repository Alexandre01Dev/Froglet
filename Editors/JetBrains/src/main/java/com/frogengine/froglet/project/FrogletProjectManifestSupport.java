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
            List.of()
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
        int offset = 0;
        for (String rawLine : source.toString().split("(?<=\\n)", -1)) {
            String line = rawLine.replaceFirst("\\r?\\n$", "");
            String code = line.split("#", 2)[0].strip();
            if (!code.isEmpty()) {
                Matcher matcher = INCLUDE.matcher(code);
                if (!matcher.matches()) {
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
        return new Result(file, List.copyOf(includes), List.copyOf(issues));
    }

    private static @NotNull Result read(VirtualFile file, Project project) {
        try {
            return parse(VfsUtilCore.loadText(file), file,
                FrogletInterfaceSupport.registeredModules(project).keySet());
        } catch (IOException exception) {
            return new Result(file, List.of(), List.of(new Issue(
                "FLET1503", 0, 1, "Project manifest cannot be read."
            )));
        }
    }

    public record Result(@Nullable VirtualFile file, List<String> autoIncludes, List<Issue> issues) {
    }

    public record Issue(String code, int offset, int length, String message) {
    }
}
