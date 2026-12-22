package dev.froglet.rt;

/** A value of a native module (a worker, a JSON document), whose members it knows itself. */
interface Native extends Named {
    /** The property {@code name} when {@code arguments} is null, else the method; Members.MISSING for a name it has not. */
    Object member(String name, Object[] arguments);
}
