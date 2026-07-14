package com.frogengine.froglet.run;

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
        if (options.mode() == Mode.IL) {
            if (!options.functionName().isBlank()) {
                command.addAll(List.of("--function", options.functionName().strip()));
                for (String argument : options.arguments()) command.addAll(List.of("--arg", argument));
            } else if (!options.arguments().isEmpty()) {
                throw new IllegalArgumentException("IL arguments require a strict --function selection.");
            }
        }
        append(command, "--max-instructions", options.maxInstructions());
        append(command, "--width", options.width());
        append(command, "--height", options.height());
        append(command, "--title", options.title());
        return List.copyOf(command);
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

    public record Options(
        Mode mode,
        String functionName,
        List<String> arguments,
        String maxInstructions,
        String width,
        String height,
        String title
    ) {
        public Options {
            arguments = List.copyOf(arguments);
        }
    }
}
