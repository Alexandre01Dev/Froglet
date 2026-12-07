package com.frogengine.froglet.pond;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;
import static org.junit.Assert.fail;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import org.junit.Test;

/** Every case of Editors/PondEmbed/protocol-v1, as the VS Code extension's test/pond-protocol.test.js runs them. */
public final class PondProtocolTest {

    // Nulls kept: a case such as "column": null must reach the checker as written.
    private static final Gson GSON = new GsonBuilder().serializeNulls().create();

    private static JsonObject fixture(String name) throws IOException {
        return JsonParser.parseString(
            Files.readString(PondFixtures.protocol().resolve(name), StandardCharsets.UTF_8)).getAsJsonObject();
    }

    /** The payload a case stands for: its raw text ('@<n>' is n spaces), or its message as JSON. */
    private static String payload(JsonObject testCase) {
        if (testCase.has("raw")) {
            String raw = testCase.get("raw").getAsString();
            return raw.startsWith("@") ? " ".repeat(Integer.parseInt(raw.substring(1))) : raw;
        }
        return GSON.toJson(testCase.get("message"));
    }

    private static String expected(JsonObject testCase) {
        return testCase.has("valid") && testCase.get("valid").getAsBoolean() ? null : testCase.get("reason").getAsString();
    }

    private static void runMessages(String file, PondProtocol.Direction direction) throws IOException {
        JsonObject fixture = fixture(file);
        assertEquals(1, fixture.get("protocol").getAsInt());
        List<String> failures = new ArrayList<>();
        int count = 0;
        for (JsonElement element : fixture.getAsJsonArray("cases")) {
            JsonObject testCase = element.getAsJsonObject();
            String name = testCase.get("name").getAsString();
            String reason = expected(testCase);
            PondProtocol.Checked checked = PondProtocol.check(direction, payload(testCase));
            String got = checked.ok() ? null : checked.reason();
            if (reason == null ? !checked.ok() : !reason.equals(got)) {
                failures.add(name + ": expected " + (reason == null ? "valid" : reason) + ", got "
                    + (got == null ? "valid" : got));
            }
            // A message given already parsed is checked the same way.
            if (testCase.has("message")) {
                PondProtocol.Checked parsed = PondProtocol.check(direction, testCase.get("message"));
                String gotParsed = parsed.ok() ? null : parsed.reason();
                if (reason == null ? !parsed.ok() : !reason.equals(gotParsed)) {
                    failures.add(name + " (parsed): expected " + (reason == null ? "valid" : reason) + ", got "
                        + (gotParsed == null ? "valid" : gotParsed));
                }
            }
            count++;
        }
        assertTrue(file + " has cases", count > 10);
        if (!failures.isEmpty()) {
            fail(String.join("\n", failures));
        }
    }

    @Test
    public void pageToHostCases() throws IOException {
        runMessages("page-to-host.json", PondProtocol.Direction.PAGE_TO_HOST);
    }

    @Test
    public void hostToPageCases() throws IOException {
        runMessages("host-to-page.json", PondProtocol.Direction.HOST_TO_PAGE);
    }

    @Test
    public void serveLineCases() throws IOException {
        JsonObject fixture = fixture("serve.json");
        List<String> failures = new ArrayList<>();
        for (JsonElement element : fixture.getAsJsonArray("cases")) {
            JsonObject testCase = element.getAsJsonObject();
            String reason = expected(testCase);
            PondProtocol.ServeLine line = PondProtocol.checkServeLine(payload(testCase));
            if (reason == null) {
                if (!line.ok() || !testCase.get("kind").getAsString().equals(line.kind())) {
                    failures.add(testCase.get("name").getAsString() + ": expected a valid "
                        + testCase.get("kind").getAsString() + ", got " + line.reason());
                }
            } else if (!reason.equals(line.reason())) {
                failures.add(testCase.get("name").getAsString() + ": expected " + reason + ", got "
                    + (line.ok() ? "valid" : line.reason()));
            }
        }
        if (!failures.isEmpty()) {
            fail(String.join("\n", failures));
        }
    }

    @Test
    public void aServerLineGivesItsFields() {
        PondProtocol.ServeLine line = PondProtocol.checkServeLine(
            "{\"pond\":1,\"url\":\"http://127.0.0.1:52811/embed#token=3q2-7wAAAAAAAAAAAAAAAA\",\"port\":52811,"
                + "\"token\":\"3q2-7wAAAAAAAAAAAAAAAA\",\"project\":\"/home/me/game\"}");
        assertTrue(line.ok());
        assertEquals(52811, line.port());
        assertEquals("3q2-7wAAAAAAAAAAAAAAAA", line.token());
        assertEquals("/home/me/game", line.project());
        PondProtocol.ServeLine error = PondProtocol.checkServeLine(
            "{\"pond\":1,\"error\":\"native-consent\",\"message\":\"m\",\"command\":\"frog x pond view\"}");
        assertEquals("native-consent", error.error());
        assertEquals("frog x pond view", error.command());
    }

    private static void assertSendable(String message) {
        PondProtocol.Checked checked = PondProtocol.check(PondProtocol.Direction.HOST_TO_PAGE, message);
        assertTrue(message + ": " + checked.reason(), checked.ok());
    }

