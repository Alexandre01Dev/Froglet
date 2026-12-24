package dev.froglet.rt;

/** A function of Java's that a library compiled for the machine was given: called until the library lets go of it. */
public final class Lent {
    private final Library library;
    private final Object function;
    /** How its arguments and its answer cross (Wire): {@code f}, how many arguments it takes, their shapes, then its answer's. */
    private final String shape;
    private final String name;
    /** The last answer: the library reads the objects in it after the call. */
    private Wire answer;

    public Lent(Library library, Object function, String shape, String name) {
        this.library = library;
        this.function = function;
        this.shape = shape;
        this.name = name;
    }

    byte[] call(byte[] given) {
        Wire from = new Wire(library, given);
        Object[] arguments = new Object[shape.charAt(1) - '0'];
        int next = 2;
        for (int k = 0; k < arguments.length; k++) {
            arguments[k] = from.read(shape, next, false);
            next = Bridge.after(shape, next);
        }
        char gives = shape.charAt(next);
        Object made = Bridge.invoke(function, arguments, gives);
        Wire to = new Wire(library);
        if (gives != 'V') {
            to.write(made, shape, next, "the result of " + name);
        }
        answer = to;
        return to.toBytes();
    }
}
