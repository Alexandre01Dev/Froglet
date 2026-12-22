package dev.froglet.rt;

/** A value whose members it knows itself: a worker, a channel. */
abstract class Native extends Value {
    /** The property {@code name} when {@code arguments} is null, else the method; Members.MISSING for a name it has not. */
    abstract Object member(String name, Object[] arguments);
}
