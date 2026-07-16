package com.frogengine.froglet.project;

import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.intellij.codeInsight.completion.CompletionContributor;
import com.intellij.codeInsight.completion.CompletionParameters;
import com.intellij.codeInsight.completion.CompletionProvider;
import com.intellij.codeInsight.completion.CompletionResultSet;
import com.intellij.codeInsight.completion.CompletionType;
import com.intellij.codeInsight.lookup.LookupElementBuilder;
import com.intellij.openapi.vfs.VfsUtilCore;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.patterns.PlatformPatterns;
import com.intellij.util.ProcessingContext;
import org.jetbrains.annotations.NotNull;

import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class FrogletProjectCompletionContributor extends CompletionContributor {
    public FrogletProjectCompletionContributor() {
        extend(
            CompletionType.BASIC,
            PlatformPatterns.psiElement().withLanguage(FrogletProjectLanguage.INSTANCE),
            new CompletionProvider<>() {
                @Override protected void addCompletions(
                    @NotNull CompletionParameters parameters,
                    @NotNull ProcessingContext context,
                    @NotNull CompletionResultSet result
                ) {
                    var document = parameters.getEditor().getDocument();
                    int offset = parameters.getOffset();
                    int line = document.getLineNumber(offset);
                    String prefix = document.getText().substring(document.getLineStartOffset(line), offset);
                    if (completeStartup(parameters, prefix, result)) return;
                    if (completeFeature(parameters, prefix, result)) return;
                    if (!prefix.matches("\\s*include\\s+[\\p{L}\\p{Nd}_.]*")) return;
                    for (var module : FrogletInterfaceSupport.registeredModules(
                        parameters.getOriginalFile().getProject()).entrySet()) {
                        result.addElement(LookupElementBuilder.create(module.getKey())
                            .withTypeText(module.getValue() + " · native module", true));
                    }
                }
            }
        );
    }

    private static boolean completeFeature(
        @NotNull CompletionParameters parameters,
        @NotNull String prefix,
        @NotNull CompletionResultSet result
    ) {
        Matcher matcher = Pattern.compile("^\\s*feature(?:\\s+([\\p{L}_][\\p{L}\\p{Nd}_.]*))?(?:\\s+([\\p{L}\\p{Nd}_ ]*))?$")
            .matcher(prefix);
        if (!matcher.matches()) return false;
        String name = matcher.group(1);
        if (name == null || !prefix.matches(".*\\s+$")) {
            // Installed manifests are supplied by the host; the IDE can still
            // offer the names configured in project-level feature metadata.
            for (String candidate : FrogletFeatureManifestSupport.installedFeatures(parameters.getOriginalFile().getProject())) {
                if (candidate.startsWith(name == null ? "" : name)) {
                    result.addElement(LookupElementBuilder.create(candidate)
                        .withTypeText("installed Froglet feature", true));
                }
            }
            return true;
        }
        for (String permission : new String[]{"declarative", "runtime", "compiler", "native"}) {
            result.addElement(LookupElementBuilder.create(permission)
                .withTypeText("feature authorization permission", true));
        }
        return true;
    }

    private static boolean completeStartup(
        @NotNull CompletionParameters parameters,
        @NotNull String prefix,
        @NotNull CompletionResultSet result
    ) {
        Matcher declaration = Pattern.compile("^\\s*startup(?:\\s+(\\S*))?(?:\\s+(root|function|event)(?:\\s+(\\S*))?)?$")
            .matcher(prefix);
        if (!declaration.matches()) return false;
        String path = declaration.group(1);
        String kind = declaration.group(2);
        String targetPrefix = declaration.group(3);
        if (path == null || path.isBlank()) {
            // A startup declaration always starts with a safe relative .flet path.
            addStartupFiles(parameters, "", result);
            return true;
        }
        if (kind == null) {
            if (!prefix.matches(".*\\s+$")) {
                addStartupFiles(parameters, path, result);
                return true;
            }
            for (String value : new String[]{"root", "function", "event"}) {
                result.addElement(LookupElementBuilder.create(value).withTypeText("startup target", true));
            }
            return true;
        }
        if ("function".equals(kind)) {
            for (String function : startupFunctions(parameters, path, targetPrefix == null ? "" : targetPrefix)) {
                result.addElement(LookupElementBuilder.create(function).withTypeText("startup function", true));
            }
        } else if ("event".equals(kind)) {
            for (String event : startupEvents(parameters, targetPrefix == null ? "" : targetPrefix)) {
                result.addElement(LookupElementBuilder.create(event).withTypeText("startup event", true));
            }
        }
        return true;
    }

    private static void addStartupFiles(
        @NotNull CompletionParameters parameters,
        @NotNull String partial,
        @NotNull CompletionResultSet result
    ) {
        VirtualFile manifest = parameters.getOriginalFile().getVirtualFile();
        if (manifest == null || manifest.getParent() == null) return;
        String normalized = partial.replace('\\', '/');
        VfsUtilCore.iterateChildrenRecursively(manifest.getParent(), null, file -> {
            if (!file.isDirectory() && file.getName().endsWith(".flet")) {
                String relative = VfsUtilCore.getRelativePath(file, manifest.getParent(), '/');
                if (relative != null && relative.startsWith(normalized)) {
                    result.addElement(LookupElementBuilder.create(relative)
                        .withTypeText("Froglet startup file", true));
                }
            }
            return true;
        });
    }

    private static Set<String> startupFunctions(
        @NotNull CompletionParameters parameters,
        @NotNull String path,
        @NotNull String partial
    ) {
        Set<String> names = new LinkedHashSet<>();
        VirtualFile manifest = parameters.getOriginalFile().getVirtualFile();
        VirtualFile target = manifest == null || manifest.getParent() == null
            ? null : manifest.getParent().findFileByRelativePath(path);
        if (target == null) return names;
        try {
            String text = VfsUtilCore.loadText(target);
            Matcher matcher = Pattern.compile("(?m)\\bfun\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)").matcher(text);
            while (matcher.find()) if (matcher.group(1).startsWith(partial)) names.add(matcher.group(1));
        } catch (java.io.IOException ignored) {
            // The manifest annotator reports unreadable files; completion remains best-effort.
        }
        return names;
    }

    private static Set<String> startupEvents(
        @NotNull CompletionParameters parameters,
        @NotNull String partial
    ) {
        Set<String> events = new LinkedHashSet<>();
        for (var module : FrogletInterfaceSupport.registeredModules(parameters.getOriginalFile().getProject()).keySet()) {
            for (var event : FrogletInterfaceSupport.events(parameters.getOriginalFile().getProject(), module)) {
                String name = event.getName();
                if (name != null && name.startsWith(partial)) events.add(name);
            }
        }
        VirtualFile manifest = parameters.getOriginalFile().getVirtualFile();
        if (manifest != null && manifest.getParent() != null) {
            VfsUtilCore.iterateChildrenRecursively(manifest.getParent(), null, file -> {
                if (!file.isDirectory() && file.getName().endsWith(".flet")) {
                    try {
                        Matcher matcher = Pattern.compile("(?m)^\\s*event\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)").matcher(
                            VfsUtilCore.loadText(file));
                        while (matcher.find()) if (matcher.group(1).startsWith(partial)) events.add(matcher.group(1));
                    } catch (java.io.IOException ignored) {
                        // Best-effort source event completion.
                    }
                }
                return true;
            });
        }
        return events;
    }
}
