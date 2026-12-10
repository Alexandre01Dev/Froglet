package com.frogengine.froglet.run;

import com.frogengine.froglet.generated.FrogletGeneratedSyntax;
import org.jetbrains.annotations.Nullable;

import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.function.Predicate;

public final class FrogletRunnerCommand {
    private FrogletRunnerCommand() {
    }

    public static List<String> build(Path coreProject, Path entryFile, Options options) {
        if (!options.mode().coreRuns()) {
            throw new IllegalArgumentException("The engine's Core runs the VM and IL modes; " +
                options.mode().argument() + " runs through frog.");
        }
        List<String> command = new ArrayList<>(List.of(
            "dotnet",
            "run",
            "--project",
            coreProject.toAbsolutePath().normalize().toString(),
            "--",
            entryFile.toAbsolutePath().normalize().toString(),
            "--mode",
            options.mode().argument()
        ));
        int startupSelections = (options.root() ? 1 : 0) + (!options.functionName().isBlank() ? 1 : 0) +
            (!options.eventName().isBlank() ? 1 : 0);
        if (startupSelections > 1) {
            throw new IllegalArgumentException("Use only one of --root, --function, or --event.");
        }
        if (options.root()) {
            if (!options.arguments().isEmpty()) {
                throw new IllegalArgumentException("Arguments require a function or event startup target.");
            }
            command.add("--root");
        } else if (!options.functionName().isBlank()) {
            command.addAll(List.of("--function", options.functionName().strip()));
            for (String argument : options.arguments()) command.addAll(List.of("--arg", argument));
        } else if (!options.eventName().isBlank()) {
            command.addAll(List.of("--event", options.eventName().strip()));
            for (String argument : options.arguments()) command.addAll(List.of("--arg", argument));
        } else if (!options.arguments().isEmpty()) {
            String entryName = entryFile.getFileName().toString();
            if (!entryName.equalsIgnoreCase(FrogletGeneratedSyntax.MODULES.projectManifest().fileName()) &&
                !entryName.equalsIgnoreCase(FrogletGeneratedSyntax.MODULES.projectManifest().legacyFileName())) {
                throw new IllegalArgumentException("Function/event arguments require a startup target selection.");
            }
        }
        if (options.mode() == Mode.VM && options.budgetMode() != BudgetMode.OFF) {
            throw new IllegalArgumentException("--budget-mode is available only in IL mode.");
        }
        if (options.mode() == Mode.IL && options.budgetMode() != BudgetMode.OFF &&
            options.maxInstructions().isBlank()) {
            throw new IllegalArgumentException("An IL safe/exact budget requires maximum instructions.");
        }
        append(command, "--max-instructions", options.maxInstructions());
        if (options.budgetMode().argument() != null) {
            command.addAll(List.of("--budget-mode", options.budgetMode().argument()));
        }
        append(command, "--width", options.width());
        append(command, "--height", options.height());
        append(command, "--title", options.title());
        return List.copyOf(command);
    }

    /**
     * The command for the Froglet CLI, the layer VS Code and Neovim share: {@code frog run [file] --vm|--il|--native
     * [--dev]} or {@code frog build --target web file}. {@code frog} is the CLI's own command ({@link #findFrog}). A
     * project manifest runs from its folder without a file, so frog runs its startup entry; the working directory is
     * the entry's folder.
     */
    public static List<String> buildFrog(List<String> frog, Path entryFile, Options options) {
        Path entry = entryFile.toAbsolutePath().normalize();
        boolean manifest = isManifest(entry);
        List<String> command = new ArrayList<>(frog);
        if (options.mode() == Mode.WEB) {
            if (manifest) {
                throw new IllegalArgumentException("The web build compiles one .flet file: run it on the startup file.");
            }
            command.addAll(List.of("build", "--target", "web", entry.toString()));
            return List.copyOf(command);
        }
        command.add("run");
        if (!manifest) command.add(entry.toString());
        command.add("--" + options.mode().argument());
        if (options.mode() == Mode.NATIVE_DEV) command.add("--dev");
        if (options.root()) {
            throw new IllegalArgumentException("frog runs the manifest's startup file: choose it with its startup line.");
        }
        if (!options.functionName().isBlank()) {
            if (!options.arguments().isEmpty()) {
                throw new IllegalArgumentException("frog run calls a function without arguments; arguments go to an event.");
            }
            command.addAll(List.of("--entry", options.functionName().strip()));
        } else if (!options.eventName().isBlank()) {
            if (!options.mode().coreRuns()) {
                throw new IllegalArgumentException("An event needs the VM or the IL tier: the C backend runs one function.");
            }
            command.addAll(List.of("--invoke", options.eventName().strip()));
            for (String argument : options.arguments()) command.addAll(List.of("--arg", argument));
        }
        if (options.budgetMode() != BudgetMode.OFF) {
            throw new IllegalArgumentException("frog run has no IL instruction budget: it is the engine's Core runner that has one.");
        }
        if (!options.maxInstructions().isBlank()) {
            if (options.mode() != Mode.VM) {
                throw new IllegalArgumentException("frog run caps the VM only: choose VM for an instruction limit.");
            }
            command.addAll(List.of("--max-instructions", options.maxInstructions().strip()));
        }
        return List.copyOf(command);
    }

