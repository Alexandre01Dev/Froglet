package com.frogengine.froglet.run;

import com.intellij.execution.process.ProcessEvent;
import com.intellij.execution.process.ProcessHandler;
import com.intellij.execution.process.ProcessListener;
import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.progress.ProcessCanceledException;
import com.intellij.openapi.progress.ProgressIndicator;
import com.intellij.openapi.progress.ProgressManager;
import com.intellij.openapi.progress.Task;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.util.Key;
import org.jetbrains.annotations.NotNull;

import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;

/**
 * Shows a long {@code frog run --native} build (clang at -O2 can take a minute) as a background task in the status
 * bar, from frog's plain progress line to the line that ends the build or the end of the process. The build runs in
 * the Run tool window's process, apart from the editor; cancelling the task stops it.
 */
final class NativeBuildProgress {
    private NativeBuildProgress() {
    }

    static void attach(Project project, ProcessHandler process) {
        CountDownLatch done = new CountDownLatch(1);
        AtomicBoolean started = new AtomicBoolean();
        process.addProcessListener(new ProcessListener() {
            @Override public void onTextAvailable(@NotNull ProcessEvent event, @NotNull Key outputType) {
                String text = event.getText();
                if (FrogletRunnerCommand.startsNativeBuild(text) && started.compareAndSet(false, true)) {
                    ApplicationManager.getApplication().invokeLater(() -> start(project, process, done));
                } else if (FrogletRunnerCommand.endsNativeBuild(text)) {
                    done.countDown();
                }
            }

            @Override public void processTerminated(@NotNull ProcessEvent event) {
                done.countDown();
            }
        });
    }

    private static void start(Project project, ProcessHandler process, CountDownLatch done) {
        ProgressManager.getInstance().run(new Task.Backgroundable(project, "Froglet: compiling natively", true) {
            @Override public void run(@NotNull ProgressIndicator indicator) {
                indicator.setIndeterminate(true);
                indicator.setText("Compiling natively (clang/gcc; a release build can take a minute)");
                try {
                    while (!done.await(200, TimeUnit.MILLISECONDS)) {
                        indicator.checkCanceled();
                    }
                } catch (ProcessCanceledException cancelled) {
                    process.destroyProcess();
                    throw cancelled;
                } catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }
        });
    }
}
