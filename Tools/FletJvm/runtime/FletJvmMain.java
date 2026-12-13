import dev.froglet.FrogletException;

/**
 * Runs a module compiled by FletJvm as frog run does: loading its class runs the top-level code (its static
 * initialiser). A Froglet failure prints "error CODE: message" on stderr and exits with 2, as frog run does. The code
 * runs on a thread with a 1 GiB stack: the virtual machine's frames live on the heap, a JVM thread's do not.
 *
 *     java -cp <runtime>;<out> FletJvmMain com/acme/scoring/Scoring$Impl
 */
public final class FletJvmMain {
    private FletJvmMain() {
    }

    public static void main(String[] args) throws Throwable {
        String name = args.length > 0 ? args[0].replace('/', '.') : "FrogletModule$Impl";
        Throwable[] thrown = new Throwable[1];
        Thread runner = new Thread(null, () -> {
            try {
                Class.forName(name, true, FletJvmMain.class.getClassLoader());
            } catch (Throwable error) {
                thrown[0] = error;
            }
        }, "froglet", 1L << 30);
        runner.start();
        runner.join();
        Throwable error = thrown[0];
        if (error instanceof ExceptionInInitializerError && error.getCause() instanceof FrogletException failure) {
            System.out.flush();
            System.err.println("error " + failure.code() + ": " + failure.getMessage());
            System.exit(2);
        }
        if (error != null) {
            throw error;
        }
    }
}
