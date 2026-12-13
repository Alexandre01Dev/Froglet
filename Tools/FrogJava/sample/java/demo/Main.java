package demo;

import com.acme.scoring.Counter;
import com.acme.scoring.Scoring;
import dev.froglet.FrogletException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.util.List;

/**
 * Calls the sample Froglet library through its generated classes, then reloads its code while it runs. Prints one
 * line per check; scripts/test.sh compares the output with sample/expected.txt.
 *
 * Arguments: the bytecode of version 2 of the library (sample/scoring-v2.flet, built with frog build --java), and a
 * scratch folder for the watch check.
 */
public final class Main {
    public static void main(String[] args) throws Exception {
        System.out.println("engine " + Scoring.module().engine());
        System.out.println("score " + Scoring.score(7, 2));
        System.out.println("banner " + Scoring.banner("Ada", 64));
        System.out.println("average " + Scoring.average(List.of(1.5, 2.5, 4.0)));
        System.out.println("average-empty " + Scoring.average(List.of()));
        System.out.println("shout " + Scoring.shout(List.of("ada", "linus")));
        System.out.println("valid " + Scoring.valid(0.7) + " " + Scoring.valid(0.2));
        try {
            Scoring.disqualify("Bob");
            System.out.println("disqualify did not throw");
        } catch (FrogletException error) {
            System.out.println("disqualify " + error.code() + " | " + error.getMessage());
        }
        try {
            Scoring.score(Long.MAX_VALUE, 0);
            System.out.println("overflow did not throw");
        } catch (FrogletException error) {
            System.out.println("overflow " + error.code());
        }

        Counter ada = new Counter("Ada");
        ada.add(10);
        System.out.println("counter " + ada.getName() + " " + ada.add(5) + " " + ada.getTotal());
        ada.setTotal(100);
        Counter linus = Counter.withPoints("Linus", 42);
        System.out.println("withPoints " + linus.getName() + " " + linus.getTotal());
        Counter top = Scoring.best(List.of(linus, ada));
        System.out.println("best " + top.getName() + " " + top.getTotal());
        System.out.println("best-empty " + Scoring.best(List.of()));
        System.out.println("rules " + Scoring.rules() + " calls " + Scoring.callCount());

        // Many calls, objects let go: handles are released as the collector finds them.
        long sum = 0;
        for (int round = 0; round < 20000; round++) {
            sum += Scoring.score(round % 10, 1);
            new Counter("temp" + round).add(round);
        }
        System.gc();
        System.out.println("loop " + sum);

        // Hot reload: version 2 of the code, the module's global 'calls' kept, the old objects refused.
        Path v2 = Path.of(args[0]);
        long before = Scoring.callCount();
        Scoring.module().reload(v2);
        System.out.println("reloaded generation " + Scoring.module().generation() + " rules " + Scoring.rules()
            + " score " + Scoring.score(7, 2) + " calls kept " + (Scoring.callCount() == before + 1));
        try {
            ada.add(1);
            System.out.println("old object still works");
        } catch (FrogletException error) {
            System.out.println("old object " + error.code());
        }
        try {
            Scoring.banner("Ada", 1);
            System.out.println("banner still there");
        } catch (FrogletException error) {
            System.out.println("banner " + error.code());
        }
        Counter fresh = new Counter("Grace");
        System.out.println("new object " + fresh.add(3));

        // Watch: copying version 1 over the watched file reloads it from the watcher's thread.
        Path folder = Path.of(args[1]);
        Path watched = folder.resolve("Scoring.fletbc");
        Files.copy(v2, watched, StandardCopyOption.REPLACE_EXISTING);
        Scoring.module().reload(watched);
        Scoring.module().watch(watched);
        int generation = Scoring.module().generation();
        Thread.sleep(300);
        try (var in = Main.class.getResourceAsStream("/com/acme/scoring/Scoring.fletbc")) {
            Path partial = folder.resolve("Scoring.fletbc.partial");
            Files.copy(in, partial, StandardCopyOption.REPLACE_EXISTING);
            Files.move(partial, watched, StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
        }
        long deadline = System.currentTimeMillis() + 10_000;
        while (Scoring.module().generation() == generation && System.currentTimeMillis() < deadline) {
            Thread.sleep(50);
        }
        Scoring.module().stopWatching();
        System.out.println("watched generation " + (Scoring.module().generation() - generation) + " rules " + Scoring.rules());
    }
}
