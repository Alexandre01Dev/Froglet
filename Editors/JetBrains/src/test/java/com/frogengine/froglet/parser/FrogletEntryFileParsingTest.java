package com.frogengine.froglet.parser;

import com.frogengine.froglet.lexer.FrogletLexer;
import com.frogengine.froglet.psi.FrogletTokenTypes;
import com.intellij.lang.ASTNode;
import com.intellij.lang.PsiBuilder;
import com.intellij.psi.TokenType;
import com.intellij.psi.tree.IElementType;
import org.junit.Test;

import java.lang.reflect.Proxy;
import java.util.ArrayList;
import java.util.List;

import static org.junit.Assert.assertTrue;

public final class FrogletEntryFileParsingTest {
    @Test
    public void eventContractsHandlersAndEmitStatementsParseWithoutErrors() {
        RecordingBuilder recording = new RecordingBuilder("""
            export event damaged(amount: Int);
            event scored(points: Int);
            on scored(points) { print(points); }
            on scored(other) { print(other); }
            emit scored(7);
            """);
        new FrogletParser().parse(FrogletParserDefinition.FILE, recording.builder());
        assertTrue(recording.errors().toString(), recording.errors().isEmpty());
    }

    @Test
    public void includesAliasesAndQualifiedCallsParseWithoutErrors() {
        RecordingBuilder recording = new RecordingBuilder("""
            include std;
            include core as engine;
            include combat.events as combat;
            import core as runtime;
            import game.math as math;
            import physics using interop.c as sim without syntax;
            runtime.print(math.add(1, 2));
            engine.print(1);
            on combat.damaged(amount) { engine.print(amount); }
            """);
        new FrogletParser().parse(FrogletParserDefinition.FILE, recording.builder());
        assertTrue(recording.errors().toString(), recording.errors().isEmpty());
    }

    @Test
    public void exportedSourceTypesAndQualifiedTypeReferencesParseWithoutErrors() {
        RecordingBuilder recording = new RecordingBuilder("""
            import models.Player;
            import models.{Inventory};
            include models as model;
            models.Player direct;
            List<model.Inventory> values = [];
            class Child extends models.Entity : model.Named { }
            if (direct is models.Player) { print(direct); }
            """);
        new FrogletParser().parse(FrogletParserDefinition.FILE, recording.builder());
        assertTrue(recording.errors().toString(), recording.errors().isEmpty());
    }

    @Test
    public void functionsAndExecutableTopLevelCallsParseWithoutErrors() {
        String source = """
            fun factorial(value: Int): Int {
                if (value <= 1) {
                    return 1;
                }
                return value * factorial(value - 1);
            }

            fun isEven(value: Int): Bool {
                if (value == 0) {
                    return true;
                }
                return isOdd(value - 1);
            }

            fun isOdd(value: Int): Bool {
                if (value == 0) {
                    return false;
                }
                return isEven(value - 1);
            }
            print("factorial(6)", factorial(6));
            print("10 is even", isEven(10));
            print("Hello from Froglet!");
            var engine = "FrogEngine";
            print("Running on", engine);
            Bool s = true;
            print(!s);

            export class Player {
                readonly name: String = "unknown";
                private var secret: Int = 7;
                var health: Int = 100;
                init(name: String) { this.name = name; }
                fun damage(amount: Int): Int { return this.health - amount + this.secret; }
            }
            export Player player = Player("Froggy");
            export var secondPlayer: Player = Player("Toad");
            export const gameTitle: String = "Froglet";

            List<Int> scores = [10, 20];
            var last = scores[-1];
            var tail = scores[-3:];
            var middle = scores[-4:-1];
            var reversed = scores[::-1];
            var everyOther = scores[::-2];
            for (score in scores) { print(score); }

            fun addTen(ref value: Int): Void { value += 10; }
            Int mutableScore = 5;
            addTen(ref mutableScore);
            fun moveAlias() {
                ref x = player.health;
                ref first = scores[0];
                ref var alternate = mutableScore;
                alternate %= 2;
                player.health += 1;
                scores[0] *= 2;
                Sprite sprite = createSprite(0, 0);
                sprite.x = 4;
                sprite.y -= 1;
            }
            """.stripTrailing();
        RecordingBuilder recording = new RecordingBuilder(source);

        new FrogletParser().parse(FrogletParserDefinition.FILE, recording.builder());

        assertTrue(recording.errors().toString(), recording.errors().isEmpty());
    }

