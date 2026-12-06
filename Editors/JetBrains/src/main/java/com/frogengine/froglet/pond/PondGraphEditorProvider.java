package com.frogengine.froglet.pond;

import com.frogengine.froglet.FrogletFileType;
import com.frogengine.froglet.FrogletInterfaceFileType;
import com.frogengine.froglet.project.FrogletProjectFileType;
import com.intellij.openapi.fileEditor.FileEditor;
import com.intellij.openapi.fileEditor.FileEditorPolicy;
import com.intellij.openapi.fileEditor.FileEditorProvider;
import com.intellij.openapi.fileTypes.FileType;
import com.intellij.openapi.project.DumbAware;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VirtualFile;
import org.jetbrains.annotations.NotNull;

/** The graph half of the split editor; not registered on its own (see {@link PondSplitEditorProvider}). */
final class PondGraphEditorProvider implements FileEditorProvider, DumbAware {

    static boolean isFrogletFile(@NotNull VirtualFile file) {
        FileType type = file.getFileType();
        return type == FrogletFileType.INSTANCE || type == FrogletInterfaceFileType.INSTANCE
            || type == FrogletProjectFileType.INSTANCE;
    }

    @Override
    public boolean accept(@NotNull Project project, @NotNull VirtualFile file) {
        return file.isInLocalFileSystem() && isFrogletFile(file);
    }

    @Override
    public boolean acceptRequiresReadAction() {
        return false;
    }

    @Override
    public @NotNull FileEditor createEditor(@NotNull Project project, @NotNull VirtualFile file) {
        return new PondGraphEditor(project, file);
    }

    @Override
    public @NotNull String getEditorTypeId() {
        return "froglet-pond-graph";
    }

    @Override
    public @NotNull FileEditorPolicy getPolicy() {
        return FileEditorPolicy.PLACE_AFTER_DEFAULT_EDITOR;
    }
}
