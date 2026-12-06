package com.frogengine.froglet.pond;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.BufferedReader;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;
import java.util.List;
import java.util.Map;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.TimeUnit;
import java.util.function.Consumer;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

/**
 * One {@code pond view --serve --json} process: started from the user's home folder, never through a shell, with its
 * stdin kept open (pond stops when it reaches EOF, so it never outlives the IDE), and its first stdout line read as
 * {@link PondProtocol#checkServeLine}. Without the IDE's classes, so that it is testable against the stand-in the VS
 * Code extension's tests use ({@code Editors/VSCode/test/fixtures/fake-pond/fake-pond.js}).
 */
public final class PondServer {

    /** How long the first line may take: the first start indexes the project. */
    public static final long START_TIMEOUT_MS = 120_000;

    /** A start that failed: pond's own error code, or {@code bad-line}, {@code exited}, {@code timeout}, {@code spawn}. */
    public static final class Failure extends Exception {
        public final String code;
        public final @Nullable String command;

        public Failure(String code, String message, @Nullable String command) {
            super(message, null, false, false);
            this.code = code;
            this.command = command;
        }
    }

    public final Process process;
    public final String url;
    public final int port;
    public final String token;
    public final String project;

    private PondServer(Process process, PondProtocol.ServeLine line) {
        this.process = process;
        this.url = line.url();
        this.port = line.port();
        this.token = line.token();
        this.project = line.project();
    }

    /** pond's origin: {@code http://127.0.0.1:<port>}. */
    public @NotNull String origin() {
        return "http://127.0.0.1:" + port;
    }

    /** The page's address without its fragment. */
    public @NotNull String pageUrl() {
        int hash = url.indexOf('#');
        return hash < 0 ? url : url.substring(0, hash);
    }

    public boolean isAlive() {
        return process.isAlive();
    }

    /**
     * Starts a server and waits for its first line, on the calling thread (never the IDE's event thread).
     *
     * @param environment variables to set on top of the IDE's, or null
     * @param log where pond's stderr lines go
     */
    public static @NotNull PondServer start(@NotNull List<String> command, @Nullable Map<String, String> environment,
                                            long timeoutMs, @NotNull Consumer<String> log) throws Failure {
        if (PondProjects.isBatchFile(command.get(0))) {
            throw new Failure("spawn", command.get(0) + " is a batch file; name pond's executable with -D"
                + PondProjects.PATH_PROPERTY + ".", null);
        }
        ProcessBuilder builder = new ProcessBuilder(command)
            .directory(Path.of(System.getProperty("user.home")).toFile())
            .redirectInput(ProcessBuilder.Redirect.PIPE)
            .redirectOutput(ProcessBuilder.Redirect.PIPE)
            .redirectError(ProcessBuilder.Redirect.PIPE);
        if (environment != null) {
            builder.environment().putAll(environment);
        }
        Process process;
        try {
            process = builder.start();
        } catch (IOException | RuntimeException error) {
            throw new Failure("spawn", "Could not start " + command.get(0) + ": " + error.getMessage(), null);
        }

        StringBuilder lastError = new StringBuilder();
        Thread stderr = new Thread(() -> {
            try (BufferedReader reader = new BufferedReader(
                new InputStreamReader(process.getErrorStream(), StandardCharsets.UTF_8))) {
                String line;
                while ((line = reader.readLine()) != null) {
                    if (!line.isEmpty()) {
                        synchronized (lastError) {
                            lastError.setLength(0);
                            lastError.append(line, 0, Math.min(line.length(), 4000));
                        }
                        log.accept(line);
                    }
                }
            } catch (IOException error) {
                // The process is gone.
            }
        }, "pond stderr");
        stderr.setDaemon(true);
        stderr.start();

        CompletableFuture<String> firstLine = CompletableFuture.supplyAsync(() -> readFirstLine(process.getInputStream()));
        String line;
        try {
            line = firstLine.get(timeoutMs, TimeUnit.MILLISECONDS);
        } catch (java.util.concurrent.TimeoutException error) {
            process.destroyForcibly();
            throw new Failure("timeout", "pond printed nothing for " + Math.round(timeoutMs / 1000.0) + " s.", null);
        } catch (InterruptedException error) {
            Thread.currentThread().interrupt();
            process.destroyForcibly();
            throw new Failure("spawn", "Interrupted while pond started.", null);
        } catch (java.util.concurrent.ExecutionException error) {
            process.destroyForcibly();
            throw new Failure("spawn", "Could not read pond's output: " + error.getCause(), null);
        }

        if (line == null) {
            int code;
            try {
                code = process.waitFor(5, TimeUnit.SECONDS) ? process.exitValue() : -1;
            } catch (InterruptedException error) {
                Thread.currentThread().interrupt();
                code = -1;
            }
            try {
                stderr.join(1000);
            } catch (InterruptedException error) {
                Thread.currentThread().interrupt();
            }
            String last;
            synchronized (lastError) {
                last = lastError.toString().strip();
            }
            throw new Failure("exited", "pond stopped (exit code " + code + ") before serving."
                + (last.isEmpty() ? "" : " " + last), null);
        }
        PondProtocol.ServeLine checked = PondProtocol.checkServeLine(line);
        if (!checked.ok()) {
            process.destroyForcibly();
            throw new Failure("bad-line",
                "pond printed something this plugin does not understand (" + checked.reason() + ").", null);
        }
        if ("error".equals(checked.kind())) {
            throw new Failure(checked.error(), checked.message(), checked.command());
        }
        return new PondServer(process, checked);
    }

    /** The first line, without its end; at most 65536 characters and one more, so an endless line is refused. */
    static @Nullable String readFirstLine(InputStream stream) {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        try {
            int b;
            while ((b = stream.read()) >= 0) {
                if (b == '\n') {
                    break;
                }
                bytes.write(b);
                if (bytes.size() > PondProtocol.MAX_SERVE_LINE * 4 + 4) {
                    break;
                }
            }
            if (b < 0 && bytes.size() == 0) {
                return null;
            }
        } catch (IOException error) {
            if (bytes.size() == 0) {
                return null;
            }
        }
        String line = bytes.toString(StandardCharsets.UTF_8);
        if (line.endsWith("\r")) {
            line = line.substring(0, line.length() - 1);
        }
        return line;
    }

    /** Closes the server's stdin: pond stops when it reaches EOF. */
    public void closeInput() {
        try {
            process.getOutputStream().close();
        } catch (IOException error) {
            // Already closed.
        }
    }

    /** Stops the server: closes its stdin (pond stops at EOF), then kills it if it is still there after a grace period. */
    public void stop(long graceMs) {
        stop(process, graceMs);
    }

    static void stop(Process process, long graceMs) {
        try {
            process.getOutputStream().close();
        } catch (IOException error) {
            // Already closed.
        }
        try {
            if (!process.waitFor(graceMs, TimeUnit.MILLISECONDS)) {
                process.destroyForcibly();
            }
        } catch (InterruptedException error) {
            Thread.currentThread().interrupt();
            process.destroyForcibly();
        }
    }
}
