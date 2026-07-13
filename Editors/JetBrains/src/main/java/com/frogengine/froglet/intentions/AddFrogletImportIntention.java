package com.frogengine.froglet.intentions;

import com.frogengine.froglet.FrogletLanguage;
import com.frogengine.froglet.modules.FrogletModuleResolver;
import com.intellij.codeInsight.intention.IntentionAction;
import com.intellij.openapi.command.WriteCommandAction;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.project.Project;
import com.intellij.psi.PsiFile;
import org.jetbrains.annotations.NotNull;

public final class AddFrogletImportIntention implements IntentionAction {
    private final String qualifiedName;

    public AddFrogletImportIntention(@NotNull String qualifiedName) {
        this.qualifiedName = qualifiedName;
    }

    @Override public @NotNull String getText() {
        return "Import '" + qualifiedName + "'";
    }

    @Override public @NotNull String getFamilyName() {
        return "Froglet imports";
    }

    @Override public boolean isAvailable(@NotNull Project project, Editor editor, PsiFile file) {
        return file.getLanguage().isKindOf(FrogletLanguage.INSTANCE) &&
            FrogletModuleResolver.autoImportEdit(file, file.getText(), qualifiedName) != null;
    }

    @Override public void invoke(@NotNull Project project, Editor editor, PsiFile file) {
        FrogletModuleResolver.AutoImportEdit edit = FrogletModuleResolver.autoImportEdit(
            file,
            file.getText(),
            qualifiedName
        );
        if (edit == null) return;
        WriteCommandAction.runWriteCommandAction(
            project,
            () -> editor.getDocument().insertString(edit.offset(), edit.text())
        );
    }

    @Override public boolean startInWriteAction() {
        return false;
    }
}
