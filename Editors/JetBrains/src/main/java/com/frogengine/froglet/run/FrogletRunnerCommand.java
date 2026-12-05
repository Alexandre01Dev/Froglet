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

    public static BackendStatus backendStatus(Options options) {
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
        IL("il");

        private final String argument;

        Mode(String argument) {
            this.argument = argument;
        }

        public String argument() {
            return argument;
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
