package org.example.tiny;

import org.example.small.Numbers;

public final class Words {
    private Words() {}

    public static String shout(String text) {
        return text.toUpperCase() + "!";
    }

    public static int twice(int n) {
        return Numbers.twice(n);
    }
}
