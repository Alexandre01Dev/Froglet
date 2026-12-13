package dev.froglet.embed;

import dev.froglet.FrogletException;
import java.lang.foreign.AddressLayout;
import java.lang.foreign.Arena;
import java.lang.foreign.FunctionDescriptor;
import java.lang.foreign.Linker;
import java.lang.foreign.MemoryLayout;
import java.lang.foreign.MemorySegment;
import java.lang.foreign.StructLayout;
import java.lang.foreign.SymbolLookup;
import java.lang.foreign.ValueLayout;
import java.lang.invoke.MethodHandle;
import java.nio.charset.StandardCharsets;

import static java.lang.foreign.ValueLayout.ADDRESS;
import static java.lang.foreign.ValueLayout.JAVA_BOOLEAN;
import static java.lang.foreign.ValueLayout.JAVA_BYTE;
import static java.lang.foreign.ValueLayout.JAVA_DOUBLE;
import static java.lang.foreign.ValueLayout.JAVA_INT;
import static java.lang.foreign.ValueLayout.JAVA_LONG;

/**
 * FletVm's embedding library ({@code Tools/FletVm/Embed.flet}, built with {@code frog build --lib --shared --name
 * fletvm_embed}) through Java's FFM API. Its C ABI is Docs/froglet/c-abi.md's: every function takes the runtime
 * first and its result last, and answers a status. One runtime per process, created on first use; every method here
 * must be called with {@link EmbeddedModule#LOCK} held.
 */
final class FletVmNative {
    /** The version of Embed.flet's contract this runtime speaks (its {@code abiVersion()}). */
    static final long ABI = 1;

    private static final Linker LINKER = Linker.nativeLinker();
    private static final SymbolLookup LIBRARY = NativeLibrary.load(Arena.global());
    private static final StructLayout STRING = MemoryLayout.structLayout(
        ADDRESS.withName("utf8"), JAVA_LONG.withName("length"));
    private static final AddressLayout C_STRING = ADDRESS.withTargetLayout(MemoryLayout.sequenceLayout(Long.MAX_VALUE, JAVA_BYTE));

    private static final MethodHandle RUNTIME_CREATE = function("runtime_create", FunctionDescriptor.of(JAVA_INT, ADDRESS));
    private static final MethodHandle ERROR_CODE = function("error_code", FunctionDescriptor.of(C_STRING, ADDRESS));
    private static final MethodHandle ERROR_MESSAGE = function("error_message", FunctionDescriptor.of(C_STRING, ADDRESS));
    private static final MethodHandle STRING_FREE = function("string_free", FunctionDescriptor.ofVoid(ADDRESS));

