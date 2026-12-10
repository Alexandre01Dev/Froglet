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
        FrogletRunDialog dialog = new FrogletRunDialog(project);
        if (!dialog.showAndGet()) return;
        FrogletRunnerCommand.Options options = dialog.options();
        // The engine's Core runs the VM and IL modes where it is above the file; everything else, native C and the
        // web build included, goes through the Froglet CLI, as in VS Code and Neovim.
        Path coreProject = options.mode().coreRuns() ? FrogletRunnerCommand.findCoreProject(entryFile, projectBase) : null;
        List<String> command;
        Path workDirectory;
        try {
            if (coreProject != null) {
                command = FrogletRunnerCommand.build(coreProject, entryFile, options);
                workDirectory = coreProject.getParent().getParent();
            } else {
                List<String> frog = FrogletRunnerCommand.findFrog(entryFile, projectBase);
                if (frog == null) {
                    Messages.showErrorDialog(project,
                        "No Froglet CLI was found: no build of Tools/FrogCli in this checkout, no frog on the PATH, " +
                            "nothing in ~/.frog/bin. Build it with `dotnet build Tools/FrogCli -c Release` or install frog.",
                        "Run Froglet File");
                    return;
                }
                command = FrogletRunnerCommand.buildFrog(frog, entryFile, options);
                workDirectory = entryFile.toAbsolutePath().normalize().getParent();
            }
        } catch (IllegalArgumentException exception) {
            Messages.showErrorDialog(project, exception.getMessage(), "Run Froglet File");
            return;
        }
        try {
            FileDocumentManager.getInstance().saveAllDocuments();
            GeneralCommandLine commandLine = new GeneralCommandLine(command)
                .withWorkDirectory(workDirectory.toString())
                .withEnvironment("NO_COLOR", "1");
            OSProcessHandler process = new OSProcessHandler(commandLine);
            if (options.mode() == FrogletRunnerCommand.Mode.NATIVE || options.mode() == FrogletRunnerCommand.Mode.NATIVE_DEV) {
                NativeBuildProgress.attach(project, process);
            }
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
