package com.frogengine.froglet.pond;

import com.intellij.openapi.actionSystem.ActionUpdateThread;
import com.intellij.openapi.actionSystem.AnAction;
import com.intellij.openapi.actionSystem.AnActionEvent;
import com.intellij.openapi.actionSystem.CommonDataKeys;
import com.intellij.openapi.fileEditor.FileEditor;
import com.intellij.openapi.fileEditor.FileEditorManager;
import com.intellij.openapi.fileEditor.TextEditorWithPreview;
import com.intellij.openapi.project.DumbAware;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VirtualFile;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

/** Pond: Open Graph to the Side, or back to the editor alone when the graph is shown. */
public final class PondOpenGraphAction extends AnAction implements DumbAware {

    private static @Nullable PondSplitEditor splitEditor(@NotNull AnActionEvent event) {
        Project project = event.getProject();
        VirtualFile file = event.getData(CommonDataKeys.VIRTUAL_FILE);
        if (project == null || file == null) {
            return null;
        }
        FileEditor editor = FileEditorManager.getInstance(project).getSelectedEditor(file);
        return editor instanceof PondSplitEditor split ? split : null;
    }

    @Override
    public @NotNull ActionUpdateThread getActionUpdateThread() {
        return ActionUpdateThread.BGT;
    }

    @Override
    public void update(@NotNull AnActionEvent event) {
        PondSplitEditor split = splitEditor(event);
        event.getPresentation().setEnabledAndVisible(split != null);
        if (split != null) {
            event.getPresentation().setText(split.getLayout() == TextEditorWithPreview.Layout.SHOW_EDITOR
                ? "Pond: Open Graph to the Side" : "Pond: Hide the Graph");
        }
    }

    @Override
    public void actionPerformed(@NotNull AnActionEvent event) {
        PondSplitEditor split = splitEditor(event);
        if (split != null) {
            split.setLayout(split.getLayout() == TextEditorWithPreview.Layout.SHOW_EDITOR
                ? TextEditorWithPreview.Layout.SHOW_EDITOR_AND_PREVIEW : TextEditorWithPreview.Layout.SHOW_EDITOR);
        }
    }
}