    @Test
    public void inheritanceAndBodylessInterfaceMethodsParseWithoutErrors() {
        String source = """
            interface Named {
                fun name(): String
            }

            interface Tagged : Named {
                fun tag(): String
            }

            abstract class Entity : Tagged {
                readonly id: Int = 0
                abstract fun speed(): Int

                fun describe(): String {
                    return this.name() + this.tag();
                }
            }

            class Frog extends Entity : Named {
                fun name(): String { return "frog"; }
                fun tag(): String { return "green"; }
                fun speed(): Int { return 9; }
            }

            Named named = Frog();
            Entity entity = Frog();
            print(named.name(), entity.speed(), entity.describe());
            """.stripTrailing();
        RecordingBuilder recording = new RecordingBuilder(source);

        new FrogletParser().parse(FrogletParserDefinition.FILE, recording.builder());

        assertTrue(recording.errors().toString(), recording.errors().isEmpty());
        assertTrue(recording.completedTypes().contains(
            com.frogengine.froglet.psi.FrogletElementTypes.INTERFACE_DECLARATION
        ));
        assertTrue(recording.completedTypes().contains(com.frogengine.froglet.psi.FrogletElementTypes.CLASS_DECLARATION));
    }

    @Test
    public void structsAndStaticMembersParseAsTypeDeclarations() {
        String source = """
            struct Counter : Named {
                static var value: Int = 0;
                var amount: Int = 1;
                static fun next(): Int { return Counter.value; }
                fun copy(): Counter { return this; }
            }
            Counter current = Counter();
            Counter.next();
            current.copy();
            """.stripTrailing();
        RecordingBuilder recording = new RecordingBuilder(source);

        new FrogletParser().parse(FrogletParserDefinition.FILE, recording.builder());

        assertTrue(recording.errors().toString(), recording.errors().isEmpty());
        assertTrue(recording.completedTypes().contains(com.frogengine.froglet.psi.FrogletElementTypes.STRUCT_DECLARATION));
    }

    @Test
    public void generatedNativeTypeConstructorsParseInsideInterfaceBodies() {
        RecordingBuilder recording = new RecordingBuilder("""
            module generated.math;
            /// A handle-backed counter.
            native type GeneratedCounter {
                /// Creates a counter.
                /// @param initialValue Initial value.
                native init(initialValue: Int32);
                native fun add(amount: Int32): Int32;
                native fun addTo(ref value: Int32): Void;
            native property value: Int32;
            }
            native fun accumulateRefs(ref first: Int32, ref second: Int32): Void;
            native fun replaceCounter(ref counter: ManagedCounter): Void;
            native fun echoCounter(counter: ManagedCounter): ManagedCounter;
            native fun maybeCounter(counter: ManagedCounter?): ManagedCounter?;
            native type ManagedCounter {
                native init(initialValue: Int32);
                native fun accumulate(ref first: Int32, ref second: Int32): Void;
                native fun add(amount: Int32): Int32;
                /// Writable: yes.
                native property value: Int32;
            }
            """);
        new FrogletParser().parse(FrogletParserDefinition.FILE, recording.builder());
        assertTrue(recording.errors().toString(), recording.errors().isEmpty());
        assertTrue(recording.completedTypes().contains(com.frogengine.froglet.psi.FrogletElementTypes.NATIVE_TYPE));
        assertTrue(recording.completedTypes().contains(
            com.frogengine.froglet.psi.FrogletElementTypes.NATIVE_CONSTRUCTOR));
    }

    @Test
    public void tryCatchFinallyAndThrowParseAsStatementsWithoutErrors() {
        String source = """
            on runtime.error(error: Error) {
                print(error.code, error.message, error.filePath);
            }

            Int? value = null;
            Int required = value ?? throw Error("VALUE_REQUIRED", "value is required");
            if (value is Int number) { print(number); }
            print(value?.toString());

            fun load(): Void {
                try {
                    throw "not available";
                } catch (error: Error) {
                    print(error.message);
                } catch (error: SaveError) {
                    throw;
                } finally {
                    print("finished");
                }
            }
            """.stripTrailing();
        RecordingBuilder recording = new RecordingBuilder(source);

        new FrogletParser().parse(FrogletParserDefinition.FILE, recording.builder());

        assertTrue(recording.errors().toString(), recording.errors().isEmpty());
        assertTrue(recording.completedTypes().contains(com.frogengine.froglet.psi.FrogletElementTypes.TRY_STATEMENT));
        assertTrue(recording.completedTypes().contains(com.frogengine.froglet.psi.FrogletElementTypes.CATCH_CLAUSE));
        assertTrue(recording.completedTypes().contains(com.frogengine.froglet.psi.FrogletElementTypes.FINALLY_CLAUSE));
        assertTrue(recording.completedTypes().contains(com.frogengine.froglet.psi.FrogletElementTypes.THROW_STATEMENT));
    }

