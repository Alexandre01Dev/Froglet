import dev.froglet.FrogletException;

/**
 * Runs a module compiled by FletJvm as frog run does: loading its class runs the top-level code (its static
 * initialiser). A Froglet failure prints "error CODE: message" on stderr and exits with 2, as frog run does.
 *
 *     java -cp <runtime>;<out> FletJvmMain com/acme/scoring/Scoring$Impl
 */
public final class FletJvmMain {
    private FletJvmMain() {
    }

    public static void main(String[] args) throws Throwable {
        String name = args.length > 0 ? args[0].replace('/', '.') : "FrogletModule$Impl";
        try {
            Class.forName(name, true, FletJvmMain.class.getClassLoader());
        } catch (ExceptionInInitializerError error) {
            if (error.getCause() instanceof FrogletException failure) {
                System.out.flush();
                System.err.println("error " + failure.code() + ": " + failure.getMessage());
                System.exit(2);
            }
            throw error;
        }
    }
}
