package com.frogengine.froglet.pond;

import com.google.gson.Gson;
import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonPrimitive;
import com.google.gson.Strictness;
import com.google.gson.stream.JsonReader;
import com.google.gson.stream.JsonToken;
import java.io.IOException;
import java.io.StringReader;
import java.math.BigDecimal;
import java.util.List;
import java.util.Map;
import java.util.regex.Pattern;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

/**
 * The pond embed protocol, version 1: what the IDE and Tadpole's page say to each other, and the line
 * {@code pond view --serve --json} prints. The rules and the cases are {@code Editors/PondEmbed/protocol-v1}, shared
 * with the VS Code extension ({@code src/pond-protocol.js}), pond and Tadpole; {@code PondProtocolTest} runs every
 * case here, and a message is accepted or refused for the same reason on every side.
 *
 * <p>Everything that comes from the page is checked here before the IDE acts on it.
 */
public final class PondProtocol {

    public static final int PROTOCOL = 1;
    public static final int MAX_MESSAGE = 16384;
    public static final int MAX_SERVE_LINE = 65536;
    /**
     * The views Tadpole offers, and the default one: the function under the cursor (that function, who calls it and
     * what it calls; its inside when the cursor is in its body). {@code symbol} is kept for a project that remembers it.
     */
    public static final List<String> VIEWS = List.of("function", "file", "module", "map", "symbol");
    public static final String DEFAULT_VIEW = "function";

    private static final long MAX_LINE = 10_000_000L;
    private static final long MAX_COLUMN = 100_000L;
    /** JavaScript's Number.MAX_SAFE_INTEGER: the bound the VS Code side has. */
    private static final long MAX_SAFE_INTEGER = 9_007_199_254_740_991L;
    private static final Pattern DRIVE = Pattern.compile("^[A-Za-z]:[\\\\/]");
    private static final Pattern VIEW = Pattern.compile("^[a-z][A-Za-z0-9-]{0,31}$");
    private static final Pattern COLOR = Pattern.compile(
        "^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$");
    private static final Pattern TOKEN = Pattern.compile("^[A-Za-z0-9_-]{22,}$");
    private static final Pattern ERROR_CODE = Pattern.compile("^[a-z][a-z0-9-]{0,63}$");
    private static final Pattern BAD_FONT = Pattern.compile("[\\u0000-\\u001f\\u007f;{}<>\\\\]");
    private static final List<String> THEME_KINDS = List.of("dark", "light", "hc-dark", "hc-light");
    private static final List<String> HOSTS = List.of("vscode", "jetbrains");
    private static final List<String> COLOR_NAMES = List.of("background", "foreground", "accent", "border", "muted");
    private static final Gson GSON = new Gson();

    public enum Direction { PAGE_TO_HOST, HOST_TO_PAGE }

    /** A message or serve line that passed, or the reason it did not. */
    public record Checked(boolean ok, @Nullable String reason, @Nullable JsonObject message) {
        static Checked refused(String reason) {
            return new Checked(false, reason, null);
        }
    }

    /** What {@code pond view --serve --json} said: a server, or an error. */
    public record ServeLine(boolean ok, @Nullable String reason, @Nullable String kind, @Nullable String url,
                            int port, @Nullable String token, @Nullable String project, @Nullable String error,
                            @Nullable String message, @Nullable String command) {
        static ServeLine refused(String reason) {
            return new ServeLine(false, reason, null, null, 0, null, null, null, null, null);
        }
    }

    private static final class Refused extends Exception {
        final String reason;

        Refused(String reason) {
            super(reason, null, false, false);
            this.reason = reason;
        }
    }

    private PondProtocol() {}

    // ------------------------------------------------------------------ parsing

    /** Strict JSON, as JavaScript's JSON.parse reads it: one value, nothing after it. */
    static JsonElement parse(String text) throws Refused {
        try (JsonReader reader = new JsonReader(new StringReader(text))) {
            reader.setStrictness(Strictness.STRICT);
            JsonElement value = GSON.getAdapter(JsonElement.class).read(reader);
            if (reader.peek() != JsonToken.END_DOCUMENT) {
                throw new Refused("not-json");
            }
            return value;
        } catch (IOException | RuntimeException error) {
            throw new Refused("not-json");
        }
    }

    private static @Nullable BigDecimal number(@Nullable JsonElement value) {
        if (value instanceof JsonPrimitive primitive && primitive.isNumber()) {
            try {
                return primitive.getAsBigDecimal();
            } catch (NumberFormatException error) {
                return null;
            }
        }
        return null;
    }

    /** A JSON number with no fractional part (1.0 is 1), within bounds. */
    static boolean wholeNumber(@Nullable JsonElement value, long min, long max) {
        BigDecimal number = number(value);
        if (number == null) {
            return false;
        }
        if (number.signum() != 0 && number.stripTrailingZeros().scale() > 0) {
            return false;
        }
        return number.compareTo(BigDecimal.valueOf(min)) >= 0 && number.compareTo(BigDecimal.valueOf(max)) <= 0;
    }

