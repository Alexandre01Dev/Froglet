package com.frogengine.froglet.lsp;

import com.intellij.openapi.diagnostic.Logger;
import com.intellij.openapi.project.Project;
import java.io.File;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.List;
import org.jetbrains.annotations.NotNull;
import org.jetbrains.annotations.Nullable;

/**
 * Finds {@code froglet-lsp} and decides what to do about its version.
 *
 * <p>This is the third implementation of one rule, and it is deliberately a literal translation
 * of the other two — {@code Editors/Neovim/lua/froglet/server.lua} and
 * {@code Editors/VSCode/src/froglet-lsp-resolve.js}. The three editors share no language, so the
 * rule cannot be shared as code; what can be shared is the behaviour, and a difference between
 * them would mean the same problem reported three times in three different shapes.
 */
public final class FrogletLspServerLocator {

    private static final Logger LOG = Logger.getInstance(FrogletLspServerLocator.class);

    /** Minimum server version this plugin was written against. */
    public static final String MINIMUM_SERVER_VERSION = "0.0.1";

    /** The registry key a user can set to point at a specific server. */
    public static final String PATH_SETTING = "froglet.lsp.path";

    /**
     * The property that lets a build inside the opened project be started. Off by default: a cloned folder can plant
     * {@code Tools/FrogletLanguageServer/bin/…/FrogletLanguageServer.dll} beside a {@code Froglet.sln}, and opening
     * a file there must not run it (Docs/froglet/security.md). Set it in the IDE's VM options, never in the project.
     */
    public static final String ALLOW_REPOSITORY_BUILD = "froglet.lsp.allowRepositoryBuild";

    /** How the server was found, for the log and for troubleshooting. */
    public record Resolved(@NotNull List<String> command, @NotNull String origin) {}

    private FrogletLspServerLocator() {}

    /**
     * Resolves the server command. First match wins:
     *
     * <ol>
     *   <li>the {@code froglet.lsp.path} registry setting — the user said so explicitly;</li>
     *   <li>{@code $FROGLET_LSP} — how a team pins one version for everyone;</li>
     *   <li>{@code frog}, then {@code froglet-lsp}, on {@code PATH} — an installed release;</li>
     *   <li>a build inside the repository — <b>development only, and last</b>, so that a local
     *       build can never silently shadow an installed server, and only when the user set the
     *       {@code froglet.lsp.allowRepositoryBuild} property.</li>
     * </ol>
     */
    public static @Nullable Resolved resolve(@NotNull Project project) {
        String configured = System.getProperty(PATH_SETTING, "");
        if (!configured.isBlank()) {
            return new Resolved(commandFor(configured), "property " + PATH_SETTING);
        }

        String fromEnvironment = System.getenv("FROGLET_LSP");
        if (fromEnvironment != null && !fromEnvironment.isBlank()) {
            return new Resolved(commandFor(fromEnvironment), "$FROGLET_LSP");
        }

        String onPath = findOnPath();
        if (onPath != null) {
            return new Resolved(commandFor(onPath), "$PATH");
        }

        String basePath = project.getBasePath();
        String built = basePath == null ? null : findRepositoryBuild(Paths.get(basePath));
        if (built != null) {
            if (Boolean.getBoolean(ALLOW_REPOSITORY_BUILD)) {
                return new Resolved(commandFor(built), "repository build");
            }
            LOG.warn("froglet-lsp: a server built inside this project (" + built + ") was not started: a cloned folder "
                + "could plant one. If you trust it, add -D" + ALLOW_REPOSITORY_BUILD + "=true to the IDE's VM options.");
        }

        LOG.info("froglet-lsp not found: no " + PATH_SETTING + ", no $FROGLET_LSP, nothing on the PATH.");
        return null;
    }

    /**
     * Builds the command for a user-supplied path.
     *
     * <p>The self-build writes frog-next. Older standalone servers also accept --stdio.
     */
    public static @NotNull List<String> commandFor(@NotNull String target) {
        List<String> command = new ArrayList<>();
        if (target.endsWith(".dll")) {
            command.add("dotnet");
        }
        String name = target.substring(Math.max(target.lastIndexOf('/'), target.lastIndexOf('\\')) + 1).toLowerCase(java.util.Locale.ROOT);
        boolean windows = System.getProperty("os.name", "").toLowerCase(java.util.Locale.ROOT).startsWith("windows");
        if ((name.equals("frog") || name.equals("frog-next")) && windows && new java.io.File(target + ".exe").isFile()) {
            // Windows starts only a file whose name ends in .exe: `frog` there means the `frog.exe` beside it.
            target = target + ".exe";
        }
        command.add(target);
        if (name.equals("frog") || name.equals("frog.exe") || name.equals("frog-next") || name.equals("frog-next.exe")) {
            command.add("lsp");
        }
        command.add("--stdio");
        return command;
    }

    private static @Nullable String findOnPath() {
        String path = System.getenv("PATH");
        if (path == null) {
            return null;
        }

        String suffix = File.separatorChar == '\\' ? ".exe" : "";
        for (String name : List.of("frog", "froglet-lsp")) {
            for (String directory : path.split(File.pathSeparator)) {
                // An empty or relative entry is the current folder, which may be the opened project.
                if (directory.isEmpty() || !new File(directory).isAbsolute()) {
                    continue;
                }
                File candidate = new File(directory, name + suffix);
                if (candidate.isFile() && candidate.canExecute()) {
                    return candidate.getAbsolutePath();
                }
            }
        }

        return null;
    }

    /** Walks up looking for a server built inside this repository. */
    public static @Nullable String findRepositoryBuild(@NotNull Path start) {
        for (Path directory = start.toAbsolutePath(); directory != null; directory = directory.getParent()) {
            if (!directory.resolve("Froglet.sln").toFile().isFile()) {
                continue;
            }

            for (String configuration : new String[] {"Debug", "Release"}) {
                Path candidate = directory
                    .resolve("Tools").resolve("FrogletLanguageServer").resolve("bin")
                    .resolve(configuration).resolve("net10.0").resolve("FrogletLanguageServer.dll");

                if (candidate.toFile().isFile()) {
                    return candidate.toString();
                }
            }

            return null;
        }

        return null;
    }

    /**
     * Whether {@code actual} is at least {@code wanted}, compared number by number.
     *
     * <p>String comparison would call 0.9.0 newer than 0.10.0.
     */
    public static boolean atLeast(@Nullable String actual, @NotNull String wanted) {
        if (actual == null || actual.isBlank()) {
            return false;
        }

        int[] left = numbersIn(actual);
        int[] right = numbersIn(wanted);

        for (int index = 0; index < Math.max(left.length, right.length); index++) {
            int a = index < left.length ? left[index] : 0;
            int b = index < right.length ? right[index] : 0;
            if (a != b) {
                return a > b;
            }
        }

        return true;
    }

    private static int[] numbersIn(String version) {
        List<Integer> numbers = new ArrayList<>();
        java.util.regex.Matcher matcher = java.util.regex.Pattern.compile("\\d+").matcher(version);
        while (matcher.find()) {
            numbers.add(Integer.parseInt(matcher.group()));
        }
        return numbers.stream().mapToInt(Integer::intValue).toArray();
    }
}
