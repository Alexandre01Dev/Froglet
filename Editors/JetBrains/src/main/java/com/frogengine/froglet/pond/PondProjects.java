package com.frogengine.froglet.pond;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.InvalidPathException;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.Collection;
import java.util.List;
import java.util.Locale;
import java.util.regex.Pattern;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

/**
 * Projects, paths and finding pond, without the IDE's classes, so that it is testable; the VS Code extension's
 * {@code src/pond-server.js} does the same.
 *
 * <p>pond (the frogpkg tool frogengine.pond) understands a project's structure; {@code pond view --serve} serves
 * Tadpole, its graph, on 127.0.0.1 for the IDE to show beside the code. Starting it compiles the project, and
 * {@code frog x pond} runs the version the project's lock pins, native code included: nothing starts in a project the
 * IDE does not trust, whichever pond was found.
 */
public final class PondProjects {

    /** The files that make a folder a Froglet project. */
    public static final List<String> PROJECT_FILES = List.of("project.pad", "froglet.fletproj");
    /** The tool's package name. */
    public static final String POND_PACKAGE = "frogengine.pond";
    /** The system property that names pond's executable, like {@code froglet.lsp.path} for the language server. */
    public static final String PATH_PROPERTY = "froglet.pond.path";

    private static final Pattern LINE_COMMENT = Pattern.compile("//[^\\n]*");
    private static final Pattern TOOLS_BLOCK = Pattern.compile("\\btools\\s*\\{[^}]*\\bfrogengine\\.pond\\b");
    private static final Pattern TOOL_LINE = Pattern.compile("(?m)^\\s*tool\\s+frogengine\\.pond\\b");

    private PondProjects() {}

    /** How pond is started: a program and the words before {@code view --serve …} ({@code x pond} for frog). */
    public record Launch(@NotNull String command, @NotNull List<String> args, @NotNull String origin) {}

    /** What was found: a launch, or why not, for the message the IDE shows. */
    public record Resolved(@Nullable Launch launch, boolean declared, @Nullable String frog) {
        public boolean found() {
            return launch != null;
        }
    }

    static boolean isInside(@NotNull Path parent, @NotNull Path child) {
        Path normalParent = parent.toAbsolutePath().normalize();
        Path normalChild = child.toAbsolutePath().normalize();
        return normalChild.startsWith(normalParent);
    }

    /**
     * The project a file belongs to: the nearest folder at or above it holding a project.pad (or froglet.fletproj),
     * without leaving the content root it is in; else that content root. Null for a file outside every content root.
     */
    public static @Nullable Path findProjectRoot(@NotNull Path file, @NotNull Collection<Path> contentRoots) {
        Path folder = null;
        for (Path root : contentRoots) {
            if (isInside(root, file) && (folder == null || root.getNameCount() > folder.getNameCount())) {
                folder = root.toAbsolutePath().normalize();
            }
        }
        if (folder == null) {
            return null;
        }
        Path directory = file.toAbsolutePath().normalize().getParent();
        while (directory != null && isInside(folder, directory)) {
            for (String name : PROJECT_FILES) {
                if (Files.isRegularFile(directory.resolve(name))) {
                    return directory;
                }
            }
            if (directory.equals(folder)) {
                break;
            }
            directory = directory.getParent();
        }
        return folder;
    }

    /**
     * Whether the project declares pond as a tool, so that {@code frog x pond} runs it: {@code tools { frogengine.pond
     * = … }} or {@code tool frogengine.pond …} in project.pad, or a {@code "tools"} entry in frog.lock.
     */
    public static boolean declaresPond(@NotNull Path projectRoot) {
        try {
            String pad = LINE_COMMENT.matcher(
                Files.readString(projectRoot.resolve("project.pad"), StandardCharsets.UTF_8)).replaceAll("");
            if (TOOLS_BLOCK.matcher(pad).find() || TOOL_LINE.matcher(pad).find()) {
                return true;
            }
        } catch (IOException | RuntimeException error) {
            // No project.pad: perhaps a lock alone.
        }
        try {
            JsonElement lock = JsonParser.parseString(
                Files.readString(projectRoot.resolve("frog.lock"), StandardCharsets.UTF_8));
            if (!(lock instanceof JsonObject object)) {
                return false;
            }
            JsonElement tools = object.get("tools");
            if (tools instanceof JsonObject toolMap) {
                return toolMap.has(POND_PACKAGE);
            }
            if (tools instanceof JsonArray toolList) {
                for (JsonElement tool : toolList) {
                    if (tool instanceof JsonObject entry
                        && (POND_PACKAGE.equals(string(entry, "name")) || POND_PACKAGE.equals(string(entry, "id")))) {
                        return true;
                    }
                }
            }
            return false;
        } catch (IOException | RuntimeException error) {
            return false;
        }
    }

    private static @Nullable String string(JsonObject object, String key) {
        JsonElement value = object.get(key);
        return value != null && value.isJsonPrimitive() && value.getAsJsonPrimitive().isString()
            ? value.getAsString() : null;
    }

