package com.frogengine.froglet.pond;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;
import static org.junit.Assert.fail;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.concurrent.TimeUnit;
import org.junit.Assume;
import org.junit.Before;
import org.junit.Rule;
import org.junit.Test;
import org.junit.rules.TemporaryFolder;

/** Starting and stopping pond, against the VS Code tests' stand-in, which Node runs. */
public final class PondServerTest {

    @Rule
    public final TemporaryFolder temporary = new TemporaryFolder();

    private Path record;

    @Before
    public void needsNode() throws Exception {
        boolean node;
        try {
            Process probe = new ProcessBuilder("node", "--version").redirectErrorStream(true).start();
            node = probe.waitFor(20, TimeUnit.SECONDS) && probe.exitValue() == 0;
        } catch (IOException error) {
            node = false;
        }
        Assume.assumeTrue("Node.js runs the stand-in for pond", node);
        record = temporary.getRoot().toPath().resolve("record.txt");
    }

    private List<String> command(Path project) {
        List<String> command = new ArrayList<>(List.of("node", PondFixtures.fakePond().toString()));
        command.addAll(PondProjects.serveArguments(project));
        return command;
    }

    private Map<String, String> mode(String mode) {
        return Map.of("FAKE_POND_MODE", mode, "FAKE_POND_RECORD", record.toString());
    }

    private String recorded() throws IOException {
        return Files.exists(record) ? Files.readString(record, StandardCharsets.UTF_8) : "";
    }

    @Test
    public void aServerStartsWithTheAgreedArgumentsAndStopsAtEndOfInput() throws Exception {
        Path project = temporary.newFolder("game with spaces & more").toPath();
        List<String> lines = new ArrayList<>();
        PondServer server = PondServer.start(command(project), mode("serve"), 30_000, lines::add);
        try {
            assertTrue(server.isAlive());
            assertTrue(server.url.startsWith("http://127.0.0.1:" + server.port + "/"));
            assertEquals("http://127.0.0.1:" + server.port, server.origin());
            assertFalse(server.pageUrl().contains("#"));
            assertTrue(server.token.length() >= 22);
            assertTrue(recorded(), recorded().contains("\"--project\",\"" + project.toString().replace("\\", "\\\\")
                + "\""));
        } finally {
            server.stop(5000);
        }
        assertFalse(server.isAlive());
        assertTrue(recorded(), recorded().contains("STOPPED stdin closed"));
    }

    private PondServer.Failure failure(String mode, long timeoutMs) throws IOException {
        try {
            PondServer server = PondServer.start(command(temporary.newFolder().toPath()), mode(mode), timeoutMs,
                line -> {});
            server.stop(1000);
            fail("pond started in mode " + mode);
            return null;
        } catch (PondServer.Failure failure) {
            return failure;
        }
    }

    @Test
    public void pondsOwnErrorsComeBackWithTheirCodeAndCommand() throws IOException {
        PondServer.Failure failure = failure("error", 30_000);
        assertEquals("native-consent", failure.code);
        assertEquals("frog x pond view", failure.command);
    }

    @Test
    public void aLineThatIsNotTheProtocolIsRefused() throws IOException {
        assertEquals("bad-line", failure("garbage", 30_000).code);
    }

    @Test
    public void aPondThatExitsSaysSo() throws IOException {
        PondServer.Failure failure = failure("die", 30_000);
        assertEquals("exited", failure.code);
        assertTrue(failure.getMessage(), failure.getMessage().contains("something broke"));
    }

    @Test
    public void aSilentPondTimesOut() throws IOException {
        assertEquals("timeout", failure("silent", 1500).code);
    }

    @Test
    public void aPondWithNoApiIsSaidToBeTooOldRatherThanLeftBlank() throws Exception {
        PondServer server = PondServer.start(command(temporary.newFolder().toPath()), mode("serve"), 30_000, line -> {});
        try {
            // The stand-in serves a page but no /api/message, like a pond from before the editor page.
            try {
                PondPage.info(server.origin(), server.token);
                fail("the stand-in answered info");
            } catch (PondPage.AskFailure failure) {
                assertEquals("http", failure.code);
                String message = PondPage.silenceMessage("pond 0.0.9", null, failure, PondPage.READY_TIMEOUT_MS);
                assertTrue(message, message.contains("frog tool install frogengine.pond"));
            }
        } finally {
            server.stop(5000);
        }
    }

    @Test
    public void aBatchFileIsNeverStarted() {
        try {
            PondServer.start(List.of("C:\\tools\\pond.cmd", "view"), null, 1000, line -> {});
            fail("started a batch file");
        } catch (PondServer.Failure failure) {
            assertEquals("spawn", failure.code);
        }
    }
}
