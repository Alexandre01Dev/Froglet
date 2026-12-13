package dev.froglet.jvm;

import dev.froglet.FrogletException;
import java.io.IOException;
import java.io.InputStream;
import java.net.URL;
import java.util.Enumeration;
import java.util.jar.Attributes;
import java.util.jar.Manifest;

/**
 * The Main-Class of a jar that {@code frog build --target jvm} writes: runs a Froglet program compiled by FletJvm as
 * {@code frog run} does. Loading the program's class runs its top-level code (the class's static initialiser); the
 * manifest's {@code Froglet-Main} names that class. A Froglet failure prints {@code error CODE: message} on stderr and
 * exits with 2, as {@code frog run} does. The program runs on a thread with a 1 GiB stack: the virtual machine's frames
 * live on the heap, a JVM thread's do not.
 *
 * <pre>java -jar app.jar [arguments]</pre>
 */
public final class Launcher {
    /** The manifest attribute naming the program's class, {@code froglet.app.Main$Impl}. */
    public static final String MAIN_ATTRIBUTE = "Froglet-Main";

    private Launcher() {
    }

    public static void main(String[] args) throws Throwable {
        JvmHost.start(args);
        final String name = programClass();
        final Throwable[] thrown = new Throwable[1];
        Thread runner = new Thread(null, new Runnable() {
            @Override
            public void run() {
                try {
                    Class.forName(name, true, Launcher.class.getClassLoader());
                } catch (Throwable error) {
                    thrown[0] = error;
                }
            }
        }, "froglet", 1L << 30);
        runner.start();
        runner.join();
        Throwable error = thrown[0];
        if (error instanceof ExceptionInInitializerError && error.getCause() instanceof FrogletException) {
            FrogletException failure = (FrogletException) error.getCause();
            System.out.flush();
            System.err.println("error " + failure.code() + ": " + failure.getMessage());
            System.exit(2);
        }
        if (error != null) {
            throw error;
        }
        System.out.flush();
    }

    /** The class {@code Froglet-Main} names, in the manifest of the jar that holds this class. */
    private static String programClass() throws IOException {
        Enumeration<URL> manifests = Launcher.class.getClassLoader().getResources("META-INF/MANIFEST.MF");
        while (manifests.hasMoreElements()) {
            try (InputStream input = manifests.nextElement().openStream()) {
                String value = new Manifest(input).getMainAttributes().getValue(new Attributes.Name(MAIN_ATTRIBUTE));
                if (value != null) {
                    return value.replace('/', '.');
                }
            }
        }
        throw new IllegalStateException("No manifest names a '" + MAIN_ATTRIBUTE + "' class: build the jar with frog build --target jvm.");
    }
}
