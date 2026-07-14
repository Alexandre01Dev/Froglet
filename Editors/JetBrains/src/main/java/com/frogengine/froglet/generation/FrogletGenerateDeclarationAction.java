package com.frogengine.froglet.generation;

import com.frogengine.froglet.FrogletLanguage;
import com.intellij.openapi.actionSystem.AnAction;
import com.intellij.openapi.actionSystem.AnActionEvent;
import com.intellij.openapi.actionSystem.CommonDataKeys;
import com.intellij.openapi.command.WriteCommandAction;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.ui.popup.JBPopupFactory;
import com.intellij.psi.PsiElement;
import com.intellij.psi.PsiFile;
import com.intellij.psi.util.PsiTreeUtil;
import org.jetbrains.annotations.NotNull;

import java.util.List;

/** Generate top-level Froglet declarations from the IDE Generate menu. */
public final class FrogletGenerateDeclarationAction extends AnAction {
    private static final List<Candidate> CANDIDATES = List.of(
        new Candidate("Class", "class ClassName {\n}"),
        new Candidate("Abstract class", "abstract class ClassName {\n}"),
        new Candidate("Interface", "interface InterfaceName {\n}"),
        new Candidate("Function", "fun functionName(): Void {\n}")
    );

    @Override
    public void update(@NotNull AnActionEvent event) {
        event.getPresentation().setEnabledAndVisible(isModuleContext(event));
    }

    @Override
    public void actionPerformed(@NotNull AnActionEvent event) {
        PsiFile file = event.getData(CommonDataKeys.PSI_FILE);
        Editor editor = event.getData(CommonDataKeys.EDITOR);
        Project project = event.getProject();
        if (file == null || editor == null || project == null || !isModuleContext(event)) return;
        JBPopupFactory.getInstance().createPopupChooserBuilder(CANDIDATES)
            .setTitle("Generate Froglet declaration")
            .setRenderer(new com.intellij.ui.SimpleListCellRenderer<>() {
                @Override
                public void customize(
                    @NotNull javax.swing.JList<? extends Candidate> list,
                    Candidate value,
                    int index,
                    boolean selected,
                    boolean hasFocus
                ) {
                    setText(value.label());
                }
            })
            .setItemChosenCallback(candidate -> insert(project, editor, file, candidate.text()))
            .createPopup()
            .showInBestPositionFor(editor);
    }

    @Override
    public boolean isDumbAware() {
        return true;
    }

    private static boolean isModuleContext(AnActionEvent event) {
        PsiFile file = event.getData(CommonDataKeys.PSI_FILE);
        Editor editor = event.getData(CommonDataKeys.EDITOR);
        if (file == null || editor == null || !file.getName().endsWith(".flet") ||
            !file.getLanguage().isKindOf(FrogletLanguage.INSTANCE)) return false;
        PsiElement element = file.findElementAt(editor.getCaretModel().getOffset());
        return PsiTreeUtil.getParentOfType(
            element,
            com.frogengine.froglet.psi.FrogletClassDeclaration.class,
            com.frogengine.froglet.psi.FrogletInterfaceDeclaration.class
        ) == null;
    }

    private static void insert(Project project, Editor editor, PsiFile file, String declaration) {
        String source = file.getText();
        String separator = source.isBlank() ? "" : source.endsWith("\n") ? "\n" : "\n\n";
        int offset = editor.getDocument().getTextLength();
        String text = separator + declaration + "\n";
        WriteCommandAction.runWriteCommandAction(project, "Generate Froglet declaration", null, () -> {
            editor.getDocument().insertString(offset, text);
            String placeholder = declaration.contains("ClassName") ? "ClassName" :
                declaration.contains("InterfaceName") ? "InterfaceName" : "functionName";
            int nameStart = declaration.indexOf(placeholder);
            int nameLength = placeholder.length();
            int nameOffset = offset + separator.length() + nameStart;
            if (nameStart >= 0) {
                editor.getCaretModel().moveToOffset(nameOffset);
                editor.getSelectionModel().setSelection(nameOffset, nameOffset + nameLength);
            }
        }, file);
    }

    public record Candidate(String label, String text) {
    }
}
