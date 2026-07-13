package com.frogengine.froglet.classes;

import org.junit.Test;

import java.util.Map;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

public final class FrogletClassValueMethodTest {
    @Test
    public void acceptsExactClassAwareValueMethodSignatures() {
        var issues = FrogletClassAnnotator.valueMethodIssues("Player", Map.of(
            "toString", "fun toString(): String",
            "equals", "fun equals(other: Player): Bool",
            "hashCode", "fun hashCode(): Int"
        ));

        assertTrue(issues.isEmpty());
    }

    @Test
    public void rejectsInvalidSignaturesAndUnpairedEqualityHooks() {
        var issues = FrogletClassAnnotator.valueMethodIssues("Player", Map.of(
            "toString", "fun toString(): Int",
            "equals", "fun equals(ref other: Player): Bool"
        ));

        assertEquals(
            java.util.Set.of("FLET1409", "FLET1410"),
            issues.stream().map(FrogletClassAnnotator.ValueMethodIssue::code)
                .collect(java.util.stream.Collectors.toSet())
        );
    }
}
