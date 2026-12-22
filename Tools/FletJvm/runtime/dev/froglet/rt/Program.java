package dev.froglet.rt;

import dev.froglet.FrogletException;
import java.io.BufferedOutputStream;
import java.io.FileDescriptor;
import java.io.FileOutputStream;
import java.io.PrintStream;

/**
 * Runs a Froglet program: the main method of its class calls {@link #start}. A failure is written on the error output as
 * {@code CODE: message} and ends the program with status 2, as {@code frog run} does.
 */
public final class Program {
    /** What the program's entry function gave, 0 when it gives no Int. */
    private static volatile int status;

    private Program() {
    }

    public static void end(long given) {
        status = (int) given;
    }

    public static void end(Object given) {
        if (given instanceof Long) {
            end((long) (Long) given);
        }
    }

    public static void start(Runnable program, String[] arguments) throws InterruptedException {
        Sys.start(arguments);
        final PrintStream out = output();
        // The calls of a Froglet program nest deeper than the stack of Java's main thread allows.
        Thread runner = new Thread(null, new Runnable() {
            @Override
            public void run() {
                if (!isEnded(program)) {
                    status = 2;
                }
            }
        }, "main", 256L << 20);
        runner.start();
        runner.join();
        out.flush();
        System.err.flush();
        if (status != 0) {
            System.exit(status);
        }
    }

    /**
     * What the program prints goes out in large pieces, unless someone is reading it as it comes. Java code the program
     * calls prints to the same stream, so that the order is kept.
     */
    private static PrintStream output() {
        if (System.console() == null) {
            System.setOut(new PrintStream(new BufferedOutputStream(new FileOutputStream(FileDescriptor.out), 1 << 16), false));
        }
        final PrintStream out = System.out;
        Runtime.getRuntime().addShutdownHook(new Thread() {
            @Override
            public void run() {
                out.flush();
            }
        });
        return out;
    }

    private static boolean isEnded(Runnable program) {
        try {
            program.run();
            Loop.run();
            return true;
        } catch (Throwable thrown) {
            FrogletException failure = Rt.failure(thrown);
            System.out.flush();
            Sys.printError(failure.code() + ": " + failure.getMessage());
            if (System.getProperty("froglet.trace") != null) {
                failure.printStackTrace();
            }
            return false;
        }
    }
}