    /**
     * The Froglet CLI: the build of Tools/FrogCli in the froglet checkout holding the file (run through dotnet), else
     * {@code frog} on the PATH, else the installer's {@code ~/.frog/bin/frog}. Null when there is none.
     */
    public static @Nullable List<String> findFrog(Path entryFile, @Nullable Path projectBase, @Nullable String pathVariable,
                                                  Path home, boolean windows, Predicate<Path> exists) {
        List<Path> roots = new ArrayList<>();
        roots.add(entryFile.toAbsolutePath().normalize().getParent());
        if (projectBase != null) roots.add(projectBase.toAbsolutePath().normalize());
        for (Path root : roots) {
            for (Path directory = root; directory != null; directory = directory.getParent()) {
                if (!exists.test(directory.resolve("Froglet.sln"))) continue;
                for (String configuration : List.of("Release", "Debug")) {
                    Path dll = directory.resolve(Path.of("Tools", "FrogCli", "bin", configuration, "net10.0", "frog.dll"));
                    if (exists.test(dll)) return List.of("dotnet", dll.toString());
                }
                break;
            }
        }
        String executable = windows ? "frog.exe" : "frog";
        if (pathVariable != null) {
            for (String folder : pathVariable.split(java.io.File.pathSeparator)) {
                if (folder.isBlank()) continue;
                Path candidate = Path.of(folder.strip()).resolve(executable);
                if (exists.test(candidate)) return List.of(candidate.toString());
            }
        }
        Path installed = home.resolve(Path.of(".frog", "bin", executable));
        return exists.test(installed) ? List.of(installed.toString()) : null;
    }

    public static @Nullable List<String> findFrog(Path entryFile, @Nullable Path projectBase) {
        return findFrog(entryFile, projectBase, System.getenv("PATH"), Path.of(System.getProperty("user.home")),
            System.getProperty("os.name", "").toLowerCase(java.util.Locale.ROOT).startsWith("windows"),
            Files::isRegularFile);
    }

    /** Whether frog's plain progress line starts a native build ({@code · Compiling natively…}). */
    public static boolean startsNativeBuild(String line) {
        return line.contains("Compiling natively");
    }

    /** Whether the line ends a native build ({@code compiled natively with clang in 41 s …}). */
    public static boolean endsNativeBuild(String line) {
        return line.contains("compiled natively with");
    }

    private static boolean isManifest(Path entry) {
        String name = entry.getFileName().toString();
        return name.equalsIgnoreCase(FrogletGeneratedSyntax.MODULES.projectManifest().fileName()) ||
            name.equalsIgnoreCase(FrogletGeneratedSyntax.MODULES.projectManifest().legacyFileName()) ||
            name.toLowerCase(java.util.Locale.ROOT).endsWith(".fletproj");
    }

