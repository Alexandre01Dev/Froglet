package com.frogengine.froglet.pond;

import com.intellij.openapi.fileEditor.FileEditor;
import com.intellij.openapi.fileEditor.TextEditor;
import com.intellij.openapi.fileEditor.TextEditorWithPreviewProvider;
import com.intellij.openapi.project.DumbAware;
import org.jetbrains.annotations.NotNull;

/**
 * Froglet files open in a split editor, as Markdown files do: the code, and pond's graph beside it. The graph is
 * hidden until the user shows it (the toolbar's layout buttons, or Pond: Open Graph to the Side); the last layout is
 * kept for the project.
 */
public final class PondSplitEditorProvider extends TextEditorWithPreviewProvider implements DumbAware {

    public PondSplitEditorProvider() {
        super(new PondGraphEditorProvider());
    }

    @Override
    protected @NotNull FileEditor createSplitEditor(@NotNull TextEditor firstEditor, @NotNull FileEditor secondEditor) {
        return new PondSplitEditor(firstEditor, (PondGraphEditor) secondEditor);
    }

    @Override
    public @NotNull String getEditorTypeId() {
        return "froglet-pond-split-editor";
    }
}
