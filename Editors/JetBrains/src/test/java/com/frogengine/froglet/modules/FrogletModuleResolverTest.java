package com.frogengine.froglet.modules;

import org.junit.Test;

import java.util.List;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

public final class FrogletModuleResolverTest {
    @Test
    public void parsesQualifiedAndNestedImportsWithCompilerScopeDepth() {
        List<FrogletModuleResolver.ImportSpec> imports = FrogletModuleResolver.parseImports("""
            import game.math.isOdd;
            fun nested() { import core.createSprite; }
            """);

        assertEquals(2, imports.size());
        assertEquals("game.math.isOdd", imports.get(0).qualifiedName());
        assertEquals("isOdd", imports.get(0).importedName());
        assertEquals(0, imports.get(0).braceDepth());
        assertEquals("core.createSprite", imports.get(1).qualifiedName());
        assertEquals(1, imports.get(1).braceDepth());
    }

    @Test
    public void completesOnlyExactGeneratedNativeImportSegments() {
        List<FrogletModuleResolver.CompletionCandidate> root =
            FrogletModuleResolver.nativeCompletionCandidates(List.of());
        List<FrogletModuleResolver.CompletionCandidate> core =
            FrogletModuleResolver.nativeCompletionCandidates(List.of("core"));

        assertTrue(root.stream().anyMatch(candidate -> candidate.lookup().equals("core")));
        assertTrue(root.stream().anyMatch(candidate -> candidate.lookup().equals("std")));
        assertTrue(core.stream().anyMatch(candidate -> candidate.lookup().equals("createSprite")));
        assertTrue(core.stream().noneMatch(candidate -> candidate.lookup().equals("move")));
    }

    @Test
    public void parsesGroupedWildcardAndEmptyGroupedImports() {
        List<FrogletModuleResolver.ImportSpec> imports = FrogletModuleResolver.parseImports("""
            import game.math.{isOdd, isEven};
            import core.*;
            import game.empty.{};
            """);

        assertEquals(3, imports.size());
        assertEquals(List.of("game", "math"), imports.get(0).moduleSegments());
        assertEquals(List.of("isOdd", "isEven"), imports.get(0).importedNames());
        assertTrue(imports.get(0).grouped());
        assertTrue(imports.get(1).wildcard());
        assertEquals(List.of("core"), imports.get(1).moduleSegments());
        assertTrue(imports.get(2).grouped());
        assertTrue(imports.get(2).importedNames().isEmpty());
    }
}
