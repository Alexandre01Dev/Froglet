// Two Froglet libraries in one program: club.jar is compiled for the machine, odds.jar to Java's classes. Each has its own
// variables, and they share the classes of dev.froglet.
import club.Club;
import club.Game;
import dev.froglet.FrogletException;
import java.util.Arrays;
import odds.Money;
import odds.Odds;

public class Both {
    public static void main(String[] args) {
        Money money = new Money(250);
        Game game = new Game(money.toString(), 2);
        System.out.println(game.getTitle() + " " + game.play() + " " + Odds.areas(Odds.shapes()) + " " + Club.area(2));
        System.out.println(Club.each(Arrays.asList("a", "bb"), (name, place) -> Odds.fold(Arrays.asList((long) name.length(), place), (made, number, at) -> made + number)));
        try {
            Odds.tour((number, word, flag, real) -> Club.parse(""));
        } catch (FrogletException wrong) {
            System.out.println(wrong.code() + ": " + wrong.getMessage());
        }
    }
}
