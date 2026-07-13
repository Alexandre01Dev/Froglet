package com.frogengine.froglet.classes;

import org.junit.Test;

import java.util.List;

import static org.junit.Assert.assertEquals;

public final class FrogletConstructorCallScannerTest {
    @Test
    public void balancesNestedCallsAndIgnoresStringAndCommentPunctuation() {
        List<FrogletConstructorCallScanner.Call> calls = FrogletConstructorCallScanner.findCalls("""
            Player player = Player("last, first", createPoint(1, 2), /* ), ignored */ 3);
            """, "Player");

        assertEquals(1, calls.size());
        assertEquals(3, calls.getFirst().arguments().size());
        assertEquals("\"last, first\"", calls.getFirst().arguments().getFirst().text());
        assertEquals("createPoint(1, 2)", calls.getFirst().arguments().get(1).text());
    }

    @Test
    public void ignoresFunctionDeclarationsStringsAndCommentOnlyArguments() {
        List<FrogletConstructorCallScanner.Call> calls = FrogletConstructorCallScanner.findCalls("""
            fun Player(value: Int) { print("Player(1, 2)"); }
            Player(/* no arguments */);
            """, "Player");

        assertEquals(1, calls.size());
        assertEquals(List.of(), calls.getFirst().arguments());
    }
}
