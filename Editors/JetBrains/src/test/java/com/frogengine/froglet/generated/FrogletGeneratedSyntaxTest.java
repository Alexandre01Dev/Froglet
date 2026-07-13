package com.frogengine.froglet.generated;

import org.junit.Test;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

public final class FrogletGeneratedSyntaxTest {
    @Test
    public void exposesStructuredCoreNativeInterfaces() {
        FrogletGeneratedSyntax.NativeSymbol createSprite = FrogletGeneratedSyntax.NATIVE_SYMBOLS.stream()
            .filter(symbol -> symbol.name().equals("createSprite"))
            .findFirst()
            .orElseThrow();
        FrogletGeneratedSyntax.NativeSymbol setPosition = FrogletGeneratedSyntax.NATIVE_SYMBOLS.stream()
            .filter(symbol -> symbol.name().equals("setPosition"))
            .findFirst()
            .orElseThrow();

        assertEquals(
            "createSprite(x: Number, y: Number, texture?: Any, layer?: Int): Sprite",
            createSprite.signature()
        );
        assertEquals("Sprite", createSprite.returnType());
        assertEquals(4, createSprite.parameters().size());
        assertTrue(createSprite.parameters().get(2).optional());
        assertFalse(createSprite.isVariadic());
        assertEquals("Any", setPosition.parameters().getFirst().type());
    }

    @Test
    public void exposesCollectionAndRangeIterationContracts() {
        assertTrue(FrogletGeneratedSyntax.COLLECTIONS.iteration());
        assertFalse(FrogletGeneratedSyntax.COLLECTIONS.iterationMayAllocate());
        assertTrue(FrogletGeneratedSyntax.COLLECTIONS.iterationRealTimeSafe());
        assertTrue(FrogletGeneratedSyntax.COLLECTIONS.rangeIteration());
        assertEquals("Int", FrogletGeneratedSyntax.COLLECTIONS.rangeItemType());
        assertTrue(FrogletGeneratedSyntax.COLLECTIONS.rangeNegativeStep());
        assertFalse(FrogletGeneratedSyntax.COLLECTIONS.rangeZeroStepAllowed());
        assertEquals("step", FrogletGeneratedSyntax.COLLECTIONS.contextualStepIdentifier());
        assertFalse(FrogletGeneratedSyntax.COLLECTIONS.stepGloballyReserved());
        assertTrue(FrogletGeneratedSyntax.COLLECTIONS.loopControl());
        assertEquals("innermostLoopExit", FrogletGeneratedSyntax.COLLECTIONS.breakTarget());
        assertEquals("condition", FrogletGeneratedSyntax.COLLECTIONS.whileContinueTarget());
        assertEquals("increment", FrogletGeneratedSyntax.COLLECTIONS.collectionForContinueTarget());
        assertEquals("increment", FrogletGeneratedSyntax.COLLECTIONS.rangeForContinueTarget());

        java.util.Set<String> codes = FrogletGeneratedSyntax.DIAGNOSTICS.stream()
            .map(FrogletGeneratedSyntax.DiagnosticInfo::code)
            .collect(java.util.stream.Collectors.toSet());
        assertTrue(codes.containsAll(java.util.Set.of(
            "FLET1102", "FLET1206", "FLET1219", "FLET1220", "FLET1221", "FLET1222", "FLET1223",
            "FLET1224", "FLET2005",
            "FLET2504", "FLET2505", "FLET4005", "FLET4006", "FLET4007"
        )));
    }
}
