package dev.froglet;

/**
 * A Froglet failure: the virtual machine's code (FLET2003, FLET2002, ...) and its message. Code compiled by FletJvm
 * throws it; the runtime jar of the Java bindings ships the same class (Docs/froglet/java.md).
 */
public class FrogletException extends RuntimeException {
    private final String code;

    public FrogletException(String code, String message) {
        super(message);
        this.code = code;
    }

    /** The Froglet diagnostic code, such as FLET2003. */
    public String code() {
        return code;
    }
}
