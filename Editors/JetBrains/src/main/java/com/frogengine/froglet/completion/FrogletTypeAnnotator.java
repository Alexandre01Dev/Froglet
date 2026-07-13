package com.frogengine.froglet.completion;

import com.frogengine.froglet.psi.FrogletFile;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.psi.PsiElement;
import org.jetbrains.annotations.NotNull;

public final class FrogletTypeAnnotator implements Annotator {
    @Override public void annotate(@NotNull PsiElement element, @NotNull AnnotationHolder holder) {
        if (!(element instanceof FrogletFile file) || file.getName().endsWith(".fleti")) return;
        for (FrogletTypeAnalyzer.Issue issue : FrogletTypeAnalyzer.analyze(file.getText())) {
            holder.newAnnotation(
                    issue.warning() ? HighlightSeverity.WARNING : HighlightSeverity.ERROR,
                    issue.code() + " " + issue.message()
                )
                .range(issue.range())
                .create();
        }
    }
}