    private static final MethodHandle LOAD = export("load", ADDRESS, JAVA_LONG, ADDRESS);
    private static final MethodHandle RELOAD = export("reload", JAVA_LONG, ADDRESS, JAVA_LONG, ADDRESS);
    private static final MethodHandle GENERATION = export("generation", JAVA_LONG, ADDRESS);
    private static final MethodHandle UNLOAD = export("unload", JAVA_LONG);
    private static final MethodHandle LOOKUP = export("lookup", JAVA_LONG, ADDRESS, JAVA_LONG, ADDRESS);
    private static final MethodHandle ARG_CLEAR = export("argClear");
    private static final MethodHandle ARG_INT = export("argInt", JAVA_LONG);
    private static final MethodHandle ARG_FLOAT = export("argFloat", JAVA_DOUBLE);
    private static final MethodHandle ARG_BOOL = export("argBool", JAVA_BOOLEAN);
    private static final MethodHandle ARG_STRING = export("argString", ADDRESS, JAVA_LONG);
    private static final MethodHandle ARG_NULL = export("argNull");
    private static final MethodHandle ARG_HANDLE = export("argHandle", JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle INVOKE = export("invoke", JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle RESULT_KIND = export("resultKind", ADDRESS);
    private static final MethodHandle RESULT_INT = export("resultInt", ADDRESS);
    private static final MethodHandle RESULT_FLOAT = export("resultFloat", ADDRESS);
    private static final MethodHandle RESULT_BOOL = export("resultBool", ADDRESS);
    private static final MethodHandle RESULT_STRING = export("resultString", ADDRESS);
    private static final MethodHandle RESULT_HANDLE = export("resultHandle", JAVA_LONG, ADDRESS);
    private static final MethodHandle RELEASE = export("release", JAVA_LONG);
    private static final MethodHandle HANDLE_KIND = export("handleKind", JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_NEW = export("listNew", JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_ADD_INT = export("listAddInt", JAVA_LONG, JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_ADD_FLOAT = export("listAddFloat", JAVA_LONG, JAVA_LONG, JAVA_DOUBLE, ADDRESS);
    private static final MethodHandle LIST_ADD_BOOL = export("listAddBool", JAVA_LONG, JAVA_LONG, JAVA_BOOLEAN, ADDRESS);
    private static final MethodHandle LIST_ADD_STRING = export("listAddString", JAVA_LONG, JAVA_LONG, ADDRESS, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_ADD_NULL = export("listAddNull", JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_ADD_HANDLE = export("listAddHandle", JAVA_LONG, JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_LENGTH = export("listLength", JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_KIND = export("listKind", JAVA_LONG, JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_INT = export("listInt", JAVA_LONG, JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_FLOAT = export("listFloat", JAVA_LONG, JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_BOOL = export("listBool", JAVA_LONG, JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_STRING = export("listString", JAVA_LONG, JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle LIST_HANDLE = export("listHandle", JAVA_LONG, JAVA_LONG, JAVA_LONG, ADDRESS);
    private static final MethodHandle ERROR_CODE_EXPORT = export("errorCode", ADDRESS);
    private static final MethodHandle ERROR_MESSAGE_EXPORT = export("errorMessage", ADDRESS);
    private static final MethodHandle ABI_VERSION = export("abiVersion", ADDRESS);

    /** The one runtime of the process. */
    private static final MemorySegment RUNTIME = createRuntime();
    /** Scratch memory for results: a long, a double, a bool, a string struct. */
    private static final MemorySegment SCRATCH = Arena.global().allocate(32, 8);

    private FletVmNative() {
    }

    private static MethodHandle function(String name, FunctionDescriptor descriptor) {
        String symbol = NativeLibrary.NAME + "_" + name;
        MemorySegment address = LIBRARY.find(symbol).orElseThrow(() -> new UnsatisfiedLinkError(
            symbol + " is missing from " + NativeLibrary.NAME + ": the native library is not the one this runtime was built for"));
        return LINKER.downcallHandle(address, descriptor);
    }

    /** An export of Embed.flet: (runtime, parameters…, result*) → status, the result pointer omitted for a Void. */
    private static MethodHandle export(String name, MemoryLayout... parameters) {
        MemoryLayout[] all = new MemoryLayout[parameters.length + 1];
        all[0] = ADDRESS;
        System.arraycopy(parameters, 0, all, 1, parameters.length);
        return function(name, FunctionDescriptor.of(JAVA_INT, all));
    }

    private static MemorySegment createRuntime() {
        try (Arena arena = Arena.ofConfined()) {
            MemorySegment slot = arena.allocate(ADDRESS);
            int status = (int) RUNTIME_CREATE.invokeExact(slot);
            if (status != 0) {
                throw new FrogletException("FLETJ1001", "FletVm's runtime could not start (status " + status + ")");
            }
            MemorySegment runtime = slot.get(ADDRESS, 0);
            long abi = abiOf(runtime, arena.allocate(JAVA_LONG));
            if (abi != ABI) {
                throw new FrogletException("FLETJ1002", "the native FletVm speaks version " + abi + " of the embedding contract, this jar "
                    + ABI + ": use the native library built with this runtime");
            }
            return runtime;
        } catch (FrogletException error) {
            throw error;
        } catch (Throwable error) {
            throw new FrogletException("FLETJ1001", "FletVm's runtime could not start: " + error);
        }
    }

    private static long abiOf(MemorySegment runtime, MemorySegment result) throws Throwable {
        int status = (int) ABI_VERSION.invokeExact(runtime, result);
        if (status != 0) {
            return -1;
        }
        return result.get(JAVA_LONG, 0);
    }

    /** Throws the runtime's failure when {@code status} is not OK: a Froglet failure inside an export. */
    private static void check(int status) {
        if (status == 0) {
            return;
        }
        String code;
        String message;
        try {
            code = text((MemorySegment) ERROR_CODE.invokeExact(RUNTIME));
            message = text((MemorySegment) ERROR_MESSAGE.invokeExact(RUNTIME));
        } catch (Throwable error) {
            throw new FrogletException("FLETJ2000", "the embedded FletVm failed (status " + status + ")");
        }
        throw new FrogletException(code, message);
    }

    private static String text(MemorySegment pointer) {
        if (pointer.equals(MemorySegment.NULL)) {
            return "";
        }
        return pointer.getString(0, StandardCharsets.UTF_8);
    }

    private static long longResult(int status) {
        check(status);
        return SCRATCH.get(JAVA_LONG, 0);
    }

    /** Reads and frees the string struct a String result was written to. */
    private static String stringResult(int status) {
        check(status);
        MemorySegment pointer = SCRATCH.get(ADDRESS, 0);
        long length = SCRATCH.get(JAVA_LONG, 8);
        try {
            if (pointer.equals(MemorySegment.NULL) || length == 0) {
                return "";
            }
            byte[] bytes = pointer.reinterpret(length).toArray(JAVA_BYTE);
            return new String(bytes, StandardCharsets.UTF_8);
        } finally {
            try {
                STRING_FREE.invokeExact(SCRATCH);
            } catch (Throwable error) {
                throw new FrogletException("FLETJ2000", "could not free a string of the embedded FletVm: " + error);
            }
        }
    }

    private static RuntimeException wrap(Throwable error) {
        if (error instanceof RuntimeException runtime) {
            return runtime;
        }
        if (error instanceof Error fatal) {
            throw fatal;
        }
        return new FrogletException("FLETJ2000", error.toString());
    }

    /** A String as UTF-8 in {@code arena}; its byte length is {@code byteSize()}. */
    private static MemorySegment utf8(Arena arena, String text) {
        byte[] bytes = text.getBytes(StandardCharsets.UTF_8);
        MemorySegment segment = arena.allocate(Math.max(1, bytes.length));
        MemorySegment.copy(bytes, 0, segment, JAVA_BYTE, 0, bytes.length);
        return segment.asSlice(0, bytes.length);
    }

    // ── The exports ──────────────────────────────────────────────────────────────────────────────────────────────

    static long load(String path) {
        try (Arena arena = Arena.ofConfined()) {
            MemorySegment text = utf8(arena, path);
            return longResult((int) LOAD.invokeExact(RUNTIME, text, text.byteSize(), SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long reload(long module, String path) {
        try (Arena arena = Arena.ofConfined()) {
            MemorySegment text = utf8(arena, path);
            return longResult((int) RELOAD.invokeExact(RUNTIME, module, text, text.byteSize(), SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long generation(long module) {
        try {
            return longResult((int) GENERATION.invokeExact(RUNTIME, module, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static void unload(long module) {
        try {
            check((int) UNLOAD.invokeExact(RUNTIME, module));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long lookup(long module, String name) {
        try (Arena arena = Arena.ofConfined()) {
            MemorySegment text = utf8(arena, name);
            return longResult((int) LOOKUP.invokeExact(RUNTIME, module, text, text.byteSize(), SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static void argClear() {
        try {
            check((int) ARG_CLEAR.invokeExact(RUNTIME));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static void argInt(long value) {
        try {
            check((int) ARG_INT.invokeExact(RUNTIME, value));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static void argFloat(double value) {
        try {
            check((int) ARG_FLOAT.invokeExact(RUNTIME, value));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static void argBool(boolean value) {
        try {
            check((int) ARG_BOOL.invokeExact(RUNTIME, value));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static void argString(String value) {
        try (Arena arena = Arena.ofConfined()) {
            MemorySegment text = utf8(arena, value);
            check((int) ARG_STRING.invokeExact(RUNTIME, text, text.byteSize()));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static void argNull() {
        try {
            check((int) ARG_NULL.invokeExact(RUNTIME));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    /** 1 when pushed, 0 when the handle is not alive (errorCode/errorMessage say why). */
    static long argHandle(long module, long handle) {
        try {
            return longResult((int) ARG_HANDLE.invokeExact(RUNTIME, module, handle, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long invoke(long module, long function) {
        try {
            return longResult((int) INVOKE.invokeExact(RUNTIME, module, function, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long resultKind() {
        try {
            return longResult((int) RESULT_KIND.invokeExact(RUNTIME, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long resultInt() {
        try {
            return longResult((int) RESULT_INT.invokeExact(RUNTIME, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static double resultFloat() {
        try {
            check((int) RESULT_FLOAT.invokeExact(RUNTIME, SCRATCH));
            return SCRATCH.get(JAVA_DOUBLE, 0);
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static boolean resultBool() {
        try {
            check((int) RESULT_BOOL.invokeExact(RUNTIME, SCRATCH));
            return SCRATCH.get(JAVA_BOOLEAN, 0);
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static String resultString() {
        try {
            return stringResult((int) RESULT_STRING.invokeExact(RUNTIME, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long resultHandle(long module) {
        try {
            return longResult((int) RESULT_HANDLE.invokeExact(RUNTIME, module, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static void release(long handle) {
        try {
            check((int) RELEASE.invokeExact(RUNTIME, handle));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long handleKind(long module, long handle) {
        try {
            return longResult((int) HANDLE_KIND.invokeExact(RUNTIME, module, handle, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listNew(long module) {
        try {
            return longResult((int) LIST_NEW.invokeExact(RUNTIME, module, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listAddInt(long module, long list, long value) {
        try {
            return longResult((int) LIST_ADD_INT.invokeExact(RUNTIME, module, list, value, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listAddFloat(long module, long list, double value) {
        try {
            return longResult((int) LIST_ADD_FLOAT.invokeExact(RUNTIME, module, list, value, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listAddBool(long module, long list, boolean value) {
        try {
            return longResult((int) LIST_ADD_BOOL.invokeExact(RUNTIME, module, list, value, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listAddString(long module, long list, String value) {
        try (Arena arena = Arena.ofConfined()) {
            MemorySegment text = utf8(arena, value);
            return longResult((int) LIST_ADD_STRING.invokeExact(RUNTIME, module, list, text, text.byteSize(), SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listAddNull(long module, long list) {
        try {
            return longResult((int) LIST_ADD_NULL.invokeExact(RUNTIME, module, list, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listAddHandle(long module, long list, long item) {
        try {
            return longResult((int) LIST_ADD_HANDLE.invokeExact(RUNTIME, module, list, item, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listLength(long module, long list) {
        try {
            return longResult((int) LIST_LENGTH.invokeExact(RUNTIME, module, list, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listKind(long module, long list, long index) {
        try {
            return longResult((int) LIST_KIND.invokeExact(RUNTIME, module, list, index, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listInt(long module, long list, long index) {
        try {
            return longResult((int) LIST_INT.invokeExact(RUNTIME, module, list, index, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static double listFloat(long module, long list, long index) {
        try {
            check((int) LIST_FLOAT.invokeExact(RUNTIME, module, list, index, SCRATCH));
            return SCRATCH.get(JAVA_DOUBLE, 0);
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static boolean listBool(long module, long list, long index) {
        try {
            check((int) LIST_BOOL.invokeExact(RUNTIME, module, list, index, SCRATCH));
            return SCRATCH.get(JAVA_BOOLEAN, 0);
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static String listString(long module, long list, long index) {
        try {
            return stringResult((int) LIST_STRING.invokeExact(RUNTIME, module, list, index, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static long listHandle(long module, long list, long index) {
        try {
            return longResult((int) LIST_HANDLE.invokeExact(RUNTIME, module, list, index, SCRATCH));
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    /** The failure the last export recorded in Embed.flet: its code and message. */
    /**
     * Embed.flet's {@code flushOutput}: what the program printed, out of the C runtime's buffer. Optional: a native
     * library older than it has no such export, and then nothing happens.
     */
    static void flushOutput() {
        java.util.Optional<MemorySegment> address = LIBRARY.find(NativeLibrary.NAME + "_flushOutput");
        if (address.isEmpty()) {
            return;
        }
        try {
            int ignored = (int) LINKER.downcallHandle(address.get(), FunctionDescriptor.of(JAVA_INT, ADDRESS)).invokeExact(RUNTIME);
        } catch (Throwable error) {
            throw wrap(error);
        }
    }

    static FrogletException lastFailure() {
        try {
            String code = stringResult((int) ERROR_CODE_EXPORT.invokeExact(RUNTIME, SCRATCH));
            String message = stringResult((int) ERROR_MESSAGE_EXPORT.invokeExact(RUNTIME, SCRATCH));
            return new FrogletException(code, message);
        } catch (Throwable error) {
            throw wrap(error);
        }
    }
}
