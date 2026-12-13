package classes;

import com.acme.classes.Classes;
import com.acme.classes.Counter;
import com.acme.classes.Team;
import dev.froglet.FrogletException;

/**
 * Calls sample/classes.flet through its generated classes: the same program for both engines
 * (scripts/test-engines.sh), which must print sample/expected-classes.txt on each.
 */
public final class Main {
    private Main() {
    }

    public static void main(String[] args) {
        Counter ada = new Counter("Ada");                       // init(name: String)
        System.out.println("add " + ada.add(7) + " " + ada.add(5, 9));
        Counter linus = Counter.withPoints("Linus", 40);        // static fun withPoints
        Counter grace = Counter.fromScore("Grace", 12);         // init fromScore (a named init)
        System.out.println("names " + ada.getName() + " " + linus.getName() + " " + grace.getName());
        System.out.println("totals " + ada.getTotal() + " " + linus.getTotal() + " " + grace.getTotal());
        System.out.println("best " + ada.getBest() + " " + linus.getBest());
        System.out.println("share " + ada.share(linus));
        ada.setActive(false);
        grace.setTotal(100);
        System.out.println("label " + ada.label());
        System.out.println("label " + grace.label());
        System.out.println("leader " + ada.leader(linus).getName() + " " + ada.leader(null).getName());
        System.out.println("better " + Classes.better(ada, grace).getName());
        Counter found = Classes.named("Linus", ada, linus);
        System.out.println("named " + (found == null ? "null" : found.getName())
            + " " + (Classes.named("Nobody", ada, linus) == null ? "null" : "found"));
        System.out.println("totalOf " + Classes.totalOf(linus) + " " + Classes.totalOf(null));
        System.out.println("made " + Counter.count());

        Team team = new Team("Frogs");
        System.out.println("team " + team.describe() + " / " + (team.getCaptain() == null ? "no captain" : "captain"));
        team.setCaptain(grace);
        System.out.println("team " + team.describe() + " / " + team.getCaptain().getName());
        team.getCaptain().add(1);
        System.out.println("captain total " + grace.getTotal());
        team.setTitle("Toads");
        team.setCaptain(null);
        System.out.println("team " + team.describe());

        try {
            linus.boost();
            System.out.println("boost no failure");
        } catch (FrogletException failure) {
            System.out.println("boost " + failure.code());
        }
        try {
            ada.foul();
            System.out.println("foul no failure");
        } catch (FrogletException failure) {
            System.out.println("foul " + failure.code() + " " + failure.getMessage());
        }
        try {
            Classes.better(ada, null);
            System.out.println("null no failure");
        } catch (NullPointerException failure) {
            System.out.println("null NullPointerException");
        }

        long sum = 0;
        for (int i = 0; i < 1000; i++) {
            Counter counter = new Counter("c" + i);
            sum += counter.add(i, i + 1);
        }
        System.out.println("sums " + sum);
    }
}
