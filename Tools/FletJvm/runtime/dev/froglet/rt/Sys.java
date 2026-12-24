package dev.froglet.rt;

import dev.froglet.FrogletException;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.io.PrintStream;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.InvalidPathException;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

/** The machine: std.fs, std.env, std.cli, std.process, std.platform, std.memory. */
public final class Sys {
    private static final int LONGEST_FILE = 64 << 20;
    private static final int LONGEST_INPUT = 16 << 20;
    private static String[] arguments = {};
    /** One byte read past what a caller asked for, or -1. */
    private static int ahead = -1;

    private Sys() {
    }

    static void start(String[] given) {
        arguments = given.clone();
    }

    /** UTF-8 read, without its mark. */
    static String text(byte[] bytes) {
        return new String(bytes, StandardCharsets.UTF_8);
    }

    private static FrogletException broken(String message, Exception cause) {
        FrogletException failure = Rt.fail("FLET3005", message);
        failure.initCause(cause);
        return failure;
    }

    private static Path path(Object path) {
        if (!(path instanceof String) || ((String) path).isEmpty() || ((String) path).indexOf('\0') >= 0) {
            throw Rt.fail("FLET3002", "A path is a non-empty String without NUL characters.");
        }
        try {
            return Paths.get((String) path);
        } catch (InvalidPathException wrong) {
            throw broken("Path cannot be converted.", wrong);
        }
    }

    private static byte[] read(Object path) {
        Path file = path(path);
        try {
            if (Files.size(file) > LONGEST_FILE) {
                throw Rt.fail("FLET3005", "File is larger than 67108864 bytes or cannot be sized.");
            }
            return Files.readAllBytes(file);
        } catch (IOException wrong) {
            throw broken("File cannot be read.", wrong);
        }
    }

    public static String readText(Object path) {
        byte[] bytes = read(path);
        boolean isMarked = bytes.length >= 3 && bytes[0] == (byte) 0xEF && bytes[1] == (byte) 0xBB && bytes[2] == (byte) 0xBF;
        return text(isMarked ? Arrays.copyOfRange(bytes, 3, bytes.length) : bytes);
    }

    public static FList readBytes(Object path) {
        return Std.bytes(read(path));
    }

    private static void write(Object path, byte[] bytes) {
        try {
            Files.write(path(path), bytes);
        } catch (IOException wrong) {
            throw broken("File cannot be written.", wrong);
        }
    }

    public static void writeText(Object path, Object text) {
        if (!(text instanceof String)) {
            throw Rt.fail("FLET3002", "writeText's text must be a String.");
        }
        write(path, Text.utf8((String) text));
    }

    public static void writeBytes(Object path, Object bytes) {
        if (!(bytes instanceof FList)) {
            throw Rt.fail("FLET3002", "writeBytes's bytes must be a List<UInt8>.");
        }
        write(path, Std.bytesOf((FList) bytes, "FLET3002", "writeBytes expects bytes from 0 to 255; element ", " is not one."));
    }

    public static boolean exists(Object path) {
        return Files.exists(path(path));
    }

    public static FList list(Object folder) {
        String[] names = path(folder).toFile().list();
        if (names == null) {
            throw Rt.fail("FLET3005", "Folder cannot be listed.");
        }
        Arrays.sort(names);
        return new FList(Arrays.copyOf(names, names.length, Object[].class));
    }

    public static void createFolder(Object folder) {
        try {
            Files.createDirectories(path(folder));
        } catch (IOException wrong) {
            throw broken("Folder cannot be created.", wrong);
        }
    }

    public static Object environment(Object name) {
        if (!(name instanceof String) || ((String) name).isEmpty() || ((String) name).indexOf('=') >= 0
            || ((String) name).indexOf('\0') >= 0) {
            throw Rt.fail("FLET3002", "A variable's name is a non-empty String without '=' or NUL.");
        }
        return System.getenv((String) name);
    }

    // interop.jvm: what Java hands the program.

    public static Object environment(Object name, Object otherwise) {
        Object value = environment(name);
        return value == null ? otherwise : value;
    }

    public static Object property(Object name, Object otherwise) {
        return name instanceof String && !((String) name).isEmpty() ? System.getProperty((String) name, (String) otherwise) : otherwise;
    }

    public static Object version() {
        return System.getProperty("java.version", "");
    }

    public static Object vendor() {
        return System.getProperty("java.vendor", "");
    }

    public static long maxMemory() {
        return Runtime.getRuntime().maxMemory();
    }

    // The command line.

    public static FList arguments() {
        return new FList(Arrays.copyOf(arguments, arguments.length, Object[].class));
    }

    public static void printError(Object value) {
        System.out.flush();
        byte[] bytes = (Text.str(value) + System.lineSeparator()).getBytes(StandardCharsets.UTF_8);
        PrintStream err = System.err;
        err.write(bytes, 0, bytes.length);
        err.flush();
    }

    private static int next() throws IOException {
        if (ahead >= 0) {
            int unit = ahead;
            ahead = -1;
            return unit;
        }
        return System.in.read();
    }

