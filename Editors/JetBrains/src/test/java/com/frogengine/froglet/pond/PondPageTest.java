package com.frogengine.froglet.pond;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;
import static org.junit.Assert.fail;

import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import com.sun.net.httpserver.HttpServer;
import java.io.IOException;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.CopyOnWriteArrayList;
import org.junit.After;
import org.junit.Before;
import org.junit.Test;

/** What the panel says when pond has no page or the page stays silent, and the questions the IDE asks pond. */
public final class PondPageTest {

    private static final String TOKEN = "AbCdEfGhIjKlMnOpQrStUv";

    private HttpServer web;
    private final List<String> seen = new CopyOnWriteArrayList<>();

    @Before
    public void listen() throws IOException {
        web = HttpServer.create(new InetSocketAddress(InetAddress.getLoopbackAddress(), 0), 0);
        web.createContext("/api/message", exchange -> {
            String body = new String(exchange.getRequestBody().readAllBytes(), StandardCharsets.UTF_8);
            JsonObject request = JsonParser.parseString(JsonParser.parseString(body).getAsJsonObject().get("payload")
                .getAsString()).getAsJsonObject();
            seen.add(exchange.getRequestMethod() + " " + exchange.getRequestURI() + " token="
                + exchange.getRequestHeaders().getFirst("X-Pond-Token") + " " + body);
            String op = request.get("op").getAsString();
            int status = 200;
            String answer;
            if (!TOKEN.equals(exchange.getRequestHeaders().getFirst("X-Pond-Token"))) {
                status = 401;
                answer = "{}";
            } else if (op.equals("boom")) {
                answer = envelope("{\"id\":1,\"error\":\"usage: unknown op `boom`\"}");
            } else if (op.equals("garbage")) {
                answer = "not json";
            } else if (op.equals("slow")) {
                try {
                    Thread.sleep(1500);
                } catch (InterruptedException error) {
                    Thread.currentThread().interrupt();
                }
                answer = envelope("{\"id\":1,\"ok\":{}}");
            } else {
                answer = envelope("{\"id\":1,\"ok\":{\"page\":true,\"op\":\"" + op + "\"}}");
            }
            byte[] bytes = answer.getBytes(StandardCharsets.UTF_8);
            exchange.sendResponseHeaders(status, bytes.length);
            exchange.getResponseBody().write(bytes);
            exchange.close();
        });
        web.start();
    }

    @After
    public void stop() {
        web.stop(0);
    }

    private static String envelope(String payload) {
        JsonObject envelope = new JsonObject();
        envelope.addProperty("channel", "api");
        envelope.addProperty("payload", payload);
        return envelope.toString();
    }

    private String origin() {
        return "http://127.0.0.1:" + web.getAddress().getPort();
    }

    private static JsonObject json(String text) {
        return JsonParser.parseString(text).getAsJsonObject();
    }

    private static JsonObject op(String name) {
        JsonObject request = new JsonObject();
        request.addProperty("op", name);
        return request;
    }

    // ------------------------------------------------------------------ the messages

    @Test
    public void theReadyTimeoutIsSixSeconds() {
        assertEquals(6000, PondPage.READY_TIMEOUT_MS);
    }

    @Test
    public void noPageIsSaidWithTheVersionAndTheUpdateHint() {
        String message = PondPage.silenceMessage("0.1.0", json("{\"page\":false,\"ops\":[\"info\"]}"), null,
            PondPage.READY_TIMEOUT_MS);
        assertTrue(message, message.contains("pond 0.1.0 is running but does not serve the editor page"));
        assertTrue(message, message.contains("frog tool install frogengine.pond"));
        assertTrue(message, message.contains("Retry"));
    }

    @Test
    public void aPondTooOldForTheFunctionViewIsSaid() {
        String message = PondPage.silenceMessage(null, json("{\"page\":true,\"ops\":[\"info\",\"file\"]}"), null,
            PondPage.READY_TIMEOUT_MS);
        assertTrue(message, message.startsWith("This pond serves the page but is too old for it"));
        assertTrue(message, message.contains("(scope)"));
    }

    @Test
    public void aPondThatDoesNotAnswerIsSaidWithWhy() {
        String message = PondPage.silenceMessage("0.0.9", null,
            new PondPage.AskFailure("http", "pond answered HTTP 404."), PondPage.READY_TIMEOUT_MS);
        assertTrue(message, message.contains("pond 0.0.9 does not answer the editor's requests (pond answered HTTP 404.)"));
        assertTrue(message, message.contains("frog tool install frogengine.pond"));
    }

    @Test
    public void aSilentPageSaysHowLongItWaited() {
        String message = PondPage.silenceMessage("0.2.0", json("{\"page\":true,\"ops\":[\"info\",\"scope\"]}"), null,
            PondPage.READY_TIMEOUT_MS);
        assertTrue(message, message.contains("pond 0.2.0 was reached, but its page said nothing in 6 s"));
        assertTrue(message, message.contains("frog tool install frogengine.pond"));
    }

