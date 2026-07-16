package com.frogengine.froglet.project;

import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.openapi.util.TextRange;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.PsiManager;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;

import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class FrogletProjectAnnotator implements Annotator {
    @Override public void annotate(@NotNull PsiElement element, @NotNull AnnotationHolder holder) {
        if (!(element instanceof PsiFile file) || file.getLanguage() != FrogletProjectLanguage.INSTANCE) return;
        FrogletProjectManifestSupport.Result result = FrogletProjectManifestSupport.parse(
            file.getText(),
            file.getVirtualFile(),
            FrogletInterfaceSupport.registeredModules(file.getProject()).keySet()
        );
        for (FrogletProjectManifestSupport.Issue issue : result.issues()) {
            int start = Math.min(file.getTextLength(), issue.offset());
            int end = Math.min(file.getTextLength(), issue.offset() + issue.length());
            holder.newAnnotation(HighlightSeverity.ERROR, issue.code() + " " + issue.message())
                .range(new TextRange(start, Math.max(start, end)))
                .create();
        }
        validateStartupTarget(file, result.startup(), holder);
    }

    private static void validateStartupTarget(
        @NotNull PsiFile manifest,
        FrogletProjectManifestSupport.Startup startup,
        @NotNull AnnotationHolder holder
    ) {
        if (startup == null || startup.isRoot()) return;
        VirtualFile manifestFile = manifest.getVirtualFile();
        VirtualFile targetFile = manifestFile == null || manifestFile.getParent() == null
            ? null : manifestFile.getParent().findFileByRelativePath(startup.relativePath());
        if (targetFile == null) return; // The parser already reports an invalid startup path.
        PsiFile target = PsiManager.getInstance(manifest.getProject()).findFile(targetFile);
        if (target == null) return;
        if (startup.isFunction()) {
            boolean found = PsiTreeUtil.findChildrenOfType(
                target, com.frogengine.froglet.psi.FrogletFunctionDeclaration.class
            ).stream().anyMatch(function -> startup.target().equals(function.getName()));
            if (!found) annotateStartup(manifest, startup,
                "Startup function '" + startup.target() + "' was not found in '" + startup.relativePath() + "'.",
                holder);
            return;
        }
        String moduleName = startup.relativePath().replace('\\', '/').replace('/', '.');
        if (moduleName.endsWith(".flet")) moduleName = moduleName.substring(0, moduleName.length() - 5);
        Matcher sourceEvent = Pattern.compile(
            "(?m)^\\s*event\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)\\s*\\("
        ).matcher(target.getText());
        boolean found = false;
        while (sourceEvent.find()) {
            if ((moduleName + "." + sourceEvent.group(1)).equals(startup.target())) {
                found = true;
                break;
            }
        }
        if (!found) {
            for (String module : FrogletInterfaceSupport.registeredModules(manifest.getProject()).keySet()) {
                if (FrogletInterfaceSupport.findEvent(manifest.getProject(), module, startup.target()) != null) {
                    found = true;
                    break;
                }
            }
        }
        if (!found) annotateStartup(manifest, startup,
            "Startup event '" + startup.target() + "' was not found.", holder);
    }

    private static void annotateStartup(
        @NotNull PsiFile manifest,
        @NotNull FrogletProjectManifestSupport.Startup startup,
        @NotNull String message,
        @NotNull AnnotationHolder holder
    ) {
        String source = manifest.getText();
        int offset = source.indexOf(startup.relativePath());
        if (offset < 0) offset = 0;
        holder.newAnnotation(HighlightSeverity.ERROR, "FLET1505 " + message)
            .range(new TextRange(offset, Math.min(manifest.getTextLength(), offset + startup.relativePath().length())))
            .create();
    }
}
