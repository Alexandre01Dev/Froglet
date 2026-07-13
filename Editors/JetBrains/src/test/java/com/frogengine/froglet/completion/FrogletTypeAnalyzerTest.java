package com.frogengine.froglet.completion;

import org.junit.Test;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

public final class FrogletTypeAnalyzerTest {
    @Test
    public void warnsWhenNumericOperationUsesAny() {
        var issues = FrogletTypeAnalyzer.analyze("fun next(value) { return value - 1; }");

        assertEquals("FLET-ANY001", issues.getFirst().code());
        assertTrue(issues.getFirst().warning());
    }

    @Test
    public void rejectsKnownBooleanNumericOperand() {
        var issues = FrogletTypeAnalyzer.analyze("fun next(value: Int): Int { return value - true; }");

        assertEquals(1, issues.size());
        assertEquals("FLET1224", issues.getFirst().code());
        assertEquals(
            "Operator '-' requires numeric operands, but found 'Int' and 'Bool'.",
            issues.getFirst().message()
        );
    }

    @Test
    public void rejectsKnownBooleanUnaryOperand() {
        var issues = FrogletTypeAnalyzer.analyze("var value = -true;");

        assertEquals(1, issues.size());
        assertEquals("FLET1224", issues.getFirst().code());
        assertEquals(
            "Unary '-' requires a numeric operand, but found 'Bool'.",
            issues.getFirst().message()
        );
    }

    @Test
    public void acceptsKnownNumericOperandsAndDynamicEquality() {
        assertTrue(FrogletTypeAnalyzer.analyze("fun next(value: Int) { return value - 1; }").isEmpty());
        assertTrue(FrogletTypeAnalyzer.analyze("fun same(value) { return value == 0; }").isEmpty());
    }

    @Test
    public void preservesMemberInferenceAndRecursiveReturnTypes() {
        var issues = FrogletTypeAnalyzer.analyze("""
            Sprite player = createSprite(0, 0);
            fun factorial(value: Int): Int {
                var x = player.x;
                x = x + 1;
                return value * factorial(value - 1);
            }
            """);

        assertTrue(issues.isEmpty());
    }

    @Test
    public void preservesTypedThisFields() {
        var issues = FrogletTypeAnalyzer.analyze("""
            class Counter {
                var value: Int = 0;
                fun add(amount: Int): Int {
                    this.value = this.value + amount;
                    return this.value;
                }
            }
            """);

        assertTrue(issues.isEmpty());
    }

    @Test
    public void spriteMembersStayNumericWhileUntypedDtWarns() {
        var issues = FrogletTypeAnalyzer.analyze("""
            const Float speed = 240.0;
            Sprite player = createSprite(0, 0);
            on game.update(dt) {
                var x = player.x;
                x = x + speed * dt;
            }
            """);

        assertEquals(1, issues.size());
        assertEquals("FLET-ANY001", issues.getFirst().code());
    }
}
