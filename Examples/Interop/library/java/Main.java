// frog build --lib --for java scoring.flet
// javac -cp build/java/scoring.jar -d build java/Main.java
// java --enable-native-access=ALL-UNNAMED -cp build/java/scoring.jar:build Main
//
// On Windows, `;` instead of `:`. Before Java 17, leave out the option, which allows a library that is not Java's.
import dev.froglet.FrogletException;
import java.util.Arrays;
import scoring.Card;
import scoring.Jump;
import scoring.Scoring;

public class Main {
    public static void main(String[] args) {
        Card kim = new Card("Kim");
        Card lou = new Card("Lou");
        System.out.println(kim.add(new Jump(120, 30, true)) + " points for " + kim.getPlayer() + " " + kim.medal());
        lou.add(new Jump(80, 5, false));
        System.out.println("the best first: " + Scoring.podium(Arrays.asList(lou, kim)));
        try {
            lou.add(new Jump(-5, 0, false));
        } catch (FrogletException foul) {
            System.out.println(foul.code() + ": " + foul.getMessage());
        }
    }
}
