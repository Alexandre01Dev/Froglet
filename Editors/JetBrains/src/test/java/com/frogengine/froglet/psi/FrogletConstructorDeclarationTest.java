package com.frogengine.froglet.psi;

import org.junit.Test;

import java.util.List;

import static org.junit.Assert.assertEquals;

public final class FrogletConstructorDeclarationTest {
    @Test
    public void parsesTypedAndUntypedConstructorParameters() {
        List<FrogletConstructorDeclaration.Parameter> parameters =
            FrogletConstructorDeclaration.parseParameters("init(name: String, start: Int, payload) { return; }");

        assertEquals(3, parameters.size());
        assertEquals(new FrogletConstructorDeclaration.Parameter("name", "String"), parameters.get(0));
        assertEquals(new FrogletConstructorDeclaration.Parameter("start", "Int"), parameters.get(1));
        assertEquals(new FrogletConstructorDeclaration.Parameter("payload", "Any"), parameters.get(2));
        assertEquals(
            "Player(name: String, start: Int, payload: Any): Player",
            FrogletConstructorDeclaration.formatSignature("Player", parameters)
        );
    }

    @Test
    public void acceptsEmptyConstructorParameterLists() {
        assertEquals(List.of(), FrogletConstructorDeclaration.parseParameters("init() { return; }"));
    }

    @Test
    public void distinguishesBareReturnsFromExplicitValuesWithTriviaAndLiterals() {
        List<com.intellij.openapi.util.TextRange> ranges =
            FrogletConstructorDeclaration.explicitReturnValueRanges("""
                init() {
                    return;
                    return // early exit
                    return /* still bare */;
                    print("return 99;");
                    /* return 88; */
                    return 42;
                    return "value";
                }
                """);

        assertEquals(2, ranges.size());
    }
}
