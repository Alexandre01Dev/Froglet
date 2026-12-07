package com.frogengine.froglet.pond;

import com.intellij.ide.trustedProjects.TrustedProjects;
import com.intellij.openapi.Disposable;
import com.intellij.openapi.components.Service;
import com.intellij.openapi.diagnostic.Logger;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.util.SystemInfo;
import com.intellij.util.concurrency.AppExecutorUtil;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.ScheduledFuture;
import java.util.concurrent.TimeUnit;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

/**
 * One pond server per project root, shared by the graph editors of that root, started when the first is shown and
 * stopped five minutes after the last is closed, or with the project. Nothing starts in a project the IDE does not
 * trust, whichever pond was found, and the plugin never passes {@code --allow-native}: frog asks its question in a
 * terminal the user opens (see {@link PondGraphEditor}).
 */
@Service(Service.Level.PROJECT)
public final class PondServerService implements Disposable {

    private static final Logger LOG = Logger.getInstance(PondServerService.class);
    private static final long IDLE_MS = 5 * 60 * 1000;
    private static final long GRACE_MS = 2000;

    private final Project project;
    private final Map<Path, Entry> entries = new HashMap<>();
    private final Map<Path, String> versions = new HashMap<>();
    private boolean disposed;

    private static final class Entry {
        CompletableFuture<PondServer> server;
        int users;
        @Nullable ScheduledFuture<?> idleStop;
    }

    public PondServerService(@NotNull Project project) {
        this.project = project;
    }

    public static @NotNull PondServerService getInstance(@NotNull Project project) {
        return project.getService(PondServerService.class);
    }

    /** Where pond is, for this root: the system property, the PATH, or {@code frog x pond}. */
    public @NotNull PondProjects.Resolved resolve(@NotNull Path root) {
        return PondProjects.resolvePond(root, System.getProperty(PondProjects.PATH_PROPERTY), System.getenv("PATH"),
            SystemInfo.isWindows);
    }

    /** The message for a pond that was not found, and what the user can do. */
    public static @NotNull String notFoundMessage(@NotNull PondProjects.Resolved resolved) {
        String install = resolved.frog() != null
            ? "Install it with frog tool install " + PondProjects.POND_PACKAGE + "."
            : "Install frog, then pond (frog tool install " + PondProjects.POND_PACKAGE + ").";
        String project = resolved.declared() ? ""
            : " Or add it to this project (frog add --tool " + PondProjects.POND_PACKAGE
                + "); then frog x pond works here.";
        return "pond is not installed. " + install + project;
    }

    /**
     * The server for a root, started if needed; every call must be paired with {@link #release}. Fails with a
     * {@link PondServer.Failure}: pond's error code, {@code not-found}, {@code untrusted}, or the start's own.
     */
    public synchronized @NotNull CompletableFuture<PondServer> acquire(@NotNull Path root) {
        if (disposed) {
            return CompletableFuture.failedFuture(new PondServer.Failure("disposed", "The project is closing.", null));
        }
        Entry entry = entries.computeIfAbsent(root, key -> new Entry());
        entry.users++;
        if (entry.idleStop != null) {
            entry.idleStop.cancel(false);
            entry.idleStop = null;
        }
        if (entry.server != null) {
            boolean failed = entry.server.isCompletedExceptionally();
            PondServer running = entry.server.isDone() && !failed ? entry.server.getNow(null) : null;
            if (!failed && (running == null || running.isAlive())) {
                return entry.server;
            }
        }
        entry.server = start(root);
        return entry.server;
    }

    /** What {@code pond --version} said for this root's pond, once its server has started; null before, or if it said nothing. */
    public synchronized @Nullable String version(@NotNull Path root) {
        return versions.get(root);
    }

    /**
     * Drops the server of a root, running or not, and stops it, so that the next {@link #acquire} starts a fresh one:
     * a pond that served no page may still be the old one running (the Retry button after a silent page).
     */
    public void discard(@NotNull Path root) {
        CompletableFuture<PondServer> server = null;
        synchronized (this) {
            Entry entry = entries.get(root);
            if (entry != null) {
                server = entry.server;
                entry.server = null;
            }
            versions.remove(root);
        }
        stopLater(server);
    }

    /** Forgets a failed or stopped server, so that the next {@link #acquire} starts it again (the Retry button). */
    public synchronized void forget(@NotNull Path root) {
        Entry entry = entries.get(root);
        if (entry != null && entry.server != null && entry.server.isDone()) {
            PondServer server = entry.server.isCompletedExceptionally() ? null : entry.server.getNow(null);
            if (server == null || !server.isAlive()) {
                entry.server = null;
            }
        }
    }

