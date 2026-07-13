package com.frogengine.froglet;

import org.junit.Test;

import static org.junit.Assert.assertEquals;

public final class FrogletIconsTest {
    @Test
    public void fileIconUsesTheJetBrainsLogicalSize() {
        assertEquals(16, FrogletIcons.FILE.getIconWidth());
        assertEquals(16, FrogletIcons.FILE.getIconHeight());
    }
}
