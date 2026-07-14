package com.frogengine.froglet.completion;

import org.junit.Test;

import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

public final class FrogletCompletionContributorTest {
    @Test
    public void rootCallPrefixKeepsExpressionAndTypeFirstCompletionOpen() {
        assertTrue(FrogletCompletionContributor.isPossibleTypeFirstPosition("\npri"));
        assertFalse(FrogletCompletionContributor.isDefiniteTypePosition("\npri"));
    }

    @Test
    public void nameFirstAnnotationIsAnUnambiguousTypePosition() {
        assertTrue(FrogletCompletionContributor.isDefiniteTypePosition("var player: Spr"));
        assertTrue(FrogletCompletionContributor.isDefiniteTypePosition("var alpha: UInt"));
        assertTrue(FrogletCompletionContributor.isDefiniteTypePosition("var values: List<In"));
        assertTrue(FrogletCompletionContributor.isDefiniteTypePosition("List<List<Str"));
    }
}
