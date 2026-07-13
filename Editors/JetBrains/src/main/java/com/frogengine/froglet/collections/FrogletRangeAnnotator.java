package com.frogengine.froglet.collections;

import com.frogengine.froglet.highlighting.FrogletSyntaxHighlighter;
import com.frogengine.froglet.psi.FrogletElementTypes;
import com.intellij.lang.annotation.AnnotationHolder;
import com.intellij.lang.annotation.Annotator;
import com.intellij.lang.annotation.HighlightSeverity;
import com.intellij.psi.PsiElement;
import org.jetbrains.annotations.NotNull;

/** Applies keyword styling to the contextual range modifier without reserving the identifier globally. */
public final class FrogletRangeAnnotator implements Annotator {
    @Override
    public void annotate(@NotNull PsiElement element, @NotNull AnnotationHolder holder) {
        if (element.getNode() != null &&
            element.getNode().getElementType() == FrogletElementTypes.RANGE_STEP_KEYWORD) {
            holder.newSilentAnnotation(HighlightSeverity.INFORMATION)
                .range(element)
                .textAttributes(FrogletSyntaxHighlighter.KEYWORD)
                .create();
        }
    }
}
