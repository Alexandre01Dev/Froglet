package com.frogengine.froglet.completion;

import org.junit.Test;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

public final class FrogletTypeAnalyzerTest {
    @Test
    public void acceptsGradualNumericOperationUsingAny() {
        var issues = FrogletTypeAnalyzer.analyze("fun next(value) { return value - 1; }");

        assertTrue(issues.isEmpty());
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
    public void spriteMembersStayNumericWhileUntypedDtRemainsGradual() {
        var issues = FrogletTypeAnalyzer.analyze("""
            const Float speed = 240.0;
            Sprite player = createSprite(0, 0);
            on game.update(dt) {
                var x = player.x;
                x = x + speed * dt;
            }
            """);

        assertTrue(issues.isEmpty());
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
    public void validatesOptionalAndMapGenericShapes() {
        var issues = FrogletTypeAnalyzer.analyze("""
            Map<String> invalid = {};
            Optional<Int?> invalidOptional = Optional<Int?>();
            Optional<Int>? nullableOptional = Optional<Int>();
            Map<String, Int> scores = Map<String, Int>("wrong");
            """);

        assertTrue(issues.stream().anyMatch(issue -> issue.code().equals("FLET1225")));
    }

    @Test
    public void validatesNullCoalescingAndOptionalVariableAssignment() {
        var issues = FrogletTypeAnalyzer.analyze("""
            Int? optional = null;
            Int required = 1;
            ref alias = optional;
            var value = optional ?? 42;
            optional ??= 7;
            required ?? 2;
            alias ??= 3;
            """);

        assertTrue(issues.stream().anyMatch(issue -> issue.code().equals("FLET1215") &&
            issue.message().contains("found 'Int'")));
        assertTrue(issues.stream().anyMatch(issue -> issue.code().equals("FLET1107") &&
            issue.message().contains("ordinary optional")));
    }

    @Test
    public void requiresAnInitializerForUsingResources() {
        var issues = FrogletTypeAnalyzer.analyze("using Resource resource { resource.dispose(); }");

        assertTrue(issues.stream().anyMatch(issue -> issue.code().equals("FLET1234") &&
            issue.message().contains("using declaration requires an initializer")));
    }

    @Test
    public void validatesDisposableResourcesAndVersionTwelveSafeAccessRules() {
        var issues = FrogletTypeAnalyzer.analyze("""
            class Resource { }
            class GoodResource : Disposable { fun dispose(): Void { } }
            String? value = null;
            var safe = value?.length;
            value?.length = 1;
            var invalidBinding = value is String text;
            if (value is String text) { print(text); }
            print(value.length);
            using Resource resource = Resource() { }
            """);

        assertTrue(issues.stream().map(FrogletTypeAnalyzer.Issue::code).collect(java.util.stream.Collectors.toSet())
            .containsAll(java.util.Set.of("FLET1242", "FLET1243", "FLET1244", "FLET1245")));
    }

    @Test
    public void validatesCatchParametersAndRejectsDeferInsideTry() {
        var issues = FrogletTypeAnalyzer.analyze("""
            try {
                defer print("cleanup");
                throw "failed";
            } catch (error: String) { throw; }
            try { } catch (ref error: Error) { }
            throw;
            """);

        assertEquals(
            java.util.List.of("FLET1238", "FLET1237", "FLET1240", "FLET1239"),
            issues.stream().map(FrogletTypeAnalyzer.Issue::code).toList()
        );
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
    public void validatesStructAndStaticMemberAccess() {
        var issues = FrogletTypeAnalyzer.analyze("""
            struct Counter {
                static var value: Int = 0;
                var amount: Int = 1;
                static fun next(): Int { return Counter.value; }
                fun copy(): Counter { return this; }
            }
            Counter.next();
            Counter.copy();
            """);

        assertTrue(issues.stream().anyMatch(issue -> issue.code().equals("FLET1438")));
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

    @Test
    public void acceptsTypedErrorCatchesAndReportsUnknownIsTypes() {
        var issues = FrogletTypeAnalyzer.analyze("""
            class SaveError extends Error { String savePath; }
            Int? value = null;
            Int required = value ?? throw Error("VALUE_REQUIRED", "value is required");
            try { throw SaveError("saves/slot-1.json"); }
            catch (error: SaveError) { var match = error is SaveError; }
            catch (error: String) { }
            var invalid = value is MissingError;
            """);

        assertEquals(java.util.List.of("FLET1238", "FLET1214"),
            issues.stream().map(FrogletTypeAnalyzer.Issue::code).toList());
    }
}
