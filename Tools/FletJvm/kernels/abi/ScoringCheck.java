import com.acme.scoring.Scoring$Impl;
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
    }
}
