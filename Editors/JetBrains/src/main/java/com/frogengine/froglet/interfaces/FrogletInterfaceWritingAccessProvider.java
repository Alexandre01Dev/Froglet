package com.frogengine.froglet.interfaces;

import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.openapi.vfs.WritingAccessProvider;
import org.jetbrains.annotations.NotNull;

import java.util.Collection;

public final class FrogletInterfaceWritingAccessProvider extends WritingAccessProvider {
    @Override public @NotNull Collection<VirtualFile> requestWriting(
        @NotNull Collection<? extends VirtualFile> files
    ) {
        return files.stream()
            .filter(file -> file.getName().endsWith(".fleti"))
            .map(file -> (VirtualFile)file)
            .toList();
    }

    @Override public boolean isPotentiallyWritable(@NotNull VirtualFile file) {
        return !file.getName().endsWith(".fleti");
    }

    @Override public @NotNull String getReadOnlyMessage() {
        return "Froglet interface declarations are generated and read-only.";
    }
}
