package com.frogengine.froglet.generation;

import org.junit.Test;

import java.util.List;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

public final class FrogletClassGenerationSupportTest {
    @Test
    public void generatesFieldAwareConstructorAndValidValueHooks() {
        var candidates = FrogletClassGenerationSupport.candidates(
            "Player",
            List.of(
                new FrogletClassGenerationSupport.Field("name", "String"),
                new FrogletClassGenerationSupport.Field("x", "Float")
            ),
            false,
            List.of()
        );

        assertTrue(candidates.getFirst().text().contains("init(name: String, x: Float)"));
        assertTrue(candidates.getFirst().text().contains("this.name = name;"));
        assertTrue(candidates.stream().anyMatch(candidate -> candidate.text().contains(
            "fun equals(other: Player): Bool")));
        assertTrue(candidates.stream().anyMatch(candidate -> candidate.text().contains(
            "return true;")));
        assertFalse(candidates.stream().anyMatch(candidate -> candidate.text().contains(
            "this.name == other.name")));
        assertTrue(candidates.stream().filter(candidate -> candidate.text().contains("fun equals"))
            .allMatch(candidate -> candidate.text().contains("fun hashCode")));
        assertTrue(candidates.stream().anyMatch(candidate -> candidate.label().startsWith("All missing")));
    }

    @Test
    public void suppressesMembersThatAlreadyExist() {
        var candidates = FrogletClassGenerationSupport.candidates(
            "Counter", List.of(), true, List.of("toString", "equals", "hashCode")
        );

        assertTrue(candidates.isEmpty());
    }

    @Test
    public void repairsAnIncompleteEqualityPairWithoutDuplicatingTheExistingHook() {
        var candidates = FrogletClassGenerationSupport.candidates(
            "Counter", List.of(), true, List.of("equals", "toString")
        );

        assertEquals(List.of("Missing hashCode companion"), candidates.stream()
            .map(FrogletClassGenerationSupport.Candidate::label).toList());
        assertFalse(candidates.getFirst().text().contains("fun equals"));
    }

    @Test
    public void excludesStaticMembersFromInstanceGeneration() {
        var candidates = FrogletClassGenerationSupport.candidates(
            "Counter", List.of(new FrogletClassGenerationSupport.Field("value", "Int")), true,
            List.of("next")
        );
        assertTrue(candidates.stream().noneMatch(candidate -> candidate.text().contains("value")));
    }
}
