package com.frogengine.froglet.project;

import com.frogengine.froglet.interfaces.FrogletInterfaceSupport;
import com.intellij.codeInsight.completion.CompletionContributor;
import com.intellij.codeInsight.completion.CompletionParameters;
import com.intellij.codeInsight.completion.CompletionProvider;
import com.intellij.codeInsight.completion.CompletionResultSet;
import com.intellij.codeInsight.completion.CompletionType;
import com.intellij.codeInsight.lookup.LookupElementBuilder;
import com.intellij.patterns.PlatformPatterns;
import com.intellij.util.ProcessingContext;
import org.jetbrains.annotations.NotNull;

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
}
