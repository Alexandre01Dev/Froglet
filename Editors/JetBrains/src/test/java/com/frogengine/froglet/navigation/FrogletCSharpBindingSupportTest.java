package com.frogengine.froglet.navigation;

import org.junit.Test;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;

public final class FrogletCSharpBindingSupportTest {
    @Test
    public void mapsExportedDeclarationsToGeneratorNames() {
        assertEquals("PlayerFlet", FrogletCSharpBindingSupport.wrapperName("Player"));
        assertEquals("GetPlayer", FrogletCSharpBindingSupport.globalGetterName("player"));
        assertEquals("GetGameTitle", FrogletCSharpBindingSupport.globalGetterName("gameTitle"));
        assertFalse(com.frogengine.froglet.generated.FrogletGeneratedSyntax.CLASSES
            .generatedMethodsRealTimeCertified());
    }
}
