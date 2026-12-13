package dev.froglet.embed;

import java.io.IOException;
import java.io.InputStream;
import java.io.UncheckedIOException;
import java.lang.foreign.Arena;
import java.lang.foreign.SymbolLookup;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.HexFormat;
import java.util.List;
import java.util.Locale;

/**
 * Finds FletVm's native library for this machine in the jar ({@code dev/froglet/native/<os>-<arch>/}), copies it to a
 * cache folder named by its hash, and loads it: what sqlite-jdbc and LWJGL do, so a Java program needs no
 * {@code -Djava.library.path}. {@code -Dfroglet.native=<path of fletvm_embed>} loads another build instead (a
 * developer's), with the libraries listed beside it.
 */
final class NativeLibrary {
    static final String NAME = "fletvm_embed";

    private NativeLibrary() {
    }

    /** {@code windows-x86_64}, {@code linux-aarch64}, {@code macos-aarch64}… */
    static String platform() {
        String os = System.getProperty("os.name", "").toLowerCase(Locale.ROOT);
        String arch = System.getProperty("os.arch", "").toLowerCase(Locale.ROOT);
        String system = os.startsWith("windows") ? "windows" : os.startsWith("mac") || os.contains("darwin") ? "macos" : "linux";
        String machine = switch (arch) {
            case "amd64", "x86_64", "x64" -> "x86_64";
            case "aarch64", "arm64" -> "aarch64";
            default -> arch;
        };
        return system + "-" + machine;
    }

    static String fileName(String library) {
        String os = platform();
        if (os.startsWith("windows")) {
            return library + ".dll";
        }
        return "lib" + library + (os.startsWith("macos") ? ".dylib" : ".so");
    }

    /** The library loaded, with the libraries it needs loaded before it. */
    static SymbolLookup load(Arena arena) {
        String override = System.getProperty("froglet.native");
        if (override != null && !override.isEmpty()) {
            Path library = Path.of(override).toAbsolutePath();
            String main = library.getFileName().toString();
            return loadWithDependencies(library.getParent(), main, librariesBeside(library.getParent(), main), arena);
        }
        String folder = "/dev/froglet/native/" + platform() + "/";
        List<String> files = index(folder);
        if (files.isEmpty()) {
            throw new UnsatisfiedLinkError("Froglet's embedded engine has no native library for " + platform()
                + " in this jar (" + folder + "). Build one with Tools/FrogJava/build.sh on that platform, or use the jvm engine.");
        }
        Path cache = cacheFolder(folder, files);
        for (String file : files) {
            Path target = cache.resolve(file);
            if (!Files.isRegularFile(target)) {
                copy(folder + file, target);
            }
        }
        return loadWithDependencies(cache, fileName(NAME), files, arena);
    }

    /** The files of a native folder, from its {@code files.txt}: the libraries the main one needs come first. */
    private static List<String> index(String folder) {
        List<String> files = new ArrayList<>();
        try (InputStream in = NativeLibrary.class.getResourceAsStream(folder + "files.txt")) {
            if (in == null) {
                return files;
            }
            for (String line : new String(in.readAllBytes(), StandardCharsets.UTF_8).split("\n")) {
                String name = line.trim();
                if (!name.isEmpty() && !name.contains("/") && !name.contains("\\") && !name.startsWith(".")) {
                    files.add(name);
                }
            }
        } catch (IOException error) {
            throw new UncheckedIOException(error);
        }
        return files;
    }

    /** ~/.froglet/native/<hash of the files>: a new version never overwrites a library another process loaded. */
    private static Path cacheFolder(String folder, List<String> files) {
        try {
            MessageDigest digest = MessageDigest.getInstance("SHA-256");
            for (String file : files) {
                digest.update(file.getBytes(StandardCharsets.UTF_8));
                try (InputStream in = NativeLibrary.class.getResourceAsStream(folder + file)) {
                    if (in == null) {
                        throw new UnsatisfiedLinkError("files.txt names " + file + ", which is not in " + folder);
                    }
                    digest.update(in.readAllBytes());
                }
            }
            String hash = HexFormat.of().formatHex(digest.digest()).substring(0, 16);
            String base = System.getProperty("froglet.cache");
            Path root = base != null && !base.isEmpty() ? Path.of(base)
                : Path.of(System.getProperty("user.home"), ".froglet", "native");
            Path cache = root.resolve(platform() + "-" + hash);
            Files.createDirectories(cache);
            return cache;
        } catch (IOException error) {
            throw new UncheckedIOException(error);
        } catch (NoSuchAlgorithmException error) {
            throw new IllegalStateException(error);
        }
    }

    /** Copies through a temporary file and a rename, so that two JVMs starting at once never load half a file. */
    private static void copy(String resource, Path target) {
        try (InputStream in = NativeLibrary.class.getResourceAsStream(resource)) {
            Path temporary = Files.createTempFile(target.getParent(), target.getFileName().toString(), ".part");
            Files.copy(in, temporary, StandardCopyOption.REPLACE_EXISTING);
            try {
                Files.move(temporary, target, StandardCopyOption.ATOMIC_MOVE);
            } catch (IOException raced) {
                Files.deleteIfExists(temporary);
                if (!Files.isRegularFile(target)) {
                    throw raced;
                }
            }
        } catch (IOException error) {
            throw new UncheckedIOException(error);
        }
    }

    /**
     * Loads {@code dependencies} other than {@code main}, in order, then {@code main}: on Windows a DLL's own imports
     * are not looked for beside it, but a DLL of that name already loaded is used.
     */
    private static SymbolLookup loadWithDependencies(Path folder, String main, List<String> dependencies, Arena arena) {
        for (String name : dependencies) {
            if (!name.equals(main) && isLibrary(name)) {
                SymbolLookup.libraryLookup(folder.resolve(name), arena);
            }
        }
        return SymbolLookup.libraryLookup(folder.resolve(main), arena);
    }

    /** The other libraries of a developer's build folder: what -Dfroglet.native's library may import. */
    private static List<String> librariesBeside(Path folder, String main) {
        List<String> names = new ArrayList<>();
        try (var files = Files.list(folder)) {
            files.map(file -> file.getFileName().toString())
                .filter(name -> isLibrary(name) && !name.equals(main))
                .sorted()
                .forEach(names::add);
        } catch (IOException error) {
            throw new UncheckedIOException(error);
        }
        return names;
    }

    private static boolean isLibrary(String name) {
        return name.endsWith(".dll") || name.endsWith(".so") || name.endsWith(".dylib");
    }
}
