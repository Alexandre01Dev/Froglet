package com.frogengine.froglet.control;

import org.junit.Test;

import java.util.List;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

public final class FrogletLoopControlAnalyzerTest {
    @Test
    public void acceptsControlInWhileCollectionAndRangeLoops() {
        String source = """
            while (true) {
                continue;
                break;
            }
            for (item in items) {
                continue;
                break;
            }
            for (index in 0..items.length) {
                continue;
                break;
            }
            """;

        assertTrue(FrogletLoopControlAnalyzer.analyze(source).isEmpty());
    }

    @Test
    public void rejectsControlAtTopLevelAndAcrossFunctionBoundaries() {
        String source = """
            break;
            continue;
            fun invalid() {
                break;
                continue;
            }
            while (true) {
                fun stillInvalid() {
                    break;
                    continue;
                }
            }
            """;

        List<String> codes = FrogletLoopControlAnalyzer.analyze(source).stream()
            .map(FrogletLoopControlAnalyzer.Issue::code)
            .toList();

        assertEquals(
            List.of("FLET1222", "FLET1223", "FLET1222", "FLET1223", "FLET1222", "FLET1223"),
            codes
        );
    }

    @Test
    public void acceptsNestedLoopsAndTargetsTheNearestActiveLoop() {
        String source = """
            while (outerCondition) {
                for (item in items) {
                    if (skip) { continue; }
                    for (index in 0..3) {
                        if (done) { break; }
                    }
                    break;
                }
                continue;
            }
            """;

        assertTrue(FrogletLoopControlAnalyzer.analyze(source).isEmpty());
    }

    @Test
    public void ignoresKeywordTextInCommentsAndStrings() {
        String source = "print(\"break continue\"); // break\n/* continue */";

        assertTrue(FrogletLoopControlAnalyzer.analyze(source).isEmpty());
    }
}
