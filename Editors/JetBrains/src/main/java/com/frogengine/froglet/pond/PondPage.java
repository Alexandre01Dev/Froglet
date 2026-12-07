package com.frogengine.froglet.pond;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.TimeUnit;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

/**
 * Whether pond has the editor page and whether it came up, without the IDE's classes, so that it is testable; the VS
 * Code extension does the same in {@code src/pond-server.js} ({@code pondVersion}, {@code askServer}) and
 * {@code src/pond-preview.js} ({@code silenceMessage}).
 *
 * <p>Nothing here comes from the page: the IDE asks pond's own API, on 127.0.0.1 with the server's token, for its own
 * use (the page is installed, the version it reports), and never runs anything the answer says.
 */
public final class PondPage {

    /** A page that has not said {@code ready} after this long is not coming. */
    public static final long READY_TIMEOUT_MS = 6000;
    /** How long one question to pond may take. */
    public static final int ASK_TIMEOUT_MS = 4000;
    /** How long {@code pond --version} may take. */
    public static final long VERSION_TIMEOUT_MS = 8000;

    private static final int MAX_ANSWER = 4 * 1024 * 1024;

    private PondPage() {}

    /** A question pond did not answer: {@code http}, {@code unreachable}, {@code timeout} or {@code answer}. */
    public static final class AskFailure extends Exception {
        public final String code;

        public AskFailure(String code, String message) {
            super(message, null, false, false);
            this.code = code;
        }
    }

    /**
     * One request to a running server: {@code POST /api/message} with the token, as the page does. Returns pond's
     * {@code ok} value (an object). Blocking: never on the IDE's event thread.
     */
    public static @NotNull JsonObject ask(@NotNull String origin, @NotNull String token, @NotNull JsonObject request,
                                          int timeoutMs) throws AskFailure {
        JsonObject withId = new JsonObject();
        withId.addProperty("id", 1);
        for (var entry : request.entrySet()) {
            withId.add(entry.getKey(), entry.getValue());
        }
        JsonObject envelope = new JsonObject();
        envelope.addProperty("channel", "api");
        envelope.addProperty("payload", withId.toString());
        byte[] body = envelope.toString().getBytes(StandardCharsets.UTF_8);
        HttpURLConnection connection = null;
        try {
            connection = (HttpURLConnection) URI.create(origin + "/api/message").toURL().openConnection();
            connection.setRequestMethod("POST");
            connection.setConnectTimeout(timeoutMs);
            connection.setReadTimeout(timeoutMs);
            connection.setInstanceFollowRedirects(false);
            connection.setDoOutput(true);
            connection.setRequestProperty("Content-Type", "application/json");
            connection.setRequestProperty("X-Pond-Token", token);
            connection.setFixedLengthStreamingMode(body.length);
            connection.getOutputStream().write(body);
            int status = connection.getResponseCode();
            if (status != 200) {
                throw new AskFailure("http", "pond answered HTTP " + status + ".");
            }
            String text = readLimited(connection.getInputStream());
            try {
                JsonObject answer = JsonParser.parseString(JsonParser.parseString(text).getAsJsonObject()
                    .get("payload").getAsString()).getAsJsonObject();
                JsonElement ok = answer.get("ok");
                if (ok instanceof JsonObject object) {
                    return object;
                }
                JsonElement error = answer.get("error");
                throw new AskFailure("answer", "pond answered: "
                    + (error != null && error.isJsonPrimitive() && error.getAsJsonPrimitive().isString()
                        ? error.getAsString() : "no result"));
            } catch (RuntimeException error) {
                throw new AskFailure("answer", "pond answered something that is not an answer.");
            }
        } catch (java.net.SocketTimeoutException error) {
            throw new AskFailure("timeout", "pond did not answer in time.");
        } catch (IOException error) {
            throw new AskFailure("unreachable", "pond could not be reached: " + error.getMessage());
        } finally {
            if (connection != null) {
                connection.disconnect();
            }
        }
    }