    public synchronized void release(@NotNull Path root) {
        Entry entry = entries.get(root);
        if (entry == null || entry.users == 0) {
            return;
        }
        entry.users--;
        if (entry.users == 0 && !disposed) {
            entry.idleStop = AppExecutorUtil.getAppScheduledExecutorService().schedule(() -> idleStop(root, entry),
                IDLE_MS, TimeUnit.MILLISECONDS);
        }
    }

    private void idleStop(Path root, Entry entry) {
        CompletableFuture<PondServer> server;
        synchronized (this) {
            if (entry.users > 0 || entries.get(root) != entry) {
                return;
            }
            entries.remove(root);
            server = entry.server;
        }
        stopLater(server);
    }

    private CompletableFuture<PondServer> start(Path root) {
        if (!TrustedProjects.isProjectTrusted(project)) {
            return CompletableFuture.failedFuture(new PondServer.Failure("untrusted",
                "pond runs only in trusted projects: starting it builds the project.", null));
        }
        PondProjects.Resolved resolved = resolve(root);
        if (!resolved.found()) {
            return CompletableFuture.failedFuture(new PondServer.Failure("not-found", notFoundMessage(resolved), null));
        }
        List<String> command = PondProjects.serveCommand(resolved.launch(), root);
        LOG.info("pond: starting " + String.join(" ", command) + " (" + resolved.launch().origin() + ")");
        CompletableFuture<PondServer> future = new CompletableFuture<>();
        List<String> versionCommand = new ArrayList<>();
        versionCommand.add(resolved.launch().command());
        versionCommand.addAll(resolved.launch().args());
        AppExecutorUtil.getAppExecutorService().execute(() -> {
            try {
                CompletableFuture<String> versionAsked = CompletableFuture.supplyAsync(
                    () -> PondPage.version(versionCommand, PondPage.VERSION_TIMEOUT_MS),
                    AppExecutorUtil.getAppExecutorService());
                PondServer server = PondServer.start(command, null, PondServer.START_TIMEOUT_MS,
                    line -> LOG.info("pond: " + line));
                String version = null;
                try {
                    version = versionAsked.get(PondPage.VERSION_TIMEOUT_MS + 2000, TimeUnit.MILLISECONDS);
                } catch (InterruptedException error) {
                    Thread.currentThread().interrupt();
                } catch (java.util.concurrent.ExecutionException | java.util.concurrent.TimeoutException error) {
                    // The version is for messages only.
                }
                LOG.info("pond version: " + (version != null ? version : "not told (pond --version printed nothing)")
                    + " (" + versionCommand.get(0) + ")");
                synchronized (this) {
                    if (version != null) {
                        versions.put(root, version);
                    }
                }
                boolean keep;
                synchronized (this) {
                    keep = !disposed;
                }
                if (!keep) {
                    server.stop(GRACE_MS);
                    future.completeExceptionally(new PondServer.Failure("disposed", "The project is closing.", null));
                    return;
                }
                future.complete(server);
            } catch (PondServer.Failure failure) {
                LOG.info("pond: " + failure.code + ": " + failure.getMessage());
                future.completeExceptionally(failure);
            } catch (RuntimeException error) {
                LOG.warn("pond: could not start", error);
                future.completeExceptionally(new PondServer.Failure("spawn", String.valueOf(error.getMessage()), null));
            }
        });
        return future;
    }

    private static void stopLater(@Nullable CompletableFuture<PondServer> server) {
        if (server == null) {
            return;
        }
        // The stdin is closed at once (pond stops at EOF even if the IDE exits now); the wait is not on this thread.
        server.thenAccept(running -> {
            running.closeInput();
            AppExecutorUtil.getAppExecutorService().execute(() -> running.stop(GRACE_MS));
        });
    }

    @Override
    public void dispose() {
        List<CompletableFuture<PondServer>> servers = new ArrayList<>();
        synchronized (this) {
            disposed = true;
            for (Entry entry : entries.values()) {
                if (entry.idleStop != null) {
                    entry.idleStop.cancel(false);
                }
                if (entry.server != null) {
                    servers.add(entry.server);
                }
            }
            entries.clear();
        }
        for (CompletableFuture<PondServer> server : servers) {
            stopLater(server);
        }
    }
}
