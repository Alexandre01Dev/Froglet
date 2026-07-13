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
                var health: Int = 100;
                fun damage(amount: Int): Int { return this.health - amount; }
            }
            export Player player = Player();
            export var secondPlayer: Player = Player();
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

    private static final class RecordingBuilder {
        private final String source;
        private final List<Token> tokens = new ArrayList<>();
        private final List<String> errors = new ArrayList<>();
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

        private PsiBuilder.Marker marker(int rollbackIndex) {
            return (PsiBuilder.Marker) Proxy.newProxyInstance(
                PsiBuilder.Marker.class.getClassLoader(),
                new Class<?>[]{PsiBuilder.Marker.class},
                (proxy, method, arguments) -> {
                    if (method.getName().equals("rollbackTo")) {
                        index = rollbackIndex;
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