    /** The next line of the standard input, or null at its end. */
    public static Object readLine() {
        System.out.flush();
        ByteArrayOutputStream line = new ByteArrayOutputStream();
        try {
            int unit = next();
            if (unit < 0) {
                return null;
            }
            while (unit >= 0 && unit != '\n') {
                if (line.size() >= LONGEST_INPUT) {
                    throw Rt.fail("FLET3007", "A line of the input is longer than 16777216 characters.");
                }
                line.write(unit);
                unit = next();
            }
        } catch (IOException wrong) {
            throw Rt.fail("FLET3007", "The input cannot be read.");
        }
        byte[] bytes = line.toByteArray();
        boolean isReturned = bytes.length > 0 && bytes[bytes.length - 1] == '\r';
        return text(isReturned ? Arrays.copyOf(bytes, bytes.length - 1) : bytes);
    }

    private static byte[] input(long most, boolean isAll) {
        System.out.flush();
        ByteArrayOutputStream read = new ByteArrayOutputStream();
        try {
            while (read.size() < most) {
                int unit = next();
                if (unit < 0) {
                    break;
                }
                read.write(unit);
            }
            if (isAll && read.size() == most && (ahead = System.in.read()) >= 0) {
                throw Rt.fail("FLET3007", "The input is longer than 16777216 characters.");
            }
        } catch (IOException wrong) {
            throw Rt.fail("FLET3007", "The input cannot be read.");
        }
        return read.toByteArray();
    }

    public static String readAll() {
        return text(input(LONGEST_INPUT, true));
    }

    /** The next {@code count} bytes of the standard input as text, fewer at its end, null when it has ended. */
    public static Object readInput(Object count) {
        if (!(count instanceof Long) || (Long) count < 0 || (Long) count > LONGEST_INPUT) {
            throw Rt.fail("FLET3007", "readText reads from 0 to 16777216 bytes at a time.");
        }
        byte[] bytes = input((Long) count, false);
        return bytes.length == 0 && (Long) count > 0 ? null : text(bytes);
    }

    public static void writeOutput(Object value) {
        byte[] bytes = Text.utf8(Text.str(value));
        PrintStream out = System.out;
        out.write(bytes, 0, bytes.length);
        out.flush();
    }

    public static boolean isTerminal() {
        return System.console() != null;
    }

    public static Object frogPath() {
        return null;
    }

    // Processes.

    private static ProcessBuilder command(Object program, Object given) {
        List<String> words = new ArrayList<>();
        path(program);
        words.add((String) program);
        if (given != null && !(given instanceof FList)) {
            throw Rt.fail("FLET3002", "The arguments of a program are a List<String>.");
        }
        for (Object word : given == null ? new Object[0] : ((FList) given).toArray()) {
            if (!(word instanceof String) || ((String) word).indexOf('\0') >= 0) {
                throw Rt.fail("FLET3002", "Each argument of a program is a String without NUL characters.");
            }
            words.add((String) word);
        }
        return new ProcessBuilder(words);
    }

    private static Process started(ProcessBuilder builder) {
        System.out.flush();
        try {
            return builder.start();
        } catch (IOException wrong) {
            throw broken("Process could not be started.", wrong);
        }
    }

    private static int ended(Process process) {
        try {
            return process.waitFor();
        } catch (InterruptedException stopped) {
            process.destroy();
            Thread.currentThread().interrupt();
            throw Rt.failure(stopped);
        }
    }

    public static long run(Object program) {
        return run(program, null);
    }

    public static long run(Object program, Object given) {
        return ended(started(command(program, given).inheritIO()));
    }

    public static String output(Object program) {
        return output(program, null);
    }

    /** What the program printed. */
    public static String output(Object program, Object given) {
        Process process = started(command(program, given).redirectError(ProcessBuilder.Redirect.INHERIT)
            .redirectInput(ProcessBuilder.Redirect.INHERIT));
        ByteArrayOutputStream read = new ByteArrayOutputStream();
        try (InputStream out = process.getInputStream()) {
            byte[] some = new byte[8192];
            for (int count = out.read(some); count >= 0; count = out.read(some)) {
                read.write(some, 0, count);
                if (read.size() > LONGEST_FILE) {
                    process.destroy();
                    throw Rt.fail("FLET3005", "Process output exceeded limit.");
                }
            }
        } catch (IOException wrong) {
            throw broken("Process could not be started.", wrong);
        }
        if (ended(process) != 0) {
            throw Rt.fail("FLET3005", "Process exited with non-zero status.");
        }
        return text(read.toByteArray());
    }

    // The system, the memory.

    public static String platform() {
        String name = System.getProperty("os.name", "");
        return name.startsWith("Windows") ? "windows" : name.startsWith("Mac") ? "macos"
            : File.separatorChar == '/' ? "linux" : "unknown";
    }

    public static String form() {
        return "desktop";
    }

    public static long collect() {
        long before = memory();
        System.gc();
        return Math.max(0, before - memory());
    }

    /** A collection in steps is the machine's own business here. */
    public static long collect(Object microseconds) {
        return 0;
    }

    public static long memory() {
        Runtime machine = Runtime.getRuntime();
        return machine.totalMemory() - machine.freeMemory();
    }

    public static boolean isMemoryShort() {
        return memory() > Runtime.getRuntime().maxMemory() / 10 * 9;
    }

    /** std.system, std.project and std.unbound ask the page a program runs in; a Java program runs in none. */
    public static boolean hasPage() {
        return false;
    }

    public static String ask(Object question, Object with) {
        throw Rt.fail("FLET3006", "This program is attached to no page host.");
    }
}
