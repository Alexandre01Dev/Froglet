package com.frogengine.froglet.generated;

import org.junit.Test;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

public final class FrogletGeneratedSyntaxTest {
    @Test
    public void exposesGenericExtensionArchitectureWithoutHardcodedAnnotations() {
        assertEquals(java.util.List.of("declarative", "runtime", "compiler", "native"),
            FrogletGeneratedSyntax.EXTENSION_PERMISSION_LEVELS);
        assertEquals("include <qualified.module> as <alias>", FrogletGeneratedSyntax.INCLUDE_ALIAS_SYNTAX);
        assertEquals("use", FrogletGeneratedSyntax.USE_KEYWORD);
        assertTrue(FrogletGeneratedSyntax.ANNOTATION_NAMES.isEmpty());
        assertTrue(FrogletGeneratedSyntax.INTERFACES.keywords().containsAll(
            java.util.List.of("module", "native", "fun", "init", "type", "property", "event", "ref")));
    }

    @Test
    public void exposesNullableTypeContract() {
        assertEquals("?", FrogletGeneratedSyntax.NULLABLE_SUFFIX);
        assertTrue(FrogletGeneratedSyntax.NULLABLE_INITIALIZERS_OPTIONAL);
        assertTrue(FrogletGeneratedSyntax.INVALID_NULLABLE_TYPES.contains("Null?"));
        assertTrue(FrogletGeneratedSyntax.INVALID_NULLABLE_TYPES.contains("T??"));
    }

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
        FrogletGeneratedSyntax.TypeMember add = FrogletGeneratedSyntax.TYPE_MEMBERS.stream()
            .filter(member -> member.type().equals("List") && member.name().equals("add"))
            .findFirst().orElseThrow();
        FrogletGeneratedSyntax.TypeMember removeAt = FrogletGeneratedSyntax.TYPE_MEMBERS.stream()
            .filter(member -> member.type().equals("List") && member.name().equals("removeAt"))
            .findFirst().orElseThrow();
        assertEquals("add(value: T): Void", add.signature());
        assertEquals("removeAt(index: Int): T", removeAt.signature());
        assertTrue(FrogletGeneratedSyntax.COLLECTIONS.iteration());
        assertEquals(java.util.List.of("List", "Map"), FrogletGeneratedSyntax.COLLECTIONS.genericTypes());
        assertTrue(FrogletGeneratedSyntax.COLLECTIONS.recursiveTypeReferences());
        assertTrue(FrogletGeneratedSyntax.COLLECTIONS.listElementInference());
        assertTrue(FrogletGeneratedSyntax.COLLECTIONS.negativeIndexes());
        assertTrue(FrogletGeneratedSyntax.COLLECTIONS.slices());
        assertFalse(FrogletGeneratedSyntax.COLLECTIONS.sliceRealTimeSafe());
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
            "FLET1224", "FLET1225", "FLET1226", "FLET1227", "FLET1228", "FLET1229",
            "FLET1230", "FLET1231", "FLET1233", "FLET1234", "FLET1235", "FLET1237", "FLET1238",
            "FLET1240", "FLET1242", "FLET1243", "FLET1244", "FLET1245", "FLET1409", "FLET1410", "FLET1411",
            "FLET1412", "FLET1413", "FLET1415", "FLET1416", "FLET1417", "FLET1418", "FLET1419",
            "FLET1420", "FLET1421", "FLET1422", "FLET1423", "FLET1424", "FLET1425", "FLET1426",
            "FLET1427", "FLET1428", "FLET1435", "FLET1436", "FLET1437", "FLET1438",
            "FLET2005", "FLET2007", "FLET2008",
            "FLET2504", "FLET2505", "FLET2506", "FLET4005", "FLET4006", "FLET4007",
            "FROGGEN107", "FROGGEN108", "FROGGEN109", "FROGGEN110", "FROGGEN111", "FROGGEN112",
            "FROGGEN113", "FROGGEN114"
        )));
        assertEquals("ref", FrogletGeneratedSyntax.REFERENCES.keyword());
        assertTrue(FrogletGeneratedSyntax.REFERENCES.compoundMemberAndIndexAssignment());
        assertTrue(FrogletGeneratedSyntax.REFERENCES.directWritableNativePropertyAssignment());
        assertTrue(FrogletGeneratedSyntax.REFERENCES.targetKinds().containsAll(
            java.util.List.of("listIndex", "mapIndex")));
        assertTrue(FrogletGeneratedSyntax.CLASSES.equalsHashCodePairRequired());
        assertFalse(FrogletGeneratedSyntax.CLASSES.constFieldInitialization());
        assertTrue(FrogletGeneratedSyntax.CLASSES.readonlyFieldInitialization());
        assertEquals(java.util.List.of("private", "readonly", "static"),
            FrogletGeneratedSyntax.CLASSES.fieldModifiers());
        assertTrue(FrogletGeneratedSyntax.CLASSES.staticMembers());
        assertFalse(FrogletGeneratedSyntax.CLASSES.privateFieldsInGeneratedWrappers());
        assertEquals(java.util.List.of("const", "readonly"),
            FrogletGeneratedSyntax.CLASSES.getterOnlyWrapperModifiers());
        assertTrue(FrogletGeneratedSyntax.CLASSES.inheritance());
        assertTrue(FrogletGeneratedSyntax.CLASSES.singleBaseClass());
        assertEquals("extends", FrogletGeneratedSyntax.CLASSES.extendsKeyword());
        assertTrue(FrogletGeneratedSyntax.CLASSES.interfaces());
        assertTrue(FrogletGeneratedSyntax.CLASSES.interfaceInheritance());
        assertTrue(FrogletGeneratedSyntax.CLASSES.multipleInterfaces());
        assertEquals(":", FrogletGeneratedSyntax.CLASSES.interfaceListSeparator());
        assertTrue(FrogletGeneratedSyntax.CLASSES.abstractClasses());
        assertEquals("abstract", FrogletGeneratedSyntax.CLASSES.abstractMethodKeyword());
        assertTrue(FrogletGeneratedSyntax.CLASSES.dynamicMethodDispatch());
        assertTrue(FrogletGeneratedSyntax.CLASSES.inheritedFieldAccess());
        assertFalse(FrogletGeneratedSyntax.CLASSES.interfaceInstantiation());
        assertFalse(FrogletGeneratedSyntax.CLASSES.abstractClassInstantiation());
        assertTrue(FrogletGeneratedSyntax.TYPE_NAMES.containsAll(java.util.Set.of(
            "Int", "Int8", "Int16", "Int32", "Int64", "Byte", "UInt8", "UInt16", "UInt32", "UInt64",
            "Float", "Float32", "Float64", "Number"
        )));
        assertTrue(FrogletGeneratedSyntax.TYPE_MEMBERS.stream().anyMatch(member ->
            member.type().equals("Sprite") && member.name().equals("x") && member.isWritable()));
        assertEquals(
            java.util.List.of("code", "message", "filePath"),
            FrogletGeneratedSyntax.TYPE_MEMBERS.stream()
                .filter(member -> member.type().equals("Error"))
                .map(FrogletGeneratedSyntax.TypeMember::name)
                .toList()
        );
        assertTrue(FrogletGeneratedSyntax.EVENT_SYMBOLS.stream().anyMatch(event ->
            event.name().equals("runtime.error") && event.signature().equals("runtime.error(error: Error)")));
        assertTrue(FrogletGeneratedSyntax.SNIPPETS.stream().anyMatch(snippet -> snippet.label().equals("for")));
        assertTrue(FrogletGeneratedSyntax.SNIPPETS.stream().anyMatch(snippet ->
            snippet.label().equals("equalshashcode")));
        assertTrue(FrogletGeneratedSyntax.SNIPPETS.stream().anyMatch(snippet ->
            snippet.label().equals("readonlyfield")));
        assertTrue(FrogletGeneratedSyntax.SNIPPETS.stream().anyMatch(snippet ->
            snippet.label().equals("privatefield")));
        assertTrue(FrogletGeneratedSyntax.SNIPPETS.stream().anyMatch(snippet ->
            snippet.label().equals("interface")));
        assertTrue(FrogletGeneratedSyntax.SNIPPETS.stream().anyMatch(snippet ->
            snippet.label().equals("abstractclass")));
        assertTrue(FrogletGeneratedSyntax.SNIPPETS.stream().anyMatch(snippet ->
            snippet.label().equals("abstractfun")));
    }
}
