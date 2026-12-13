package greet;

import com.acme.greet.Greet;

/** Calls the same Froglet library from Java; which engine answers depends on frog build --engine. */
public final class Main {
    public static void main(String[] args) {
        System.out.println(Greet.hello("Ada"));
        System.out.println(Greet.batch());
    }
}
