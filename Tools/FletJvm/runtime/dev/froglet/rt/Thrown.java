package dev.froglet.rt;

import dev.froglet.FrogletException;

/** An instance of a class of the program that extends Error, thrown: its catch gets the instance back. */
public final class Thrown extends FrogletException {
    private static final long serialVersionUID = 1L;

    public final transient FObject value;

    Thrown(FObject value) {
        super(part(value, "code"), part(value, "message"));
        this.value = value;
    }

    private static String part(FObject value, String name) {
        Object text = value.fieldNamed(name);
        return text instanceof String && !((String) text).isEmpty() ? (String) text : value.$typeName();
    }
}