    @Test
    public void theFirstQuestionOnlyBlamesAPondThatCannotServeTheFunctionView() {
        assertNotNull(PondPage.problemWith("0.1.0", json("{\"page\":false}")));
        assertNotNull(PondPage.problemWith("0.1.0", json("{\"page\":true,\"ops\":[\"info\",\"file\"]}")));
        assertNull(PondPage.problemWith("0.1.0", json("{\"page\":true,\"ops\":[\"info\",\"scope\"]}")));
        // An answer that says nothing about ops or page is not blamed: the page is given its six seconds.
        assertNull(PondPage.problemWith("0.1.0", json("{\"engine\":true}")));
        assertNull(PondPage.problemWith(null, json("{\"page\":\"no\"}")));
    }

    // ------------------------------------------------------------------ asking pond

    @Test
    public void askPostsTheRequestWithTheTokenToTheLoopbackApi() throws Exception {
        JsonObject info = PondPage.info(origin(), TOKEN);
        assertEquals("info", info.get("op").getAsString());
        assertTrue(info.get("page").getAsBoolean());
        assertEquals(1, seen.size());
        assertTrue(seen.get(0), seen.get(0).startsWith("POST /api/message token=" + TOKEN + " "));
        JsonObject body = json(seen.get(0).substring(seen.get(0).indexOf('{')));
        assertEquals("api", body.get("channel").getAsString());
        JsonObject payload = json(body.get("payload").getAsString());
        assertEquals(1, payload.get("id").getAsInt());
        assertEquals("info", payload.get("op").getAsString());
    }

    private static PondPage.AskFailure failureOf(java.util.concurrent.Callable<?> call) throws Exception {
        try {
            call.call();
        } catch (PondPage.AskFailure failure) {
            return failure;
        }
        fail("pond answered");
        return null;
    }

    @Test
    public void askSaysWhyPondDidNotAnswer() throws Exception {
        PondPage.AskFailure http = failureOf(() -> PondPage.ask(origin(), "wrong", op("info"), 3000));
        assertEquals("http", http.code);
        assertTrue(http.getMessage(), http.getMessage().contains("401"));
        PondPage.AskFailure error = failureOf(() -> PondPage.ask(origin(), TOKEN, op("boom"), 3000));
        assertEquals("answer", error.code);
        assertTrue(error.getMessage(), error.getMessage().contains("unknown op"));
        assertEquals("answer", failureOf(() -> PondPage.ask(origin(), TOKEN, op("garbage"), 3000)).code);
        assertEquals("timeout", failureOf(() -> PondPage.ask(origin(), TOKEN, op("slow"), 300)).code);
        String gone = origin();
        web.stop(0);
        assertEquals("unreachable", failureOf(() -> PondPage.ask(gone, TOKEN, op("info"), 1000)).code);
    }

    // ------------------------------------------------------------------ pond --version

    private static String java() {
        return Path.of(System.getProperty("java.home"), "bin",
            System.getProperty("os.name").toLowerCase().contains("win") ? "java.exe" : "java").toString();
    }

    @Test
    public void theVersionIsTheFirstLineOfVersion() {
        String version = PondPage.version(List.of(java()), 20_000);
        assertNotNull(version);
        assertTrue(version, version.contains(System.getProperty("java.specification.version")));
        assertEquals("pond 0.3.1", PondPage.firstLine("\n  \npond 0.3.1  \nmore\n"));
        assertNull(PondPage.firstLine(" \n\t\n"));
        assertEquals(200, PondPage.firstLine("x".repeat(500)).length());
    }

    @Test
    public void aPondThatSaysNothingHasNoVersion() throws IOException {
        assertNull(PondPage.version(List.of(Path.of(System.getProperty("java.io.tmpdir"), "no-such-pond").toString()),
            5000));
        assertNull(PondPage.version(List.of("C:\\x\\pond.cmd"), 5000));
        assertNull(PondPage.version(new ArrayList<>(), 5000));
    }

    // ------------------------------------------------------------------ the rules the editor keeps

    private static String editorSource() throws IOException {
        return Files.readString(PondFixtures.editors().resolve("JetBrains").resolve("src").resolve("main")
            .resolve("java").resolve("com").resolve("frogengine").resolve("froglet").resolve("pond")
            .resolve("PondGraphEditor.java"), StandardCharsets.UTF_8);
    }

    @Test
    public void pondIsAskedNothingBeforeTheTrustCheckAndTheServerHasStarted() throws IOException {
        String source = editorSource();
        int trust = source.indexOf("TrustedProjects.isProjectTrusted(project)");
        int acquire = source.indexOf(".acquire(root)");
        int info = source.indexOf("PondPage.info(");
        assertTrue(trust > 0 && acquire > trust);
        assertTrue("info is asked only after the server was acquired", info > acquire);
    }

    @Test
    public void theEditorStartsTheGraphOnTheFunctionViewUnlessAnotherWasChosen() throws IOException {
        String source = editorSource();
        assertTrue(source.matches("(?s).*getValue\\(VIEW_KEY,\\s+PondProtocol\\.DEFAULT_VIEW\\).*"));
        assertTrue(source.matches("(?s).*readyAlarm\\.cancelAllRequests\\(\\);\\s+send\\(PondProtocol\\.hello\\(\\)\\).*"));
    }
}