    @Test
    public void reportsInvalidAbstractAndInterfaceMethodBodies() {
        String source = """
            class Bad {
                abstract fun body(): Int { return 1; }
                fun missing(): Int
            }
            interface Broken {
                fun body(): Int { return 1; }
                init() {}
            }
            """.stripTrailing();
        RecordingBuilder recording = new RecordingBuilder(source);

        new FrogletParser().parse(FrogletParserDefinition.FILE, recording.builder());

        String errors = recording.errors().toString();
        assertTrue(errors, errors.contains("FLET1415"));
        assertTrue(errors, errors.contains("FLET1416"));
        assertTrue(errors, errors.contains("FLET1417"));
        assertTrue(errors, errors.contains("FLET1418"));
        assertTrue(errors, errors.contains("FLET1419"));
    }

    @Test
    public void parsesModifierOrderingAndDirectSuperCalls() {
        String source = """
            class Base {
                fun describe(): String { return "base"; }
            }
            abstract class Child extends Base {
                override fun describe(): String {
                    return super.describe() + ":child";
                }
                abstract override fun pending(): Int
            }
            """.stripTrailing();
        RecordingBuilder recording = new RecordingBuilder(source);

        new FrogletParser().parse(FrogletParserDefinition.FILE, recording.builder());

        assertTrue(recording.errors().toString(), recording.errors().isEmpty());
        assertTrue(recording.completedTypes().contains(
            com.frogengine.froglet.psi.FrogletElementTypes.SUPER_EXPRESSION
        ));
    }

    private static final class RecordingBuilder {
        private final String source;
        private final List<Token> tokens = new ArrayList<>();
        private final List<String> errors = new ArrayList<>();
        private final List<IElementType> completedTypes = new ArrayList<>();
        private final PsiBuilder builder;
        private int index;

        private RecordingBuilder(String source) {
            this.source = source;
            FrogletLexer lexer = new FrogletLexer();
            lexer.start(source);
            while (lexer.getTokenType() != null) {
                IElementType type = lexer.getTokenType();
                if (type != TokenType.WHITE_SPACE && !FrogletTokenTypes.COMMENTS.contains(type)) {
                    tokens.add(new Token(
                        type,
                        source.substring(lexer.getTokenStart(), lexer.getTokenEnd()),
                        lexer.getTokenStart()
                    ));
                }
                lexer.advance();
            }
            builder = (PsiBuilder) Proxy.newProxyInstance(
                PsiBuilder.class.getClassLoader(),
                new Class<?>[]{PsiBuilder.class},
                (proxy, method, arguments) -> switch (method.getName()) {
                    case "mark" -> marker(index);
                    case "eof" -> index >= tokens.size();
                    case "getTokenType" -> index < tokens.size() ? tokens.get(index).type() : null;
                    case "getTokenText" -> index < tokens.size() ? tokens.get(index).text() : null;
                    case "getCurrentOffset" -> index < tokens.size() ? tokens.get(index).offset() : source.length();
                    case "getOriginalText" -> source;
                    case "advanceLexer" -> {
                        index = Math.min(index + 1, tokens.size());
                        yield null;
                    }
                    case "error" -> {
                        String token = index < tokens.size() ? tokens.get(index).text() : "<eof>";
                        errors.add(arguments[0] + " at '" + token + "'");
                        yield null;
                    }
                    case "getTreeBuilt" -> Proxy.newProxyInstance(
                        ASTNode.class.getClassLoader(),
                        new Class<?>[]{ASTNode.class},
                        (node, nodeMethod, nodeArguments) -> defaultValue(nodeMethod.getReturnType())
                    );
                    default -> defaultValue(method.getReturnType());
                }
            );
        }

        private PsiBuilder builder() {
            return builder;
        }

        private List<String> errors() {
            return errors;
        }

        private List<IElementType> completedTypes() {
            return completedTypes;
        }

        private PsiBuilder.Marker marker(int rollbackIndex) {
            return (PsiBuilder.Marker) Proxy.newProxyInstance(
                PsiBuilder.Marker.class.getClassLoader(),
                new Class<?>[]{PsiBuilder.Marker.class},
                (proxy, method, arguments) -> {
                    if (method.getName().equals("rollbackTo")) {
                        index = rollbackIndex;
                    } else if (method.getName().equals("done") && arguments != null &&
                        arguments.length == 1 && arguments[0] instanceof IElementType type) {
                        completedTypes.add(type);
                    }
                    return defaultValue(method.getReturnType());
                }
            );
        }

        private static Object defaultValue(Class<?> type) {
            if (!type.isPrimitive()) return null;
            if (type == boolean.class) return false;
            if (type == byte.class) return (byte) 0;
            if (type == short.class) return (short) 0;
            if (type == int.class) return 0;
            if (type == long.class) return 0L;
            if (type == float.class) return 0F;
            if (type == double.class) return 0D;
            if (type == char.class) return '\0';
            return null;
        }
    }

    private record Token(IElementType type, String text, int offset) {
    }
}
