package com.frogengine.froglet.pond;

import java.nio.file.Files;
import java.nio.file.Path;

/** Where the shared cases are: Editors/PondEmbed/protocol-v1, and the VS Code tests' stand-in for pond. */
final class PondFixtures {

    private PondFixtures() {}

    static Path editors() {
        Path directory = Path.of(System.getProperty("user.dir")).toAbsolutePath();
        while (directory != null) {
            if (Files.isDirectory(directory.resolve("PondEmbed").resolve("protocol-v1"))) {
                return directory;
            }
            if (Files.isDirectory(directory.resolve("Editors").resolve("PondEmbed").resolve("protocol-v1"))) {
                return directory.resolve("Editors");
            }
            directory = directory.getParent();
        }
        throw new IllegalStateException("Editors/PondEmbed/protocol-v1 not found above " + System.getProperty("user.dir"));
    }

    static Path protocol() {
        return editors().resolve("PondEmbed").resolve("protocol-v1");
    }

    static Path fakePond() {
        return editors().resolve("VSCode").resolve("test").resolve("fixtures").resolve("fake-pond")
            .resolve("fake-pond.js");
    }
}
