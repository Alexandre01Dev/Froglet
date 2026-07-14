package com.frogengine.froglet.collections;

import org.junit.Test;

import java.util.List;
import java.util.Map;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

public final class FrogletCollectionIterationAnalyzerTest {
    @Test
    public void acceptsEveryConcreteIntegerTypeInRangeBoundsAndSteps() {
        String source = """
            for (a in first..last step amount) { }
            for (b in small..large step unsignedAmount) { }
            """;

        assertTrue(FrogletCollectionIterationAnalyzer.analyze(source, Map.of(
            "first", "Int8",
            "last", "UInt16",
            "amount", "Int32",
            "small", "UInt32",
            "large", "Int64",
            "unsignedAmount", "UInt64"
        )).isEmpty());
    }

    @Test
    public void rejectsOnlyStaticallyKnownNonCollections() {
        List<FrogletCollectionIterationAnalyzer.Issue> literalIssues =
            FrogletCollectionIterationAnalyzer.analyze("for (item in 42) { }", Map.of());
        assertEquals(List.of("FLET1219"), literalIssues.stream().map(
            FrogletCollectionIterationAnalyzer.Issue::code).toList());

        List<FrogletCollectionIterationAnalyzer.Issue> typedIssues =
            FrogletCollectionIterationAnalyzer.analyze(
                "for (item in title) { }",
                Map.of("title", "String")
            );
        assertEquals(List.of("FLET1219"), typedIssues.stream().map(
            FrogletCollectionIterationAnalyzer.Issue::code).toList());

        assertTrue(FrogletCollectionIterationAnalyzer.analyze(
            "for (item in dynamicValue) { }", Map.of()).isEmpty());
        assertTrue(FrogletCollectionIterationAnalyzer.analyze(
            "for (item in [1, 2]) { }", Map.of()).isEmpty());
        assertTrue(FrogletCollectionIterationAnalyzer.analyze(
            "for (key in {frog: 1}) { }", Map.of()).isEmpty());
    }

    @Test
    public void reportsDirectMutationOfTheIteratedCollection() {
        String source = """
            for (item in inventory) {
                inventory.add("coin");
                inventory[0] = item;
            }
            for (key in scores) {
                scores.set(key, 2);
            }
            """;

        List<FrogletCollectionIterationAnalyzer.Issue> issues =
            FrogletCollectionIterationAnalyzer.analyze(
                source,
                Map.of("inventory", "List", "scores", "Map")
            );

        assertEquals(List.of("FLET2504", "FLET2504", "FLET2504"), issues.stream().map(
            FrogletCollectionIterationAnalyzer.Issue::code).toList());
    }

    @Test
    public void avoidsSpeculativeMutationWarnings() {
        String source = """
            for (item in inventory) {
                inventory.contains(item);
                other.add(item);
            }
            for (item in dynamicCollection) {
                dynamicCollection.clear();
            }
            for (item in inventory) {
                List inventory = [];
                inventory.clear();
            }
            """;

        List<FrogletCollectionIterationAnalyzer.Issue> issues =
            FrogletCollectionIterationAnalyzer.analyze(source, Map.of("inventory", "List"));

        assertTrue(issues.isEmpty());
    }

    @Test
    public void validatesStaticRangePartsAndZeroStep() {
        String source = """
            for (a in 0.5..3) { }
            for (b in 0..3.5) { }
            for (c in 0..3 step 1.5) { }
            for (d in 0..3 step 0) { }
            """;

        List<FrogletCollectionIterationAnalyzer.Issue> issues =
            FrogletCollectionIterationAnalyzer.analyze(source, Map.of());

        assertEquals(
            List.of("FLET1220", "FLET1220", "FLET1220", "FLET1221"),
            issues.stream().map(FrogletCollectionIterationAnalyzer.Issue::code).toList()
        );
    }

    @Test
    public void acceptsCanonicalLengthNegativeStepAndOrdinaryStepIdentifiers() {
        String source = """
            for (index in 0..items.length) { }
            for (index in 10..0 step -2) { }
            for (index in 0..1 + step + 2) { }
            """;

        List<FrogletCollectionIterationAnalyzer.Issue> issues =
            FrogletCollectionIterationAnalyzer.analyze(
                source,
                Map.of("items", "List", "step", "Int")
            );

        assertTrue(issues.isEmpty());
    }

    @Test
    public void preservesAllContextualStepExpressionForms() {
        String source = """
            for (a in 0..3 step +2) { }
            for (b in 3..0 step-2) { }
            for (c in 0..3 step(+2)) { }
            for (d in 0..3 step -0) { }
            for (e in 0..3 step 0) { }
            """;

        List<FrogletCollectionIterationAnalyzer.Issue> issues =
            FrogletCollectionIterationAnalyzer.analyze(source, Map.of());

        assertEquals(List.of("FLET1221"), issues.stream().map(
            FrogletCollectionIterationAnalyzer.Issue::code).toList());
        assertEquals("0", source.substring(
            issues.getFirst().range().getStartOffset(),
            issues.getFirst().range().getEndOffset()
        ));
    }
}
