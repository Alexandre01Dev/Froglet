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
    private Program() {
    }

    public static void start(Runnable program, String[] arguments) throws InterruptedException {
        Sys.start(arguments);
        final PrintStream out = output();
        final int[] status = {0};
        // The calls of a Froglet program nest deeper than the stack of Java's main thread allows.
        Thread runner = new Thread(null, new Runnable() {
            @Override
            public void run() {
                status[0] = ended(program);
            }
        }, "main", 1L << 30);
        runner.start();
        runner.join();
        out.flush();
        System.err.flush();
        if (status[0] != 0) {
            System.exit(status[0]);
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

    private static int ended(Runnable program) {
        try {
            program.run();
            Loop.run();
            return 0;
        } catch (Throwable thrown) {
            FrogletException failure = Rt.failure(thrown);
            System.out.flush();
            Sys.printError(failure.code() + ": " + failure.getMessage());
            if (System.getProperty("froglet.trace") != null) {
                failure.printStackTrace();
            }
            return 2;
        }
    }
}