    /**
     * A program on a PATH: absolute folders only (an empty entry or {@code .} would be the current folder, perhaps the
     * project), with Windows' executable suffixes there. Batch files are not candidates: they would need cmd.exe.
     */
    public static @Nullable String findOnPath(@NotNull String name, @Nullable String pathVariable, boolean windows) {
        if (pathVariable == null || pathVariable.isEmpty()) {
            return null;
        }
        List<String> suffixes = windows ? List.of(".exe", ".com") : List.of("");
        for (String entry : pathVariable.split(windows ? ";" : ":")) {
            String directory = entry.strip();
            if (windows && directory.length() > 1 && directory.startsWith("\"") && directory.endsWith("\"")) {
                directory = directory.substring(1, directory.length() - 1);
            }
            Path folder;
            try {
                folder = Path.of(directory);
            } catch (InvalidPathException error) {
                continue;
            }
            if (directory.isEmpty() || directory.equals(".") || !folder.isAbsolute()) {
                continue;
            }
            for (String suffix : suffixes) {
                Path candidate = folder.resolve(name + suffix);
                if (Files.isRegularFile(candidate) && (windows || Files.isExecutable(candidate))) {
                    return candidate.toString();
                }
            }
        }
        return null;
    }

    /**
     * Finds pond: the system property {@code froglet.pond.path} (the user's, never the project's), {@code pond} on the
     * PATH, then {@code frog x pond} when the project declares the tool. The caller starts nothing unless the project
     * is trusted.
     */
    public static @NotNull Resolved resolvePond(@NotNull Path projectRoot, @Nullable String configured,
                                                @Nullable String pathVariable, boolean windows) {
        if (configured != null && !configured.isBlank()) {
            return new Resolved(new Launch(configured.strip(), List.of(), "system property " + PATH_PROPERTY),
                false, null);
        }
        String onPath = findOnPath("pond", pathVariable, windows);
        if (onPath != null) {
            return new Resolved(new Launch(onPath, List.of(), "PATH"), false, null);
        }
        boolean declared = declaresPond(projectRoot);
        String frog = findOnPath("frog", pathVariable, windows);
        if (declared && frog != null) {
            return new Resolved(new Launch(frog, List.of("x", "pond"), "project's tools (frog x pond)"), true, frog);
        }
        return new Resolved(null, declared, frog);
    }

    /** The arguments that start a server for a project, after the launch's own. */
    public static @NotNull List<String> serveArguments(@NotNull Path projectRoot) {
        return List.of("view", "--serve", "--json", "--project", projectRoot.toString());
    }

    /** The whole command line. */
    public static @NotNull List<String> serveCommand(@NotNull Launch launch, @NotNull Path projectRoot) {
        List<String> command = new ArrayList<>();
        command.add(launch.command());
        command.addAll(launch.args());
        command.addAll(serveArguments(projectRoot));
        return command;
    }

    /** Whether a program is a batch file, which would need cmd.exe and is refused. */
    public static boolean isBatchFile(@NotNull String command) {
        String lower = command.toLowerCase(Locale.ROOT);
        return lower.endsWith(".cmd") || lower.endsWith(".bat");
    }

    /** The project-relative {@code /} path of a file, or null when it is outside the project. */
    public static @Nullable String projectPath(@NotNull Path projectRoot, @NotNull Path file) {
        Path root = projectRoot.toAbsolutePath().normalize();
        Path normal = file.toAbsolutePath().normalize();
        if (!normal.startsWith(root) || normal.equals(root)) {
            return null;
        }
        List<String> segments = new ArrayList<>();
        for (Path segment : root.relativize(normal)) {
            segments.add(segment.toString());
        }
        String relative = String.join("/", segments);
        return PondProtocol.isProjectPath(relative) ? relative : null;
    }

    /**
     * Where an {@code open} from the page may go: the file, once links are resolved, must exist and be inside the
     * project root and inside one of the content roots. Null otherwise.
     */
    public static @Nullable Path openTarget(@NotNull Path projectRoot, @NotNull String file,
                                            @NotNull Collection<Path> contentRoots) {
        if (!PondProtocol.isProjectPath(file)) {
            return null;
        }
        Path real;
        Path realRoot;
        try {
            realRoot = projectRoot.toRealPath();
            Path target = projectRoot;
            for (String segment : file.split("/")) {
                target = target.resolve(segment);
            }
            real = target.toRealPath();
            if (!Files.isRegularFile(real)) {
                return null;
            }
        } catch (IOException | InvalidPathException | SecurityException error) {
            return null;
        }
        if (!real.startsWith(realRoot)) {
            return null;
        }
        for (Path folder : contentRoots) {
            try {
                if (real.startsWith(folder.toRealPath())) {
                    return real;
                }
            } catch (IOException | SecurityException error) {
                // A content root that no longer exists holds nothing.
            }
        }
        return null;
    }
}