    public static BackendStatus backendStatus(Options options) {
        if (options.mode() == Mode.NATIVE || options.mode() == Mode.NATIVE_DEV) {
            return new BackendStatus(
                options.mode() == Mode.NATIVE ? "Native (C, release)" : "Native (C, dev build)",
                "frog run --native: the C backend built by clang, gcc or cc (" +
                    (options.mode() == Mode.NATIVE ? "-O2" : "-O1, a faster build of slower code") +
                    "). The first build of a program can take a minute and shows in the status bar; later ones " +
                    "reuse the cache. No instruction budget, no events."
            );
        }
        if (options.mode() == Mode.WEB) {
            return new BackendStatus(
                "Web build",
                "frog build --target web: the file as a JavaScript module, written beside it in build/web."
            );
        }
        if (options.mode() == Mode.VM) {
            if (!options.functionName().isBlank() || !options.eventName().isBlank()) {
                return new BackendStatus(
                    options.eventName().isBlank() ? "VM (function)" : "VM (event)",
                    options.eventName().isBlank()
                        ? "VM function mode initializes the module, preserves its globals, then invokes the named " +
                            "function with an independent exact instruction budget. CLI arguments are scalars only; Core " +
                            "window projects are unsupported with --function."
                        : "VM event mode initializes the module, preserves its globals, then dispatches the selected " +
                            "event once. CLI arguments are scalars only; Core window projects are unsupported with --event."
                );
            }
            return new BackendStatus(
                "VM",
                "VM bytecode execution selected; a configured maximum uses exact instruction accounting."
            );
        }
        if (!options.functionName().isBlank() || !options.eventName().isBlank()) {
            return new BackendStatus(
                options.eventName().isBlank() ? "IL strict function" : "IL strict event",
                "Typed .NET IL selected. All Froglet bytecode opcodes are IL-capable; strict target mode never " +
                    "falls back. Core window projects are unsupported with --function/--event. " +
                    ilBudgetDescription(options)
            );
        }
        return new BackendStatus(
            "IL preferred · backend reported by runner",
            "The runner uses one shared typed .NET IL module (initializer plus event handlers) for supported " +
                "non-Core and Core scripts, preserving globals, collections, and objects across callbacks. The " +
                "console reports the selected backend; unsupported mixed VM/IL cases remain explicit. " +
                ilBudgetDescription(options)
        );
    }

    private static String ilBudgetDescription(Options options) {
        return switch (options.budgetMode()) {
            case OFF -> options.maxInstructions().isBlank()
                ? "No IL instruction budget is generated, which is the recommended performance default."
                : "The IL instruction limit enables safe budgeting by default with approximate low-overhead checks.";
            case SAFE -> "Safe IL budgeting checks function entries and taken backward edges with low overhead; " +
                "its count is approximate and exceeding the limit produces FLET5001.";
            case EXACT -> "Exact IL budgeting deterministically counts every reachable Froglet opcode in batches " +
                "with higher overhead; exceeding the limit produces FLET5001.";
        };
    }

    public static @Nullable Path findCoreProject(Path entryFile, @Nullable Path projectBase) {
        return findCoreProject(entryFile, projectBase, Files::isRegularFile);
    }

    static @Nullable Path findCoreProject(
        Path entryFile,
        @Nullable Path projectBase,
        Predicate<Path> exists
    ) {
        List<Path> roots = new ArrayList<>();
        roots.add(entryFile.toAbsolutePath().normalize().getParent());
        if (projectBase != null) roots.add(projectBase.toAbsolutePath().normalize());
        Set<Path> visited = new HashSet<>();
        for (Path root : roots) {
            for (Path directory = root;
                 directory != null && visited.add(directory);
                 directory = directory.getParent()) {
                Path candidate = directory.resolve("Core").resolve("Core.csproj");
                if (exists.test(candidate)) return candidate;
            }
        }
        return null;
    }

    private static void append(List<String> command, String option, @Nullable String value) {
        if (value != null && !value.isBlank()) command.addAll(List.of(option, value.strip()));
    }

    public enum Mode {
        VM("vm"),
        IL("il"),
        NATIVE("native"),
        NATIVE_DEV("native"),
        WEB("web");

        private final String argument;

        Mode(String argument) {
            this.argument = argument;
        }

        public String argument() {
            return argument;
        }

        /** Whether the engine's Core runner has this mode; the others run through frog only. */
        public boolean coreRuns() {
            return this == VM || this == IL;
        }
    }

    public enum BudgetMode {
        OFF(null),
        SAFE("safe"),
        EXACT("exact");

        private final String argument;

        BudgetMode(@Nullable String argument) {
            this.argument = argument;
        }

        public @Nullable String argument() {
            return argument;
        }
    }

    public record Options(
        Mode mode,
        String functionName,
        String eventName,
        boolean root,
        List<String> arguments,
        BudgetMode budgetMode,
        String maxInstructions,
        String width,
        String height,
        String title
    ) {
        public Options(
            Mode mode,
            String functionName,
            List<String> arguments,
            BudgetMode budgetMode,
            String maxInstructions,
            String width,
            String height,
            String title
        ) {
            this(mode, functionName, "", false, arguments, budgetMode, maxInstructions, width, height, title);
        }

        public Options {
            functionName = functionName == null ? "" : functionName;
            eventName = eventName == null ? "" : eventName;
            arguments = List.copyOf(arguments);
        }
    }

    public record BackendStatus(String label, String description) {
    }
}
