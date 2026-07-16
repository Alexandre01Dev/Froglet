package com.frogengine.froglet.completion;

import org.junit.Test;

import java.util.List;
import java.util.Map;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

public final class FrogletSymbolScannerTest {
    @Test
    public void findsForwardFunctionsAndVisibleValues() {
        String source = """
            var global = 1;
            fun calculate(value) {
                var local = value + global;
                pri
            }
            fun later(other) { return other; }
            """;
        int caret = source.lastIndexOf("pri") + 3;

        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, caret);

        assertEquals("calculate(value: Any): Any", symbols.functions().get("calculate").signature());
        assertEquals("later(other: Any): Any", symbols.functions().get("later").signature());
        assertTrue(symbols.visibleValues().containsKey("global"));
        assertTrue(symbols.visibleValues().containsKey("value"));
        assertTrue(symbols.visibleValues().containsKey("local"));
    }

    @Test
    public void removesValuesAfterLeavingTheirBlock() {
        String source = "if (true) { var hidden = 1; }\nvar visible = 2;\npri";
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, source.length());

        assertFalse(symbols.visibleValues().containsKey("hidden"));
        assertEquals("Int", symbols.visibleValues().get("visible").typeName());
    }

    @Test
    public void excludesUnsupportedNestedFunctions() {
        String source = "fun outer() { fun nested() { return 1; } }\npri";
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, source.indexOf("key }") + 3);

        assertTrue(symbols.functions().containsKey("outer"));
        assertFalse(symbols.functions().containsKey("nested"));
    }

    @Test
    public void preservesTypedDeclarationsAndDynamicAny() {
        String source = """
            fun isOdd(value: Int): Bool { return false; }
            fun inspect(value) { return value; }
            var player: Sprite = createSprite(0, 0);
            var title = "Froglet";
            pri
            """;
        int caret = source.lastIndexOf("pri") + 3;
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, caret);

        assertEquals("isOdd(value: Int): Bool", symbols.functions().get("isOdd").signature());
        assertEquals("inspect(value: Any): Any", symbols.functions().get("inspect").signature());
        assertEquals("Sprite", symbols.visibleValues().get("player").typeName());
        assertTrue(symbols.visibleValues().get("player").declaredType());
        assertEquals("String", symbols.visibleValues().get("title").typeName());
    }

    @Test
    public void infersReceiversAndRealTimeContext() {
        String source = """
            var player: Sprite = createSprite(0, 0);
            on game.update(dt: Float) {
                player.
            }
            """;
        int caret = source.indexOf("player.") + "player.".length();
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, caret);

        assertEquals("Sprite", FrogletSymbolScanner.inferReceiverType(source, caret, symbols));
        assertTrue(symbols.realTimeContext());

        String chain = "\" frog \".trim().";
        FrogletSymbolScanner.Symbols chainSymbols = FrogletSymbolScanner.scan(chain, chain.length());
        assertEquals("String", FrogletSymbolScanner.inferReceiverType(chain, chain.length(), chainSymbols));
    }

    @Test
    public void preservesImportedReturnTypesForMemberCompletion() {
        String source = "var title = importedTitle();\ntitle.";
        FrogletSymbolScanner.FunctionSymbol imported = new FrogletSymbolScanner.FunctionSymbol(
            "importedTitle",
            List.of(),
            "String",
            "importedTitle(): String"
        );

        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(
            source,
            source.length(),
            Map.of(imported.name(), imported)
        );

        assertEquals("String", symbols.visibleValues().get("title").typeName());
        assertEquals("String", FrogletSymbolScanner.inferReceiverType(source, source.length(), symbols));
    }

    @Test
    public void infersClassInstancesFromConstructorMetadata() {
        String source = "var counter = Counter();\ncounter.";
        FrogletSymbolScanner.FunctionSymbol constructor = new FrogletSymbolScanner.FunctionSymbol(
            "Counter",
            List.of(),
            "Counter",
            "Counter(): Counter"
        );

        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(
            source,
            source.length(),
            Map.of(constructor.name(), constructor)
        );

        assertEquals("Counter", symbols.visibleValues().get("counter").typeName());
        assertEquals("Counter", FrogletSymbolScanner.inferReceiverType(source, source.length(), symbols));
    }

    @Test
    public void propagatesMapAndOptionalGenericContracts() {
        String source = "Map<String, Int> scores = Map<String, Int>();\n" +
            "Optional<Int> maybe = Optional<Int>(3);\n" +
            "var score = scores[\"frog\"];\n" +
            "var fallback = maybe.orElse(4);\n" +
            "for (key in scores) { key }";
        int caret = source.indexOf("key }") + 3;
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, caret);

        assertEquals("Map<String, Int>", symbols.visibleValues().get("scores").typeName());
        assertEquals("Optional<Int>", symbols.visibleValues().get("maybe").typeName());
        assertEquals("Int", symbols.visibleValues().get("score").typeName());
        assertEquals("Int", symbols.visibleValues().get("fallback").typeName());
        assertEquals("String", symbols.visibleValues().get("key").typeName());
    }

    @Test
    public void preservesAllTypeFirstVariableLayouts() {
        String source = """
            Sprite player = createSprite(1, 2);
            var Sprite enemy = createSprite(3, 4);
            const Sprite mainCharacter = player;
            UnknownType dynamicContract = null;
            pri
            """;

        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, source.length());

        assertEquals("Sprite", symbols.visibleValues().get("player").typeName());
        assertEquals("Sprite", symbols.visibleValues().get("enemy").typeName());
        assertEquals("Sprite", symbols.visibleValues().get("mainCharacter").typeName());
        assertEquals("UnknownType", symbols.visibleValues().get("dynamicContract").typeName());
        assertTrue(symbols.visibleValues().values().stream().allMatch(
            FrogletSymbolScanner.ValueSymbol::declaredType
        ));
    }

    @Test
    public void infersConcreteNumericArithmeticUsingCompilerPromotionRules() {
        String source = """
            Int8 small = 1;
            Int16 medium = 2;
            UInt16 channel = 3;
            UInt32 mask = 4;
            Float32 delta = 0.5;
            Int64 wide = 5;
            var signed = small + medium;
            var unsigned = channel + channel;
            var mixed = medium + mask;
            var decimal = delta + medium;
            var precise = delta + wide;
            var values = [small, medium];
            marker
            """;

        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, source.indexOf("marker"));

        assertEquals("Int32", symbols.visibleValues().get("signed").typeName());
        assertEquals("UInt32", symbols.visibleValues().get("unsigned").typeName());
        assertEquals("Int64", symbols.visibleValues().get("mixed").typeName());
        assertEquals("Float32", symbols.visibleValues().get("decimal").typeName());
        assertEquals("Float64", symbols.visibleValues().get("precise").typeName());
        assertEquals("List<Int32>", symbols.visibleValues().get("values").typeName());
    }

    @Test
    public void preservesTypeFirstFieldsInsideClassScope() {
        String source = """
            class Counter {
                Int value = 0;
                var Int step = 1;
                const Int minimum = 0;
                fun read(): Int {
                    val
                }
            }
            """;
        int caret = source.lastIndexOf("val") + 3;

        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, caret);

        assertEquals("Int", symbols.visibleValues().get("value").typeName());
        assertEquals("Int", symbols.visibleValues().get("step").typeName());
        assertEquals("Int", symbols.visibleValues().get("minimum").typeName());
    }

    @Test
    public void exposesTypedAndDynamicConstructorParametersInsideInit() {
        String source = """
            class Player {
                init(name: String, payload) {
                    pay
                }
            }
            """;
        int caret = source.lastIndexOf("pay") + 3;

        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, caret);

        assertEquals("String", symbols.visibleValues().get("name").typeName());
        assertEquals("Any", symbols.visibleValues().get("payload").typeName());
    }

    @Test
    public void preservesRefParametersAndInfersAliasTargetTypes() {
        String source = """
            fun addTen(ref value: Int): Void {
                Sprite player = createSprite(0, 0);
                ref x = player.x;
                ref var alias = value;
                ali
            }
            """;
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, source.lastIndexOf("ali") + 3);

        assertTrue(symbols.functions().get("addTen").parameters().getFirst().reference());
        assertEquals("addTen(ref value: Int): Void", symbols.functions().get("addTen").signature());
        assertEquals("Float", symbols.visibleValues().get("x").typeName());
        assertTrue(symbols.visibleValues().get("x").reference());
        assertEquals("Int", symbols.visibleValues().get("alias").typeName());
    }

    @Test
    public void infersListAndMapLiteralReceiverTypes() {
        String listSource = "var values = [1, 2];\nvalues.";
        FrogletSymbolScanner.Symbols listSymbols = FrogletSymbolScanner.scan(listSource, listSource.length());
        assertEquals("List<Int>", listSymbols.visibleValues().get("values").typeName());
        assertEquals(
            "List<Int>",
            FrogletSymbolScanner.inferReceiverType(listSource, listSource.length(), listSymbols)
        );

        String mapSource = "var scores = {frog: 1};\nscores.";
        FrogletSymbolScanner.Symbols mapSymbols = FrogletSymbolScanner.scan(mapSource, mapSource.length());
        assertEquals("Map", mapSymbols.visibleValues().get("scores").typeName());
    }

    @Test
    public void infersTheElementContractOfGenericEmptyListConstruction() {
        String source = "var values = List<Int?>();\nvalues.";
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, source.length());

        assertEquals("List<Int?>", symbols.visibleValues().get("values").typeName());
        assertEquals("List<Int?>", FrogletSymbolScanner.inferReceiverType(source, source.length(), symbols));
    }

    @Test
    public void scopesUsingResourcesToTheirCleanupBlock() {
        String source = "using Resource resource = Resource() { resource. }\nresource";
        int insideCaret = source.indexOf("resource. }") + "resource.".length();
        FrogletSymbolScanner.Symbols inside = FrogletSymbolScanner.scan(source, insideCaret);
        FrogletSymbolScanner.Symbols outside = FrogletSymbolScanner.scan(source, source.length());

        assertEquals("Resource", inside.visibleValues().get("resource").typeName());
        assertTrue(inside.visibleValues().get("resource").usingResource());
        assertFalse(outside.visibleValues().containsKey("resource"));
    }

    @Test
    public void scopesCollectionIterationItemsToTheirLoopBodies() {
        String source = """
            List inventory = ["key"];
            for (item in inventory) {
                ite
            }
            outside
            """;
        int insideCaret = source.lastIndexOf("ite") + 3;
        FrogletSymbolScanner.Symbols inside = FrogletSymbolScanner.scan(source, insideCaret);

        assertEquals("String", inside.visibleValues().get("item").typeName());
        assertTrue(inside.visibleValues().get("item").declaredType());
        assertEquals("List<String>", inside.visibleValues().get("inventory").typeName());

        FrogletSymbolScanner.Symbols outside = FrogletSymbolScanner.scan(source, source.length());
        assertFalse(outside.visibleValues().containsKey("item"));
    }

    @Test
    public void keepsOuterLoopItemsVisibleInsideNestedLoopBodies() {
        String source = """
            List rows = [];
            Map columns = {};
            for (row in rows) {
                for (column in columns) {
                    marker
                }
            }
            """;
        int caret = source.indexOf("marker");

        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, caret);

        assertEquals("Any", symbols.visibleValues().get("row").typeName());
        assertEquals("Any", symbols.visibleValues().get("column").typeName());
    }

    @Test
    public void infersRangeItemsAsIntAndPreservesStepParameters() {
        String source = """
            List items = [];
            on game.fixedUpdate(step) {
                for (index in 0..items.length step -1) {
                    marker
                }
            }
            """;
        int caret = source.indexOf("marker");

        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, caret);

        assertEquals("Int", symbols.visibleValues().get("index").typeName());
        assertEquals("Any", symbols.visibleValues().get("step").typeName());
        assertTrue(symbols.realTimeContext());
    }

    @Test
    public void doesNotExposeRangeBindingInsideItsOwnHeader() {
        String source = "var end = 3; for (end in 0..end) { marker }";
        int headerCaret = source.indexOf("end)") + "end".length();

        FrogletSymbolScanner.Symbols header = FrogletSymbolScanner.scan(source, headerCaret);
        FrogletSymbolScanner.Symbols body = FrogletSymbolScanner.scan(source, source.indexOf("marker"));

        assertEquals("Int", header.visibleValues().get("end").typeName());
        assertFalse(header.visibleValues().get("end").declaredType());
        assertEquals("Int", body.visibleValues().get("end").typeName());
    }

    @Test
    public void appliesNestedLoopShadowingOnlyAfterEnteringTheInnerBody() {
        String source = """
            List values = [];
            for (item in values) {
                for (item in 0..item) {
                    marker
                }
            }
            """;
        int innerHeaderCaret = source.indexOf("item) {") + "item".length();
        int innerBodyCaret = source.indexOf("marker");

        FrogletSymbolScanner.Symbols header = FrogletSymbolScanner.scan(source, innerHeaderCaret);
        FrogletSymbolScanner.Symbols body = FrogletSymbolScanner.scan(source, innerBodyCaret);

        assertEquals("Any", header.visibleValues().get("item").typeName());
        assertEquals("Int", body.visibleValues().get("item").typeName());
    }

    @Test
    public void preservesGenericListsAndPropagatesTheirElementTypes() {
        String source = """
            List integers = [10, 20];
            var decimals = [10, 2.5];
            List<Number> numbers = [10, 2.5];
            List<Any> dynamic = [10, 20];
            var removed = integers.removeAt(-1);
            var indexed = integers[-1];
            var sliced = integers[::-1];
            for (item in integers) {
                marker
            }
            """;
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, source.indexOf("marker"));

        assertEquals("List<Int>", symbols.visibleValues().get("integers").typeName());
        assertEquals("List<Float>", symbols.visibleValues().get("decimals").typeName());
        assertEquals("List<Number>", symbols.visibleValues().get("numbers").typeName());
        assertEquals("List<Any>", symbols.visibleValues().get("dynamic").typeName());
        assertEquals("Int", symbols.visibleValues().get("removed").typeName());
        assertEquals("Int", symbols.visibleValues().get("indexed").typeName());
        assertEquals("List<Int>", symbols.visibleValues().get("sliced").typeName());
        assertEquals("Int", symbols.visibleValues().get("item").typeName());
    }

    @Test
    public void scopesTypedCatchParametersAndInfersIsAndThrowExpressions() {
        String source = "try { } catch (error: SaveError) { var match = error is SaveError; marker }";
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, source.indexOf("marker"));
        String throwing = "throw Error(\"CODE\", \"message\")";

        assertEquals("SaveError", symbols.visibleValues().get("error").typeName());
        assertEquals("Bool", symbols.visibleValues().get("match").typeName());
        assertEquals("Never", FrogletSymbolScanner.inferTypeAt(
            throwing, throwing.length(), FrogletSymbolScanner.scan(throwing, throwing.length())
        ));
    }
}
