package com.frogengine.froglet.project;

import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.openapi.util.TextRange;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import org.jetbrains.annotations.NotNull;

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
    }
}
