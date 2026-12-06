package com.frogengine.froglet.pond;

import com.google.gson.Gson;
import java.util.regex.Pattern;
import org.jetbrains.annotations.NotNull;

/**
 * The small page the IDE shows in JCEF around Tadpole's page (Editors/PondEmbed/protocol-v1/README.md, "Transport").
 * The IDE serves it itself at {@link #URL} through a JCEF request handler, so that it has an origin pond can check
 * ({@code loadHTML} would give {@code null}); nothing is asked of the network for that host. The shell holds the
 * page in a sandboxed iframe, passes it its origin in {@code ?host=} and the token in the fragment, keeps only the
 * messages the page itself sends through Froglet's {@code post} channel {@code pond}, and hands their payload to the
 * IDE through a {@code JBCefJSQuery}. The IDE answers through {@code window.pondFromIde(payload)}.
 *
 * <p>The VS Code extension's shell is {@code shellHtml} in {@code src/pond-preview.js}.
 */
public final class PondShell {

    /** The shell's origin, as pond's {@code ?host=} allow-list names it. */
    public static final String ORIGIN = "http://froglet-host.localhost";
    /** Where the shell is served. */
    public static final String URL = ORIGIN + "/shell.html";

    private static final Pattern NONCE = Pattern.compile("^[A-Za-z0-9+/=_-]{16,}$");
    private static final Pattern ORIGIN_PATTERN = Pattern.compile("^http://127\\.0\\.0\\.1:[0-9]{1,5}$");
    private static final Pattern COLOR = Pattern.compile("^#[0-9a-fA-F]{6}$");
    private static final Gson GSON = new Gson();

    private PondShell() {}

    /** A JavaScript literal for a string, safe inside a {@code <script>} element (Gson escapes {@code < > & = '}). */
    static @NotNull String literal(@NotNull String value) {
        return GSON.toJson(value);
    }

    /** The Content-Security-Policy, sent both as a header and in the page. */
    public static @NotNull String contentSecurityPolicy(@NotNull String nonce, @NotNull String pageOrigin) {
        return "default-src 'none'; frame-src " + pageOrigin + "; script-src 'nonce-" + nonce + "'; style-src 'nonce-"
            + nonce + "'; base-uri 'none'; form-action 'none'";
    }

    /**
     * The shell's HTML.
     *
     * @param nonce a fresh random nonce, base64
     * @param pageOrigin pond's origin, {@code http://127.0.0.1:<port>}
     * @param pageUrl pond's page without its fragment
     * @param token pond's token, which goes in the iframe URL's fragment, never to the server in a URL
     * @param toIde the {@code JBCefJSQuery} call with {@code payload} as its argument ({@code query.inject("payload")})
     * @param background the editor's background, {@code #rrggbb}, painted until the page draws
     */
    public static @NotNull String html(@NotNull String nonce, @NotNull String pageOrigin, @NotNull String pageUrl,
                                       @NotNull String token, @NotNull String toIde, @NotNull String background) {
        if (!NONCE.matcher(nonce).matches()) {
            throw new IllegalArgumentException("nonce");
        }
        if (!ORIGIN_PATTERN.matcher(pageOrigin).matches() || !pageUrl.startsWith(pageOrigin + "/")) {
            throw new IllegalArgumentException("pond's address");
        }
        String paint = COLOR.matcher(background).matches() ? background : "#000000";
        return "<!DOCTYPE html>\n"
            + "<html lang=\"en\">\n"
            + "<head>\n"
            + "<meta charset=\"utf-8\">\n"
            + "<meta http-equiv=\"Content-Security-Policy\" content=\"" + contentSecurityPolicy(nonce, pageOrigin)
            + "\">\n"
            + "<title>pond</title>\n"
            + "<style nonce=\"" + nonce + "\">\n"
            + "  html, body { margin: 0; padding: 0; width: 100%; height: 100%; overflow: hidden; background: "
            + paint + "; }\n"
            + "  iframe { border: 0; width: 100%; height: 100%; display: block; }\n"
            + "</style>\n"
            + "</head>\n"
            + "<body>\n"
            + "<iframe id=\"pond\" title=\"pond\" sandbox=\"allow-scripts allow-same-origin\"></iframe>\n"
            + "<script nonce=\"" + nonce + "\">\n"
            + "(() => {\n"
            + "  const pageOrigin = " + literal(pageOrigin) + ";\n"
            + "  const frame = document.getElementById(\"pond\");\n"
            + "  frame.src = " + literal(pageUrl) + " + \"?host=\" + encodeURIComponent(window.location.origin)"
            + " + \"#token=\" + " + literal(token) + ";\n"
            + "  const toIde = (payload) => { " + toIde + " };\n"
            + "  window.addEventListener(\"message\", (event) => {\n"
            + "    // From the page only: its own origin, its runtime's envelope, a string payload.\n"
            + "    const data = event.data;\n"
            + "    if (event.source !== frame.contentWindow || event.origin !== pageOrigin || !data\n"
            + "        || data.froglet !== \"send\" || data.channel !== \"pond\" || typeof data.payload !== \"string\") {\n"
            + "      return;\n"
            + "    }\n"
            + "    toIde(data.payload);\n"
            + "  });\n"
            + "  Object.defineProperty(window, \"pondFromIde\", { value: (payload) => {\n"
            + "    if (typeof payload === \"string\" && frame.contentWindow) {\n"
            + "      frame.contentWindow.postMessage({ froglet: \"message\", channel: \"pond\", payload }, pageOrigin);\n"
            + "    }\n"
            + "  } });\n"
            + "})();\n"
            + "</script>\n"
            + "</body>\n"
            + "</html>\n";
    }

    /** The JavaScript the IDE runs in the shell to hand the page a message. */
    public static @NotNull String toPageScript(@NotNull String payload) {
        return "window.pondFromIde && window.pondFromIde(" + literal(payload) + ");";
    }
}