    private static @Nullable String text(@Nullable JsonElement value) {
        return value instanceof JsonPrimitive primitive && primitive.isString() ? primitive.getAsString() : null;
    }

    // ------------------------------------------------------------------ rules

    /**
     * Whether a project-relative path keeps to the rules: 1 to 1024 characters, {@code /} between folders, no control
     * character, backslash or colon (which also rules out drive letters, URLs and Windows streams), not absolute, and
     * no empty, {@code .} or {@code ..} segment.
     */
    public static boolean isProjectPath(@Nullable String file) {
        if (file == null || file.isEmpty() || file.length() > 1024) {
            return false;
        }
        for (int index = 0; index < file.length(); index++) {
            char c = file.charAt(index);
            if (c < 0x20 || c == 0x7f || c == '\\' || c == ':') {
                return false;
            }
        }
        for (String segment : file.split("/", -1)) {
            if (segment.isEmpty() || segment.equals(".") || segment.equals("..")) {
                return false;
            }
        }
        return true;
    }

    private static boolean isFont(@Nullable String font) {
        return font != null && !font.isEmpty() && font.length() <= 200 && !BAD_FONT.matcher(font).find();
    }

    private static void checkPath(JsonObject message, String field) throws Refused {
        String value = text(message.get(field));
        if (value == null) {
            throw new Refused("bad-field:" + field);
        }
        if (!isProjectPath(value)) {
            throw new Refused("bad-path");
        }
    }

    private static void checkWhole(JsonObject message, String field, long min, long max, boolean optional)
        throws Refused {
        if (optional && !message.has(field)) {
            return;
        }
        if (!wholeNumber(message.get(field), min, max)) {
            throw new Refused("bad-field:" + field);
        }
    }

    private static void checkView(JsonObject message) throws Refused {
        String view = text(message.get("view"));
        if (view == null || !VIEW.matcher(view).matches()) {
            throw new Refused("bad-field:view");
        }
    }

    private static void pageToHost(String type, JsonObject message) throws Refused {
        switch (type) {
            case "ready" -> {
                if (!wholeNumber(message.get("protocol"), 1, MAX_SAFE_INTEGER)) {
                    throw new Refused("bad-field:protocol");
                }
                if (!wholeNumber(message.get("protocol"), PROTOCOL, PROTOCOL)) {
                    throw new Refused("unsupported-protocol");
                }
                if (!(message.get("views") instanceof JsonArray views) || views.isEmpty() || views.size() > 16) {
                    throw new Refused("bad-field:views");
                }
                for (JsonElement view : views) {
                    String name = text(view);
                    if (name == null || !VIEW.matcher(name).matches()) {
                        throw new Refused("bad-field:views");
                    }
                }
            }
            case "open" -> {
                checkPath(message, "file");
                checkWhole(message, "line", 1, MAX_LINE, false);
                checkWhole(message, "column", 1, MAX_COLUMN, true);
            }
            case "viewChanged" -> checkView(message);
            default -> throw new Refused("unknown-type");
        }
    }

    private static void hostToPage(String type, JsonObject message) throws Refused {
        switch (type) {
            case "hello" -> {
                if (!wholeNumber(message.get("protocol"), PROTOCOL, PROTOCOL)) {
                    throw new Refused("bad-field:protocol");
                }
                if (!HOSTS.contains(text(message.get("host")))) {
                    throw new Refused("bad-field:host");
                }
            }
            case "view" -> checkView(message);
            case "theme" -> {
                if (!THEME_KINDS.contains(text(message.get("kind")))) {
                    throw new Refused("bad-field:kind");
                }
                if (!(message.get("colors") instanceof JsonObject colors)) {
                    throw new Refused("bad-field:colors");
                }
                for (String name : COLOR_NAMES) {
                    String color = text(colors.get(name));
                    if (color == null || !COLOR.matcher(color).matches()) {
                        throw new Refused("bad-field:colors");
                    }
                }
                if (message.has("font") && !isFont(text(message.get("font")))) {
                    throw new Refused("bad-field:font");
                }
                if (message.has("fontSize")) {
                    BigDecimal size = number(message.get("fontSize"));
                    if (size == null || size.compareTo(BigDecimal.valueOf(6)) < 0
                        || size.compareTo(BigDecimal.valueOf(72)) > 0) {
                        throw new Refused("bad-field:fontSize");
                    }
                }
            }
            case "follow" -> {
                if (message.has("file")) {
                    checkPath(message, "file");
                }
                checkWhole(message, "line", 1, MAX_LINE, false);
                checkWhole(message, "column", 1, MAX_COLUMN, false);
            }
            default -> throw new Refused("unknown-type");
        }
    }

    // ------------------------------------------------------------------ checking

    /** Checks a message given as the text it travels as (the {@code payload} string). */
    public static @NotNull Checked check(@NotNull Direction direction, @NotNull String payload) {
        if (payload.length() > MAX_MESSAGE) {
            return Checked.refused("too-large");
        }
        try {
            return check(direction, parse(payload));
        } catch (Refused refused) {
            return Checked.refused(refused.reason);
        }
    }