    @Test
    public void everyMessageThePluginBuildsPasses() {
        assertSendable(PondProtocol.hello());
        assertEquals("jetbrains", JsonParser.parseString(PondProtocol.hello()).getAsJsonObject().get("host")
            .getAsString());
        assertSendable(PondProtocol.view("map"));
        Map<String, String> colors = Map.of("background", "#1e1f22", "foreground", "#bcbec4", "accent", "#3574f0",
            "border", "#393b40", "muted", "#6f737a");
        assertSendable(PondProtocol.theme("dark", colors, "Inter", 13));
        assertSendable(PondProtocol.follow("shop/price.flet", 12, 4));
        assertSendable(PondProtocol.follow(null, 0, -5));
    }

    @Test
    public void builtMessagesKeepToTheRules() {
        // A view that breaks the rules falls back to the default one.
        assertEquals("function", JsonParser.parseString(PondProtocol.view("project map")).getAsJsonObject().get("view")
            .getAsString());
        assertEquals("function", JsonParser.parseString(PondProtocol.view(null)).getAsJsonObject().get("view")
            .getAsString());
        assertEquals("file", JsonParser.parseString(PondProtocol.view("file")).getAsJsonObject().get("view")
            .getAsString());
        // A font that could break out of the page's CSS is left out; a size out of range too.
        Map<String, String> colors = Map.of("background", "#000", "foreground", "#fff", "accent", "#00f",
            "border", "#ccc", "muted", "#888");
        JsonObject theme = JsonParser.parseString(PondProtocol.theme("light", colors, "x;}body{display:none", 200))
            .getAsJsonObject();
        assertFalse(theme.has("font"));
        assertFalse(theme.has("fontSize"));
        // A whole font size is sent as a whole number.
        assertEquals("13", JsonParser.parseString(PondProtocol.theme("light", colors, null, 13)).getAsJsonObject()
            .get("fontSize").toString());
        // A file outside the project is left out; lines and columns are clamped.
        JsonObject follow = JsonParser.parseString(PondProtocol.follow("../x.flet", 0, 200_000)).getAsJsonObject();
        assertFalse(follow.has("file"));
        assertEquals(1, follow.get("line").getAsInt());
        assertEquals(100_000, follow.get("column").getAsInt());
    }

    @Test
    public void theFunctionViewIsTheDefaultOneAndThePageMayOfferItFirst() {
        assertEquals("function", PondProtocol.DEFAULT_VIEW);
        assertEquals(List.of("function", "file", "module", "map", "symbol"), PondProtocol.VIEWS);
        assertEquals("function", JsonParser.parseString(PondProtocol.view("function")).getAsJsonObject().get("view")
            .getAsString());
        String ready = "{\"pond\":1,\"type\":\"ready\",\"protocol\":1,\"views\":[\"function\",\"file\",\"module\","
            + "\"map\",\"symbol\"]}";
        assertTrue(PondProtocol.check(PondProtocol.Direction.PAGE_TO_HOST, ready).ok());
        // Every view the plugin knows is a name the protocol takes, in both directions.
        for (String view : PondProtocol.VIEWS) {
            assertTrue(view, PondProtocol.check(PondProtocol.Direction.HOST_TO_PAGE,
                "{\"pond\":1,\"type\":\"view\",\"view\":\"" + view + "\"}").ok());
            assertTrue(view, PondProtocol.check(PondProtocol.Direction.PAGE_TO_HOST,
                "{\"pond\":1,\"type\":\"viewChanged\",\"view\":\"" + view + "\"}").ok());
        }
    }

    @Test
    public void theSharedCasesNameTheFunctionView() throws IOException {
        String cases = Files.readString(PondFixtures.protocol().resolve("host-to-page.json"), StandardCharsets.UTF_8)
            + Files.readString(PondFixtures.protocol().resolve("page-to-host.json"), StandardCharsets.UTF_8);
        assertTrue(cases.contains("\"view\": \"function\""));
        assertTrue(cases.contains("\"function\", \"file\", \"module\", \"map\", \"symbol\""));
    }

    @Test(expected = IllegalStateException.class)
    public void aThemeMissingAColourIsNeverSent() {
        PondProtocol.theme("dark", Map.of("background", "#000"), null, 13);
    }

    @Test
    public void wholeNumbersAreJsonNumbersWithoutAFraction() {
        assertTrue(PondProtocol.wholeNumber(JsonParser.parseString("1.0"), 1, 1));
        assertTrue(PondProtocol.wholeNumber(JsonParser.parseString("1e1"), 10, 10));
        assertTrue(PondProtocol.wholeNumber(JsonParser.parseString("-0"), 0, 0));
        assertFalse(PondProtocol.wholeNumber(JsonParser.parseString("2.5"), 1, 10));
        assertFalse(PondProtocol.wholeNumber(JsonParser.parseString("\"1\""), 1, 1));
        assertFalse(PondProtocol.wholeNumber(null, 1, 1));
    }

    @Test
    public void strictJsonOnly() {
        assertEquals("not-json", PondProtocol.check(PondProtocol.Direction.PAGE_TO_HOST,
            "{\"pond\":1,\"type\":\"viewChanged\",\"view\":\"map\"} trailing").reason());
        assertEquals("not-json", PondProtocol.check(PondProtocol.Direction.PAGE_TO_HOST,
            "{\"pond\":1,\"type\":\"viewChanged\",\"view\":NaN}").reason());
        assertEquals("not-json", PondProtocol.check(PondProtocol.Direction.PAGE_TO_HOST,
            "{'pond':1}").reason());
        assertNull(PondProtocol.check(PondProtocol.Direction.PAGE_TO_HOST,
            " {\"pond\":1,\"type\":\"viewChanged\",\"view\":\"map\"}\n").reason());
        assertNotNull(PondProtocol.check(PondProtocol.Direction.PAGE_TO_HOST, "{\"pond\":1,\"type\":\"open\"}"));
    }
}
