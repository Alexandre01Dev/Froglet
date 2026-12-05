package com.frogengine.froglet.run;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import com.intellij.execution.ExecutionException;
import com.intellij.execution.RunContentExecutor;
import com.intellij.execution.configurations.GeneralCommandLine;
import com.intellij.execution.process.OSProcessHandler;
import com.intellij.openapi.actionSystem.ActionUpdateThread;
import com.intellij.openapi.actionSystem.AnAction;
import com.intellij.openapi.actionSystem.AnActionEvent;
import com.intellij.openapi.actionSystem.CommonDataKeys;
import com.intellij.openapi.fileEditor.FileDocumentManager;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.ui.Messages;
import com.intellij.openapi.vfs.VirtualFile;
import org.jetbrains.annotations.NotNull;

import java.nio.file.Path;
import java.util.List;

public final class FrogletRunFileAction extends AnAction {
    @Override public void actionPerformed(@NotNull AnActionEvent event) {
        Project project = event.getProject();
        VirtualFile file = event.getData(CommonDataKeys.VIRTUAL_FILE);
        if (project == null || file == null || !file.isInLocalFileSystem()) return;
        Path entryFile = file.toNioPath();
        Path projectBase = project.getBasePath() == null ? null : Path.of(project.getBasePath());
        Path coreProject = FrogletRunnerCommand.findCoreProject(entryFile, projectBase);
        if (coreProject == null) {
            Messages.showErrorDialog(
                project,
                "Core/Core.csproj could not be found in the Froglet file or project parent directories.",
                "Run Froglet File"
            );
            return;
        }
        FrogletRunDialog dialog = new FrogletRunDialog(project);
        if (!dialog.showAndGet()) return;
        List<String> command = FrogletRunnerCommand.build(coreProject, entryFile, dialog.options());
        try {
            FileDocumentManager.getInstance().saveAllDocuments();
            GeneralCommandLine commandLine = new GeneralCommandLine(command)
                .withWorkDirectory(coreProject.getParent().getParent().toString());
            OSProcessHandler process = new OSProcessHandler(commandLine);
            FrogletRunnerCommand.Options options = dialog.options();
            String backend = FrogletRunnerCommand.backendStatus(options).label();
            new RunContentExecutor(project, process)
                .withTitle("Froglet " + backend + " · " + file.getName())
                .withActivateToolWindow(true)
                .withFocusToolWindow(true)
                .run();
        } catch (ExecutionException exception) {
            Messages.showErrorDialog(project, exception.getMessage(), "Unable to Run Froglet");
        }
    }

    @Override public void update(@NotNull AnActionEvent event) {
        VirtualFile file = event.getData(CommonDataKeys.VIRTUAL_FILE);
        boolean available = file != null && file.isInLocalFileSystem() &&
            (file.getName().toLowerCase(java.util.Locale.ROOT).endsWith(".flet") ||
                file.getName().equalsIgnoreCase(FrogletGeneratedSyntax.MODULES.projectManifest().fileName()) ||
                file.getName().equalsIgnoreCase(FrogletGeneratedSyntax.MODULES.projectManifest().legacyFileName()));
        event.getPresentation().setEnabledAndVisible(available);
    }

    @Override public @NotNull ActionUpdateThread getActionUpdateThread() {
        return ActionUpdateThread.BGT;
    }
}
