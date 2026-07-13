package com.frogengine.froglet.project;

import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.intellij.openapi.util.TextRange;
import com.intellij.patterns.PlatformPatterns;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiReference;
import com.intellij.psi.PsiReferenceBase;
import com.intellij.psi.PsiReferenceContributor;
import com.intellij.psi.PsiReferenceProvider;
import com.intellij.util.ProcessingContext;
import org.jetbrains.annotations.NotNull;

public final class FrogletProjectReferenceContributor extends PsiReferenceContributor {
    @Override public void registerReferenceProviders(@NotNull com.intellij.psi.PsiReferenceRegistrar registrar) {
        registrar.registerReferenceProvider(
            PlatformPatterns.psiElement().withElementType(FrogletProjectTokenTypes.IDENTIFIER),
            new PsiReferenceProvider() {
                @Override public PsiReference @NotNull [] getReferencesByElement(
                    @NotNull PsiElement element,
                    @NotNull ProcessingContext context
                ) {
                    return new PsiReference[]{new PsiReferenceBase<>(
                        element,
                        TextRange.from(0, element.getTextLength()),
                        true
                    ) {
                        @Override public PsiElement resolve() {
                            String source = element.getContainingFile().getText();
                            int lineStart = source.lastIndexOf('\n', Math.max(0, element.getTextOffset() - 1)) + 1;
                            int lineEnd = source.indexOf('\n', element.getTextOffset());
                            if (lineEnd < 0) lineEnd = source.length();
                            String line = source.substring(lineStart, lineEnd).split("#", 2)[0].strip();
                            var matcher = java.util.regex.Pattern.compile(
                                "^include\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)\\s*;?$"
                            ).matcher(line);
                            return matcher.matches()
                                ? FrogletInterfaceSupport.findModuleFile(element.getProject(), matcher.group(1))
                                : null;
                        }
                    }};
                }
            }
        );
    }
}
