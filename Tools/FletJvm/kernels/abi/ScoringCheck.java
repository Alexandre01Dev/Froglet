import com.acme.scoring.Scoring$Impl;
import com.acme.scoring.Scoring$Impl$Card;
import com.acme.scoring.Scoring$Impl$Jump;
import dev.froglet.FrogletException;

/** Calls a module compiled by FletJvm through its public static methods, as the Java wrapper does. */
public final class ScoringCheck {
    private ScoringCheck() {
    }

    public static void main(String[] args) {
        long score = Scoring$Impl.score(7, 2);
        double ratio = Scoring$Impl.ratio(3, 1);
        boolean perfect = Scoring$Impl.perfect(0);
        String label = Scoring$Impl.label("frog", 3);
        System.out.println(score + " " + ratio + " " + perfect + " " + label);
        Scoring$Impl.report("toad");
        System.out.println(Scoring$Impl.area$Int(5) + " " + Scoring$Impl.area$Int$Int(2, 3));
        try {
            Scoring$Impl.score(Long.MAX_VALUE, 0);
            System.out.println("no failure");
        } catch (FrogletException failure) {
            System.out.println(failure.code() + " " + failure.getMessage());
        }
        try {
            Scoring$Impl.ratio(0, 0);
            System.out.println("no failure");
        } catch (FrogletException failure) {
            System.out.println(failure.code() + " " + failure.getMessage());
        }
        // Classes and records (DESIGN.md, "Class ABI").
        Scoring$Impl$Card card = new Scoring$Impl$Card("frog");
        card.add(2);
        System.out.println(card.player + " " + card.points);
        Scoring$Impl$Card named = Scoring$Impl$Card.named("toad", 5);
        System.out.println(named.player + " " + named.add(1));
        System.out.println(Scoring$Impl$Card.blank().player);
        Scoring$Impl$Jump jump = new Scoring$Impl$Jump(3, 1.5);
        System.out.println(Scoring$Impl.best(jump, new Scoring$Impl$Jump(2, 9.0)) + " " + jump.height);
        System.out.println(jump.equals(new Scoring$Impl$Jump(3, 1.5)) + " " + jump.equals(new Scoring$Impl$Jump(3, -1.5)));
    }
}
