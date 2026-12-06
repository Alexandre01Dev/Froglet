package com.frogengine.froglet.pond;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

import java.nio.charset.StandardCharsets;
import org.junit.Test;

public final class PondShellTest {

    private static final String NONCE = "AAAAAAAAAAAAAAAAAAAAAAAA";

    private static String shell() {
        return PondShell.html(NONCE, "http://127.0.0.1:61000", "http://127.0.0.1:61000/embed",
            "AbCdEfGhIjKlMnOpQrStUv", "window.cefQuery_1_1({request: '' + payload});", "#1e1f22");
    }

    @Test
    public void theShellFramesOnlyPondUnderAStrictPolicy() {
        String html = shell();
        assertTrue(html.contains("default-src 'none'; frame-src http://127.0.0.1:61000; script-src 'nonce-" + NONCE));
        assertTrue(html.contains("sandbox=\"allow-scripts allow-same-origin\""));
        assertTrue(html.contains("encodeURIComponent(window.location.origin)"));
        assertTrue(html.contains("\"#token=\" + \"AbCdEfGhIjKlMnOpQrStUv\""));
        // Only the page's own messages, through Froglet's post channel.
        assertTrue(html.contains("event.source !== frame.contentWindow || event.origin !== pageOrigin"));
        assertTrue(html.contains("data.froglet !== \"send\" || data.channel !== \"pond\""));
        assertTrue(html.contains("{ froglet: \"message\", channel: \"pond\", payload }, pageOrigin"));
        assertEquals("http://froglet-host.localhost", PondShell.ORIGIN);
    }

    @Test(expected = IllegalArgumentException.class)
    public void anotherOriginThanTheLoopbackIsRefused() {
        PondShell.html(NONCE, "http://example.com:61000", "http://example.com:61000/embed", "AbCdEfGhIjKlMnOpQrStUv",
            "", "#000000");
    }

    @Test(expected = IllegalArgumentException.class)
    public void aPageElsewhereThanPondsOriginIsRefused() {
        PondShell.html(NONCE, "http://127.0.0.1:61000", "http://127.0.0.1:61001/embed", "AbCdEfGhIjKlMnOpQrStUv",
            "", "#000000");
    }

    @Test
    public void aBackgroundThatIsNotAColourIsNotWrittenIntoTheStyle() {
        String html = PondShell.html(NONCE, "http://127.0.0.1:61000", "http://127.0.0.1:61000/embed",
            "AbCdEfGhIjKlMnOpQrStUv", "", "red;}</style><script>alert(1)</script>");
        assertFalse(html.contains("alert"));
    }

    @Test
    public void messagesToThePageCannotCloseTheScript() {
        String script = PondShell.toPageScript("{\"pond\":1,\"type\":\"view\",\"view\":\"</script><b>\"}\u2028");
        assertFalse(script.contains("</script>"));
        assertFalse(script.contains("\u2028"));
        assertTrue(script.startsWith("window.pondFromIde && window.pondFromIde(\""));
        assertTrue(new String(script.getBytes(StandardCharsets.UTF_8), StandardCharsets.UTF_8).endsWith(");"));
    }

    @Test
    public void thePluginRegistersTheSplitEditorAndTheAction() throws Exception {
        try (var stream = getClass().getResourceAsStream("/META-INF/plugin.xml")) {
            String xml = new String(stream.readAllBytes(), StandardCharsets.UTF_8);
            assertTrue(xml.contains("com.frogengine.froglet.pond.PondSplitEditorProvider"));
            assertTrue(xml.contains("id=\"Froglet.Pond.OpenGraphToTheSide\""));
            assertFalse(xml.contains("allow-native"));
        }
    }
}
