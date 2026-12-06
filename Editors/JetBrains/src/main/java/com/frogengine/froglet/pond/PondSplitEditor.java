package com.frogengine.froglet.pond;

import com.intellij.ide.util.PropertiesComponent;
import com.intellij.openapi.fileEditor.TextEditor;
import com.intellij.openapi.fileEditor.TextEditorWithPreview;
import com.intellij.openapi.project.Project;
import org.jetbrains.annotations.NotNull;

/** A Froglet file's editor and its graph; the layout last chosen in the project is the one new files open with. */
public final class PondSplitEditor extends TextEditorWithPreview {

    static final String LAYOUT_KEY = "froglet.pond.layout";

    private final Project project;

    PondSplitEditor(@NotNull TextEditor editor, @NotNull PondGraphEditor graph) {
        super(editor, graph, "Froglet Editor and Graph", Layout.SHOW_EDITOR, false, storedLayout(graph.project()));
        this.project = graph.project();
        graph.attach(editor);
    }

    static @NotNull Layout storedLayout(@NotNull Project project) {
        String stored = PropertiesComponent.getInstance(project).getValue(LAYOUT_KEY);
        if (stored != null) {
            for (Layout layout : Layout.values()) {
                if (layout.name().equals(stored)) {
                    return layout;
                }
            }
        }
        return Layout.SHOW_EDITOR;
    }

    @Override
    protected void onLayoutChange(Layout oldValue, Layout newValue) {
        super.onLayoutChange(oldValue, newValue);
        if (newValue != null) {
            PropertiesComponent.getInstance(project).setValue(LAYOUT_KEY, newValue.name(), Layout.SHOW_EDITOR.name());
        }
    }
}
