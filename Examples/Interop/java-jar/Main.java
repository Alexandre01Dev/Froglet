// The same module used from Java: `frog build --lib --target jvm scoring.flet` makes build/scoring.jar, a plain Java library.
//     javac -cp build/scoring.jar Main.java
//     java -cp build/scoring.jar:. Main
import dev.froglet.FrogletException;
import java.util.Arrays;
import java.util.List;
import scoring.Board;
import scoring.Dart;
import scoring.Scoring;

public class Main {
    public static void main(String[] args) {
        List<Dart> game = Arrays.asList(new Dart("ana", 1.5), new Dart("bo", 9), new Dart("ana", 4.2));
        System.out.println(Scoring.totals(game));

        Board board = new Board(100);
        for (Dart dart : game) {
            board.add(dart, points -> System.out.println(dart.getPlayer() + " wins with " + points));
        }

        try {
            Scoring.points(game.get(0).withDistance(-1));
        } catch (FrogletException error) {
            System.out.println(error.code() + ": " + error.getMessage());
        }
    }
}
