package com.frogengine.froglet.modules;

import org.junit.Test;

import java.util.List;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertNull;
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

    @Test
    public void recognizesExactGroupedAndWildcardImportedSymbols() {
        String source = """
            import game.math.{isOdd, isEven};
            import core.*;
            """;

        assertTrue(FrogletModuleResolver.importsQualifiedSymbol(source, "game.math.isOdd"));
        assertTrue(FrogletModuleResolver.importsQualifiedSymbol(source, "core.createSprite"));
        assertFalse(FrogletModuleResolver.importsQualifiedSymbol(source, "game.math.clamp"));
    }

    @Test
    public void parsesGlobalAndAliasedIncludesWithoutTreatingAliasAsAPathSegment() {
        List<FrogletModuleResolver.IncludeSpec> includes = FrogletModuleResolver.parseIncludes("""
            include game.math;
            include game.math as math;
            include std as standard
            """);

        assertEquals(3, includes.size());
        assertEquals("game.math", includes.get(0).moduleName());
        assertNull(includes.get(0).alias());
        assertEquals("math", includes.get(1).alias());
        assertEquals(List.of("game", "math"), includes.get(1).moduleSegments());
        assertEquals("standard", includes.get(2).alias());
    }

    @Test
    public void createsOneExactAutoImportWhileKeepingStdGlobal() {
        String source = "import game.math.isOdd;\n\ncreateSpr";
        FrogletModuleResolver.AutoImportEdit edit = FrogletModuleResolver.autoImportEdit(
            source,
            "core.createSprite"
        );

        assertEquals(source.indexOf('\n') + 1, edit.offset());
        assertEquals("import core.createSprite;\n", edit.text());
        assertNull(FrogletModuleResolver.autoImportEdit(source, "game.math.isOdd"));
        assertNull(FrogletModuleResolver.autoImportEdit(source, "std.print"));
    }
}
