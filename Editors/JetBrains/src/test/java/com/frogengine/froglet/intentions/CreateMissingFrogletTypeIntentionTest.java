package com.frogengine.froglet.intentions;

import org.junit.Test;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNotNull;
import static org.junit.Assert.assertTrue;

public final class CreateMissingFrogletTypeIntentionTest {
    @Test
    public void findsMissingBaseClassAtExtendsType() {
        String source = "class Player extends Entity { }";
        int offset = source.indexOf("Entity") + 2;

        CreateMissingFrogletTypeIntention.TypeRequest request =
            CreateMissingFrogletTypeIntention.findRequest(source, offset);

        assertNotNull(request);
        assertEquals("Entity", request.name());
        assertFalse(request.interfaceType());
    }

    @Test
    public void findsMissingInterfaceAtClassImplementationList() {
        String source = "class Player : Movable, Renderable { }";
        int offset = source.indexOf("Renderable") + 4;

        CreateMissingFrogletTypeIntention.TypeRequest request =
            CreateMissingFrogletTypeIntention.findRequest(source, offset);

        assertNotNull(request);
        assertEquals("Renderable", request.name());
        assertTrue(request.interfaceType());
    }

    @Test
    public void ignoresUnrelatedIdentifiers() {
        assertFalse(CreateMissingFrogletTypeIntention.findRequest(
            "class Player { fun move() { var value = 1; } }",
            10
        ) != null);
    }
}
