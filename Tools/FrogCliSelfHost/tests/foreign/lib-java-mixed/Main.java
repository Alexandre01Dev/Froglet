// Four Froglet libraries in one Java program: two that hold C and Rust, one whose functions run on every core, and one that
// does not start.
import broken.Broken;
import dev.froglet.FrogletException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;
import lake.Lake;
import pixels.Counter;
import pixels.Pixels;
import sea.Sea;

public class Main {
    static int elsewhere;

    public static void main(String[] args) throws Exception {
        System.out.println(Sea.tide(0) + " " + Sea.wordsOf("one two  three") + " " + Sea.distance(3, 10) + " " + Lake.boats("a b"));
        System.out.println(Pixels.squares(1000) + " " + Pixels.halves(Arrays.asList(2L, 4L)));
        try {
            Pixels.halves(Arrays.asList(2L, 3L));
        } catch (FrogletException odd) {
            System.out.println(odd.code() + ": " + odd.getMessage());
        }

        Thread here = Thread.currentThread();
        long kept = Pixels.told(Arrays.asList(1L, 2L, 3L), square -> {
            if (Thread.currentThread() != here) elsewhere++;
            return square > 1;
        });
        System.out.println(kept + " kept, " + elsewhere + " told by another thread");

        Counter counter = new Counter();
        List<Long> numbers = new ArrayList<>();
        for (long n = 1; n <= 100; n++) numbers.add(n);
        Thread[] threads = new Thread[4];
        for (int k = 0; k < threads.length; k++) {
            threads[k] = new Thread(() -> counter.add(numbers));
            threads[k].start();
        }
        for (Thread thread : threads) thread.join();
        System.out.println(counter.getCount());

        for (int k = 0; k < 2; k++) {
            try {
                System.out.println(Broken.current());
            } catch (FrogletException wrong) {
                System.out.println(wrong.code() + ": " + wrong.getMessage());
            }
        }
    }
}
