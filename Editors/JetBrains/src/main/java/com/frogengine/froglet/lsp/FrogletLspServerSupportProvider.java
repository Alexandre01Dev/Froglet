package com.frogengine.froglet.lsp;

import com.frogengine.froglet.generated.FrogletGeneratedLanguages;
import com.intellij.execution.configurations.GeneralCommandLine;
import com.intellij.openapi.diagnostic.Logger;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.platform.lsp.api.LspServerSupportProvider;
import com.intellij.platform.lsp.api.ProjectWideLspServerDescriptor;
import java.util.List;
import org.jetbrains.annotations.NotNull;

/**
 * Connects the IDE to {@code froglet-lsp}.
 *
 * <p><b>Why the platform API rather than LSP4IJ.</b> JetBrains ships {@code
 * com.intellij.platform.lsp} only in its commercial IDEs, which is why LSP4IJ exists. This plugin
 * targets {@code rider("2025.3")} — a commercial IDE — so the API is available and LSP4IJ would
 * only add a third-party dependency to work around a problem that does not apply here. The
 * condition that would reverse this decision is recorded in {@code Editors/PARITY.md}: targeting
 * IntelliJ IDEA Community, PyCharm Community or Android Studio, where the API is absent.
 */
public final class FrogletLspServerSupportProvider implements LspServerSupportProvider {

    private static final Logger LOG = Logger.getInstance(FrogletLspServerSupportProvider.class);

    @Override
    public void fileOpened(
        @NotNull Project project,
        @NotNull VirtualFile file,
        @NotNull LspServerStarter starter) {

        if (!isFroglet(file)) {
            return;
        }

        FrogletLspServerLocator.Resolved resolved = FrogletLspServerLocator.resolve(project);
        if (resolved == null) {
            // Silence here would look like a broken plugin. The log names the four places
            // looked at, which is what a user needs in order to fix it.
            LOG.warn(
                "froglet-lsp was not found; diagnostics and completion stay silent. "
                + "Set the property " + FrogletLspServerLocator.PATH_SETTING
                + ", the FROGLET_LSP variable, or put the native frog on the PATH.");
            return;
        }

        starter.ensureServerStarted(new FrogletLspServerDescriptor(project, resolved));
    }

    /**
     * Whether froglet-lsp serves the file: the list generated from the language registry (Editors/Languages), so
     * .flet, .fleti, .fletx and .moss today, and whatever the registry adds tomorrow, without a hand-kept list here.
     */
    private static boolean isFroglet(@NotNull VirtualFile file) {
        return FrogletGeneratedLanguages.isServed(file.getName());
    }

    /** One server per project, which is what the server itself assumes. */
    private static final class FrogletLspServerDescriptor extends ProjectWideLspServerDescriptor {

        private final FrogletLspServerLocator.Resolved resolved;

        FrogletLspServerDescriptor(@NotNull Project project, @NotNull FrogletLspServerLocator.Resolved resolved) {
            super(project, "Froglet");
            this.resolved = resolved;
        }

        @Override
        public boolean isSupportedFile(@NotNull VirtualFile file) {
            return isFroglet(file);
        }

        /** The registry's language id (froglet, froglet-interface, fletx, moss), not the platform's guess. */
        @Override
        public @NotNull String getLanguageId(@NotNull VirtualFile file) {
            String languageId = FrogletGeneratedLanguages.languageId(file.getName());
            return languageId != null ? languageId : super.getLanguageId(file);
        }

        @Override
        public @NotNull GeneralCommandLine createCommandLine() {
            List<String> command = resolved.command();
            LOG.info("froglet-lsp: " + String.join(" ", command) + " (from " + resolved.origin() + ")");

            GeneralCommandLine commandLine = new GeneralCommandLine(command);
            // Started from the home folder, never from the project: its files are data, and on Windows a process's
            // current folder is searched for native libraries (Docs/froglet/security.md).
            commandLine.setWorkDirectory(System.getProperty("user.home"));

            commandLine.setCharset(java.nio.charset.StandardCharsets.UTF_8);
            return commandLine;
        }
    }
}
