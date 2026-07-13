package com.frogengine.froglet.generation;

import com.frogengine.froglet.psi.FrogletClassDeclaration;
import com.intellij.openapi.actionSystem.AnAction;
import com.intellij.openapi.actionSystem.AnActionEvent;
import com.intellij.openapi.actionSystem.CommonDataKeys;
import com.intellij.openapi.command.WriteCommandAction;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.ui.popup.JBPopupFactory;
import com.intellij.psi.PsiDocumentManager;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;

public final class FrogletGenerateClassMemberAction extends AnAction {
    @Override
    public void update(@NotNull AnActionEvent event) {
        event.getPresentation().setEnabledAndVisible(classAtCaret(event) != null);
    }

    @Override
    public void actionPerformed(@NotNull AnActionEvent event) {
        FrogletClassDeclaration declaration = classAtCaret(event);
        Editor editor = event.getData(CommonDataKeys.EDITOR);
        Project project = event.getProject();
        if (declaration == null || editor == null || project == null) return;
        var candidates = FrogletClassGenerationSupport.candidates(declaration);
        if (candidates.isEmpty()) return;
        JBPopupFactory.getInstance().createPopupChooserBuilder(candidates)
            .setTitle("Generate Froglet class member")
            .setRenderer(new com.intellij.ui.SimpleListCellRenderer<>() {
                @Override public void customize(
                    @NotNull javax.swing.JList<? extends FrogletClassGenerationSupport.Candidate> list,
                    FrogletClassGenerationSupport.Candidate value,
                    int index,
                    boolean selected,
                    boolean hasFocus
                ) {
                    setText(value.label());
                }
            })
            .setItemChosenCallback(candidate -> insert(project, editor, declaration, candidate.text()))
            .createPopup()
            .showInBestPositionFor(editor);
    }

    private static void insert(Project project, Editor editor, FrogletClassDeclaration declaration, String text) {
        int offset = declaration.getTextRange().getEndOffset() - 1;
        String indented = "\n\n" + text.indent(4).stripTrailing() + "\n";
        WriteCommandAction.runWriteCommandAction(project, "Generate Froglet class member", null, () -> {
            editor.getDocument().insertString(offset, indented);
            PsiDocumentManager.getInstance(project).commitDocument(editor.getDocument());
            editor.getCaretModel().moveToOffset(offset + indented.length());
        }, declaration.getContainingFile());
    }

    private static FrogletClassDeclaration classAtCaret(AnActionEvent event) {
        Editor editor = event.getData(CommonDataKeys.EDITOR);
        PsiFile file = event.getData(CommonDataKeys.PSI_FILE);
        if (editor == null || file == null || !file.getName().endsWith(".flet")) return null;
        PsiElement element = file.findElementAt(editor.getCaretModel().getOffset());
        return PsiTreeUtil.getParentOfType(element, FrogletClassDeclaration.class, false);
    }
}
