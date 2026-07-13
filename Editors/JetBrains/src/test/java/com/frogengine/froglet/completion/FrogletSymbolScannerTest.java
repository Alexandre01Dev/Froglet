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
        FrogletSymbolScanner.Symbols symbols = FrogletSymbolScanner.scan(source, source.length());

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
}
