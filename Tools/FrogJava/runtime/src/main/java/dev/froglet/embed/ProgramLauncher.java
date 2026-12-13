package dev.froglet.embed;

import dev.froglet.FrogletException;
import java.io.IOException;
import java.io.InputStream;
import java.net.URL;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.util.Enumeration;
import java.util.jar.Attributes;
import java.util.jar.Manifest;

/**
 * The Main-Class of a jar that {@code frog build --target jvm --engine embedded} writes: runs a Froglet program in the
 * embedded FletVm, the native library the jar carries under {@code dev/froglet/native/<os>-<arch>/}. The manifest's
 * {@code Froglet-Program} names the program's bytecode in the jar; loading it runs its top level, as {@code frog run}
 * does. A Froglet failure prints {@code error CODE: message} on stderr and exits with 2, as {@code frog run} does.
 * FletVm gives a program no arguments (Tools/FletVm/GAPS.md §2): the arguments after the jar are ignored.
 *
 * <pre>java -jar app.jar</pre>
 */
public final class ProgramLauncher {
    /** The manifest attribute naming the program's bytecode in the jar, {@code froglet/app/main.fletbc}. */
    public static final String PROGRAM_ATTRIBUTE = "Froglet-Program";

    private ProgramLauncher() {
    }

    public static void main(String[] args) throws Throwable {
        final Path bytecode = extract(programResource());
        final FrogletException[] failed = new FrogletException[1];
        final Throwable[] thrown = new Throwable[1];
        // FletVm's native code recurses on the thread's own stack: give it as much as the jvm engine's launcher does.
        Thread runner = new Thread(null, () -> {
            EmbeddedModule.LOCK.lock();
            try {
                if (FletVmNative.load(bytecode.toString()) == 0) {
                    failed[0] = FletVmNative.lastFailure();
                }
            } catch (Throwable error) {
                thrown[0] = error;
            } finally {
                EmbeddedModule.LOCK.unlock();
            }
        }, "froglet", 1L << 30);
        runner.start();
        runner.join();
        Files.deleteIfExists(bytecode);
        if (thrown[0] != null) {
            throw thrown[0];
        }
        FrogletException failure = failed[0];
        EmbeddedModule.LOCK.lock();
        try {
            FletVmNative.flushOutput();
        } finally {
            EmbeddedModule.LOCK.unlock();
        }
        System.out.flush();
        if (failure != null) {
            String message = failure.getMessage();
            String prefix = failure.code() + ": ";
            if (!failure.code().isEmpty() && message.startsWith(prefix)) {
                message = message.substring(prefix.length());
            }
            System.err.println("error " + (failure.code().isEmpty() ? "" : failure.code() + ": ") + message);
            System.exit(2);
        }
    }

    /** The resource {@code Froglet-Program} names, in the manifest of the jar that holds this class. */
    private static String programResource() throws IOException {
        Enumeration<URL> manifests = ProgramLauncher.class.getClassLoader().getResources("META-INF/MANIFEST.MF");
        while (manifests.hasMoreElements()) {
            try (InputStream input = manifests.nextElement().openStream()) {
                String value = new Manifest(input).getMainAttributes().getValue(new Attributes.Name(PROGRAM_ATTRIBUTE));
                if (value != null) {
                    return value.startsWith("/") ? value : "/" + value;
                }
            }
        }
        throw new IllegalStateException("No manifest names a '" + PROGRAM_ATTRIBUTE
            + "' bytecode: build the jar with frog build --target jvm --engine embedded.");
    }

    /** The bytecode copied to a temporary file: FletVm reads a program by its path. */
    private static Path extract(String resource) throws IOException {
        try (InputStream in = ProgramLauncher.class.getResourceAsStream(resource)) {
            if (in == null) {
                throw new FrogletException("FLETJ1003", "the program " + resource + " is not in the jar: the jar is incomplete");
            }
            Path file = Files.createTempFile("froglet-program-", ".fletbc");
            file.toFile().deleteOnExit();
            Files.copy(in, file, StandardCopyOption.REPLACE_EXISTING);
            return file;
        }
    }
}
