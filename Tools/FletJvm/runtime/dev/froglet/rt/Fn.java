package dev.froglet.rt;

import dev.froglet.FrogletException;

/** A function value. The class compiled for each closure overrides the call of its number of parameters. */
public abstract class Fn extends Value {
    private final int parameters;

    protected Fn(int parameters) {
        this.parameters = parameters;
    }

    /** The function's name in a message, and what it captured, for a program with workers. */
    protected String $name() {
        return "anonymous function";
    }

    protected Cell[] $cells() {
        return new Cell[0];
    }

    /** How many arguments it takes. */
    public final int parameters() {
        return parameters;
    }

    private FrogletException count(int received) {
        return Rt.fail("FLET2029", "Function expects " + parameters + " argument(s), but received " + received + ".");
    }

    public Object call() {
        throw count(0);
    }

    public Object call(Object a) {
        throw count(1);
    }

    public Object call(Object a, Object b) {
        throw count(2);
    }

    public Object call(Object a, Object b, Object c) {
        throw count(3);
    }

    public Object call(Object a, Object b, Object c, Object d) {
        throw count(4);
    }

    /** The call with any number of arguments; a closure of more than four overrides it. */
    public Object callAll(Object[] arguments) {
        if (arguments.length != parameters) {
            throw count(arguments.length);
        }
        switch (parameters) {
            case 0:
                return call();
            case 1:
                return call(arguments[0]);
            case 2:
                return call(arguments[0], arguments[1]);
            case 3:
                return call(arguments[0], arguments[1], arguments[2]);
            default:
                return call(arguments[0], arguments[1], arguments[2], arguments[3]);
        }
    }

    @Override
    protected final String $typeName() {
        return "Function";
    }

    @Override
    public String toString() {
        return "<function>";
    }
}
