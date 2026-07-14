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
    public void rejectsUnsignedUnaryMinusAndOutOfRangeDeclaredLiterals() {
        var issues = FrogletTypeAnalyzer.analyze("""
            UInt8 channel = 255;
            Byte alias = 0;
            UInt64 maximum = 18446744073709551615;
            var invalid = -channel;
            UInt8 overflow = 256;
            Int8 underflow = -129;
            """);

        assertEquals(
            java.util.List.of("FLET1234", "FLET1234", "FLET1224"),
            issues.stream().map(FrogletTypeAnalyzer.Issue::code).toList()
        );
        assertTrue(issues.getLast().message().contains("unsigned type 'UInt8'"));
    }

    @Test
    public void acceptsArithmeticAcrossEveryConcreteNumericFamily() {
        var issues = FrogletTypeAnalyzer.analyze("""
            Int8 left = 1;
            UInt16 right = 2;
            Float32 delta = 0.5;
            var integer = left + right;
            var decimal = integer * delta;
            """);

        assertTrue(issues.isEmpty());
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

    @Test
    public void rejectsDirectAndCompoundAssignmentsToConstants() {
        var issues = FrogletTypeAnalyzer.analyze("""
            const Float speed = 240.0;
            speed += 5;
            speed = 10;
            """);

        assertEquals(
            java.util.List.of("FLET1206", "FLET1206"),
            issues.stream().map(FrogletTypeAnalyzer.Issue::code).toList()
        );
    }

    @Test
    public void acceptsMutableCompoundAssignment() {
        var issues = FrogletTypeAnalyzer.analyze("var speed = 1; speed += 5;");

        assertTrue(issues.isEmpty());
    }

    @Test
    public void acceptsCompoundMembersIndexesAndIndexedReferenceAliases() {
        var issues = FrogletTypeAnalyzer.analyze("""
            class Counter { var value: Int = 0; }
            Counter counter = Counter();
            Sprite player = createSprite(0, 0);
            List<Int> items = [1, 2];
            Map values = {score: 3};
            fun mutate() {
                ref item = items[0];
                counter.value += 1;
                player.x -= 1;
                items[0] *= 2;
                values["score"] %= 2;
            }
            """);

        assertTrue(issues.isEmpty());
    }

    @Test
    public void reportsReferenceCallAndScopeDiagnostics() {
        var issues = FrogletTypeAnalyzer.analyze("""
            fun addTen(ref value: Int): Void { value += 10; }
            Int score = 5;
            addTen(score);
            on game.update(ref dt: Float) { }
            ref invalid = score;
            """);

        var codes = issues.stream().map(FrogletTypeAnalyzer.Issue::code).toList();
        assertTrue(codes.contains("FLET1233"));
        assertTrue(codes.contains("FLET1229"));
        assertTrue(codes.contains("FLET1228"));
    }

    @Test
    public void enforcesInvariantReferencesAndWritableTargets() {
        var issues = FrogletTypeAnalyzer.analyze("""
            fun addTen(ref value: Int): Void { value += 10; }
            fun update() {
                Float wider = 1.0;
                addTen(ref wider);
                const Int fixed = 1;
                ref invalid = fixed;
                Sprite player = createSprite(0, 0);
                ref x = player.x;
            }
            """);

        var codes = issues.stream().map(FrogletTypeAnalyzer.Issue::code).toList();
        assertTrue(codes.contains("FLET1230"));
        assertEquals(1, codes.stream().filter(code -> code.equals("FLET1231")).count());
    }

    @Test
    public void permitsMutableParameterShadowingOfAnOuterConstant() {
        var issues = FrogletTypeAnalyzer.analyze("""
            const Float speed = 240.0;
            fun accelerate(speed: Float) {
                speed = speed + 5;
            }
            """);

        assertEquals(java.util.List.of(), issues);
    }
}