    /** Checks a message already parsed. */
    public static @NotNull Checked check(@NotNull Direction direction, @Nullable JsonElement value) {
        try {
            if (!(value instanceof JsonObject message)) {
                throw new Refused("not-an-object");
            }
            if (!wholeNumber(message.get("pond"), 1, 1) || text(message.get("type")) == null) {
                throw new Refused("bad-envelope");
            }
            String type = text(message.get("type"));
            if (direction == Direction.PAGE_TO_HOST) {
                pageToHost(type, message);
            } else {
                hostToPage(type, message);
            }
            return new Checked(true, null, message);
        } catch (Refused refused) {
            return Checked.refused(refused.reason);
        }
    }

    /** Checks the first line {@code pond view --serve --json} prints. */
    public static @NotNull ServeLine checkServeLine(@NotNull String line) {
        if (line.length() > MAX_SERVE_LINE) {
            return ServeLine.refused("too-large");
        }
        try {
            if (!(parse(line) instanceof JsonObject object)) {
                return ServeLine.refused("not-an-object");
            }
            if (!wholeNumber(object.get("pond"), 1, 1)) {
                return ServeLine.refused("bad-envelope");
            }
            if (object.has("error")) {
                String error = text(object.get("error"));
                if (error == null || !ERROR_CODE.matcher(error).matches()) {
                    return ServeLine.refused("bad-field:error");
                }
                String message = text(object.get("message"));
                if (message == null || message.isEmpty() || message.length() > 4096) {
                    return ServeLine.refused("bad-field:message");
                }
                String command = null;
                if (object.has("command")) {
                    command = text(object.get("command"));
                    if (command == null || command.length() > 4096) {
                        return ServeLine.refused("bad-field:command");
                    }
                }
                return new ServeLine(true, null, "error", null, 0, null, null, error, message, command);
            }
            if (!wholeNumber(object.get("port"), 1, 65535)) {
                return ServeLine.refused("bad-field:port");
            }
            int port = object.get("port").getAsBigDecimal().intValueExact();
            String url = text(object.get("url"));
            if (url == null || !url.startsWith("http://127.0.0.1:" + port + "/")) {
                return ServeLine.refused("bad-field:url");
            }
            String token = text(object.get("token"));
            if (token == null || !TOKEN.matcher(token).matches()) {
                return ServeLine.refused("bad-field:token");
            }
            String project = text(object.get("project"));
            if (project == null || !(project.startsWith("/") || DRIVE.matcher(project).find()
                || project.startsWith("\\\\"))) {
                return ServeLine.refused("bad-field:project");
            }
            return new ServeLine(true, null, "server", url, port, token, project, null, null, null);
        } catch (Refused refused) {
            return ServeLine.refused(refused.reason);
        }
    }

    // ------------------------------------------------------------------ building

    private static String built(JsonObject message) {
        Checked checked = check(Direction.HOST_TO_PAGE, message);
        if (!checked.ok()) {
            throw new IllegalStateException(
                "pond: the IDE built a message the protocol refuses (" + checked.reason() + ")");
        }
        return GSON.toJson(message);
    }

    private static JsonObject envelope(String type) {
        JsonObject message = new JsonObject();
        message.addProperty("pond", 1);
        message.addProperty("type", type);
        return message;
    }

    public static @NotNull String hello() {
        JsonObject message = envelope("hello");
        message.addProperty("protocol", PROTOCOL);
        message.addProperty("host", "jetbrains");
        return built(message);
    }

    public static @NotNull String view(@Nullable String view) {
        JsonObject message = envelope("view");
        message.addProperty("view", view != null && VIEW.matcher(view).matches() ? view : DEFAULT_VIEW);
        return built(message);
    }

    /** The theme; a font that could break out of the page's CSS is left out, not sent. */
    public static @NotNull String theme(@NotNull String kind, @NotNull Map<String, String> colors,
                                        @Nullable String font, double fontSize) {
        JsonObject message = envelope("theme");
        message.addProperty("kind", kind);
        JsonObject palette = new JsonObject();
        for (String name : COLOR_NAMES) {
            palette.addProperty(name, colors.get(name));
        }
        message.add("colors", palette);
        if (isFont(font)) {
            message.addProperty("font", font);
        }
        if (fontSize >= 6 && fontSize <= 72) {
            message.addProperty("fontSize", fontSize == Math.rint(fontSize) ? (Number) (int) fontSize : fontSize);
        }
        return built(message);
    }

    /** The file and cursor; {@code file} null or breaking the path rules when the file is outside the project. */
    public static @NotNull String follow(@Nullable String file, int line, int column) {
        JsonObject message = envelope("follow");
        if (isProjectPath(file)) {
            message.addProperty("file", file);
        }
        message.addProperty("line", (int) Math.min(Math.max(1, line), MAX_LINE));
        message.addProperty("column", (int) Math.min(Math.max(1, column), MAX_COLUMN));
        return built(message);
    }
}
