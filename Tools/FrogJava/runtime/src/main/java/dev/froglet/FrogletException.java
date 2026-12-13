package dev.froglet;

/**
 * A failure of Froglet code called from Java: a {@code throw}, a runtime error such as an Int overflow ({@code FLET2003}),
 * a {@code Result.Err}, or a refusal of the engine ({@code FLETJ} codes, Docs/froglet/java.md).
 */
public class FrogletException extends RuntimeException {
    private static final long serialVersionUID = 1L;

    private final String code;

    public FrogletException(String code, String message) {
        super(code == null || code.isEmpty() ? message : code + ": " + message);
        this.code = code == null ? "" : code;
    }

    /** The Froglet code: {@code FLET2003}, the program's own code, or "" when the error has none. */
    public String code() {
        return code;
    }
}
