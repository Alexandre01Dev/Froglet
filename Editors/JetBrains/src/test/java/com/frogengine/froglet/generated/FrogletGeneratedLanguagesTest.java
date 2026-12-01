package com.frogengine.froglet.generated;

import org.junit.Test;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNull;
import static org.junit.Assert.assertTrue;

/** The files the LSP client hands froglet-lsp, generated from Editors/Languages, and the id each is opened with. */
public final class FrogletGeneratedLanguagesTest {
    @Test
    public void servesEveryAnalysedLanguageOfTheRegistry() {
        assertEquals("froglet", FrogletGeneratedLanguages.languageId("main.flet"));
        assertEquals("froglet-interface", FrogletGeneratedLanguages.languageId("std.fleti"));
        assertEquals("fletx", FrogletGeneratedLanguages.languageId("Card.fletx"));
        assertEquals("moss", FrogletGeneratedLanguages.languageId("app.moss"));
    }

    @Test
    public void aVariantIsServedUnderItsBaseLanguage() {
        assertEquals("froglet", FrogletGeneratedLanguages.languageId("logic.web.flet"));
        assertEquals("froglet", FrogletGeneratedLanguages.languageId("Row.mobile.flet"));
        assertEquals("fletx", FrogletGeneratedLanguages.languageId("Card.web.fletx"));
        assertEquals("froglet", FrogletGeneratedLanguages.languageId("MAIN.FLET"));
    }

    @Test
    public void filesTheServerDoesNotAnalyseAreNotHandedToIt() {
        assertFalse(FrogletGeneratedLanguages.isServed("froglet.fletproj"));
        assertFalse(FrogletGeneratedLanguages.isServed("notes.txt"));
        assertFalse(FrogletGeneratedLanguages.isServed(".flet"));
        assertNull(FrogletGeneratedLanguages.languageId("scene.frogscene"));
        assertTrue(FrogletGeneratedLanguages.isServed("a.flet"));
    }
}
