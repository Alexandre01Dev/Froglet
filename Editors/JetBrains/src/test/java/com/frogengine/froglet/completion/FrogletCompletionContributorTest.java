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

    @Test
    public void inheritanceHeadersUseNominalTypeCompletion() {
        assertTrue(FrogletCompletionContributor.isDefiniteTypePosition("class Frog extends Ent"));
        assertTrue(FrogletCompletionContributor.isDefiniteTypePosition("class Frog : Named, Upd"));
        assertTrue(FrogletCompletionContributor.isDefiniteTypePosition("interface Named : Tag"));
        assertTrue(FrogletCompletionContributor.inheritanceTypePosition("class Frog extends Ent").equals("base"));
        assertTrue(FrogletCompletionContributor.inheritanceTypePosition("class Frog : Named, Upd")
            .equals("interface"));
        assertTrue(FrogletCompletionContributor.isDefiniteTypePosition("var frog: models.Player"));
        assertTrue(FrogletCompletionContributor.inheritanceTypePosition("class Frog extends models.Entity")
            .equals("base"));
    }

    @Test
    public void recognizesSuperMemberCompletionInsideMethodExpressions() {
        assertTrue(FrogletCompletionContributor.isSuperMemberPosition("super."));
        assertTrue(FrogletCompletionContributor.isSuperMemberPosition("return super.describe"));
        assertFalse(FrogletCompletionContributor.isSuperMemberPosition("super"));
    }

    @Test
    public void keepsDeclarationTemplatesInGenerateInsteadOfBasicCompletion() {
        assertTrue(FrogletCompletionContributor.isDeclarationSnippet("class"));
        assertTrue(FrogletCompletionContributor.isDeclarationSnippet("abstractclass"));
        assertTrue(FrogletCompletionContributor.isDeclarationSnippet("interface"));
        assertTrue(FrogletCompletionContributor.isDeclarationSnippet("fun"));
        assertFalse(FrogletCompletionContributor.isDeclarationSnippet("for"));
        assertFalse(FrogletCompletionContributor.isDeclarationSnippet("if"));
    }
}