    private static String readLimited(InputStream stream) throws IOException, AskFailure {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = stream.read(buffer)) >= 0) {
            bytes.write(buffer, 0, count);
            if (bytes.size() > MAX_ANSWER) {
                throw new AskFailure("answer", "pond's answer is too large.");
            }
        }
        return bytes.toString(StandardCharsets.UTF_8);
    }

    /** The question the editor asks first: what the page and the engine are. */
    public static @NotNull JsonObject info(@NotNull String origin, @NotNull String token) throws AskFailure {
        JsonObject request = new JsonObject();
        request.addProperty("op", "info");
        return ask(origin, token, request, ASK_TIMEOUT_MS);
    }

    /**
     * The version pond says it is ({@code pond --version}, its first line), or null when it says nothing in time. The
     * same command line as the server's, never through a shell, never a batch file; blocking.
     */
    public static @Nullable String version(@NotNull List<String> command, long timeoutMs) {
        if (command.isEmpty() || PondProjects.isBatchFile(command.get(0))) {
            return null;
        }
        List<String> line = new ArrayList<>(command);
        line.add("--version");
        Process process;
        try {
            process = new ProcessBuilder(line)
                .directory(Path.of(System.getProperty("user.home")).toFile())
                .redirectError(ProcessBuilder.Redirect.DISCARD)
                .start();
        } catch (IOException | RuntimeException error) {
            return null;
        }
        try {
            process.getOutputStream().close();
        } catch (IOException error) {
            // Nothing to say to it.
        }
        CompletableFuture<byte[]> output = CompletableFuture.supplyAsync(() -> {
            try {
                return process.getInputStream().readNBytes(65536);
            } catch (IOException error) {
                return new byte[0];
            }
        });
        try {
            if (!process.waitFor(timeoutMs, TimeUnit.MILLISECONDS)) {
                process.destroyForcibly();
                return null;
            }
            return firstLine(new String(output.get(2, TimeUnit.SECONDS), StandardCharsets.UTF_8));
        } catch (InterruptedException error) {
            Thread.currentThread().interrupt();
            process.destroyForcibly();
            return null;
        } catch (java.util.concurrent.ExecutionException | java.util.concurrent.TimeoutException error) {
            process.destroyForcibly();
            return null;
        }
    }

    /** The first line that is not blank, trimmed and cut to 200 characters; null if there is none. */
    static @Nullable String firstLine(@NotNull String text) {
        for (String line : text.split("\\r?\\n")) {
            if (!line.isBlank()) {
                String clean = line.strip();
                return clean.length() > 200 ? clean.substring(0, 200) : clean;
            }
        }
        return null;
    }

    private static boolean hasOps(@Nullable JsonObject info) {
        return info != null && info.get("ops") instanceof com.google.gson.JsonArray;
    }

    /** {@code info.page === false}: pond runs but its page files are not installed. */
    private static boolean noPage(JsonObject info) {
        JsonElement page = info.get("page");
        return page != null && page.isJsonPrimitive() && page.getAsJsonPrimitive().isBoolean() && !page.getAsBoolean();
    }

    private static boolean knowsScope(JsonObject info) {
        for (JsonElement op : info.getAsJsonArray("ops")) {
            if (op.isJsonPrimitive() && "scope".equals(op.getAsString())) {
                return true;
            }
        }
        return false;
    }

    /** The message to show when pond's {@code info} says it has no editor page or cannot answer the Function view. */
    public static @Nullable String problemWith(@Nullable String version, @NotNull JsonObject info) {
        if (noPage(info) || (hasOps(info) && !knowsScope(info))) {
            return silenceMessage(version, info, null, READY_TIMEOUT_MS);
        }
        return null;
    }

    /**
     * What the panel says when pond has no editor page, or the page does not come up.
     *
     * @param version what {@code pond --version} said, or null
     * @param info pond's answer to {@code info}, or null
     * @param askError why {@code info} was not answered, or null
     */
    public static @NotNull String silenceMessage(@Nullable String version, @Nullable JsonObject info,
                                                 @Nullable AskFailure askError, long timeoutMs) {
        String who = version != null && !version.isEmpty() ? "pond " + version : "This pond";
        String update = "Update pond with `frog tool install " + PondProjects.POND_PACKAGE + "` (or name another "
            + "one with -D" + PondProjects.PATH_PROPERTY + "), then press Retry.";
        if (info != null && noPage(info)) {
            return who + " is running but does not serve the editor page: its page files are not installed. " + update;
        }
        if (info != null && hasOps(info) && !knowsScope(info)) {
            return who + " serves the page but is too old for it: it does not know the question the Function view "
                + "asks (scope). " + update;
        }
        if (askError != null) {
            return who + " does not answer the editor's requests (" + askError.getMessage() + "). It is probably too "
                + "old for this plugin, or not a pond that serves the editor page. " + update;
        }
        return "The graph page did not start: " + who + " was reached, but its page said nothing in "
            + Math.round(timeoutMs / 1000.0) + " s. The IDE log has pond's lines. " + update;
    }
}
