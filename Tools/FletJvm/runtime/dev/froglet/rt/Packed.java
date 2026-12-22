package dev.froglet.rt;

/** A record or an enum of a library compiled for the machine, which the class that frog writes for it can write as bytes. */
public interface Packed {
    void $write(Wire to);
}
