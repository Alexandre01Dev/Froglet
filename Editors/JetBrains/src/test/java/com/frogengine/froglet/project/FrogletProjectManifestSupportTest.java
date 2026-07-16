package com.frogengine.froglet.project;

import org.junit.Test;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

public final class FrogletProjectManifestSupportTest {
    @Test
    public void parsesIncludesCommentsOptionalSemicolonsAndDiagnostics() {
        FrogletProjectManifestSupport.Result result = FrogletProjectManifestSupport.parse("""
            # project modules
            include std
            include core;
            include core
            include missing
            """, null);

        assertEquals(java.util.List.of("std", "core", "missing"), result.autoIncludes());
        assertEquals(java.util.List.of("FLET1502", "FLET1504"),
            result.issues().stream().map(FrogletProjectManifestSupport.Issue::code).toList());
    }

    @Test
    public void recognizesQualifiedPerFileExclusions() {
        assertTrue(FrogletProjectManifestSupport.isExcluded("exclude vendor.audio;", "vendor.audio"));
    }

    @Test
    public void parsesOneStartupTargetAndAcceptsAllTargetShapes() {
        FrogletProjectManifestSupport.Result result = FrogletProjectManifestSupport.parse("""
            include std
            startup Scripts/Game.flet function main
            """, null);

        assertTrue(result.issues().isEmpty());
        assertTrue(result.startup() != null);
        assertEquals("Scripts/Game.flet", result.startup().relativePath());
        assertEquals("function", result.startup().targetKind());
        assertEquals("main", result.startup().target());
    }

    @Test
    public void reportsDuplicateAndInvalidStartupDeclarations() {
        FrogletProjectManifestSupport.Result result = FrogletProjectManifestSupport.parse("""
            startup ../Escape.flet event game.start
            startup Scripts/Game.flet root
            startup Scripts/Game.flet event game.start
            """, null);

        assertEquals(java.util.List.of("FLET1505", "FLET1506"),
            result.issues().stream().map(FrogletProjectManifestSupport.Issue::code).toList());
    }
}
