// What the library that stays compiled for the machine does besides: a text it cannot take, objects let go of by the program or by
// Java's collector, many threads, and several copies of it in one Java, as an application server makes them.
import club.*;
import dev.froglet.Froglet;
import dev.froglet.FrogletException;
import java.lang.ref.WeakReference;
import java.lang.reflect.Field;
import java.net.URL;
import java.net.URLClassLoader;
import java.util.*;

public class Native {
    /** How many objects of the library Java holds. */
    static int held() throws Exception {
        Club.half(1L);
        Field library = Class.forName("club.Club$Native").getDeclaredField("library");
        library.setAccessible(true);
        return ((dev.froglet.rt.Library) library.get(null)).held();
    }

    interface Test {
        boolean holds() throws Exception;
    }

    /** Whether it holds once Java's collector has come. */
    static boolean later(Test test) throws Exception {
        for (int turn = 0; turn < 100 && !test.holds(); turn++) {
            System.gc();
            Thread.sleep(10);
        }
        return test.holds();
    }

    static void makeGames(int count) {
        for (int k = 0; k < count; k++) {
            if (new Game("g" + k, k).play() != k + 1) {
                throw new AssertionError(k);
            }
        }
    }

    static Bell bellOf(List<WeakReference<Object>> rings) {
        Object ring = new Object();
        rings.add(new WeakReference<>(ring));
        return new Bell(number -> ring.hashCode());
    }

    static WeakReference<ClassLoader> anotherCopy(URL jar) throws Exception {
        try (URLClassLoader own = new URLClassLoader(new URL[] {jar}, null)) {
            Class<?> game = own.loadClass("club.Game");
            Object made = game.getConstructor(String.class).newInstance("one");
            System.out.println("another copy: " + made.getClass().getMethod("play").invoke(made) + " move, " + game.getMethod("getMade").invoke(null) + " game made");
            return new WeakReference<>(own);
        }
    }

    public static void main(String[] args) throws Exception {
        Main.refused("half a letter", () -> Club.greeting("\uD800"));
        Main.refused("half a letter in a list", () -> Club.each(Arrays.asList("\uDC38"), (name, place) -> 1L));
        Main.refused("half a letter in a record", () -> Club.promote(new Member("a\uD83D", Level.Club, null, null, new ArrayList<String>(), new HashMap<String, Long>())));
        Main.refused("a label of Java's own", () -> Club.labelOf(new Named() { }));

        Game gone = new Game("gone");
        Froglet.release(gone);
        Froglet.release(gone);
        Froglet.release(null);
        Froglet.release("a text");
        Main.refused("a game let go", () -> gone.play());
        Main.refused("a game let go, as an argument", () -> Club.busiest(gone, null));
        Main.refused("a game let go, in a list", () -> Club.labels(Arrays.asList(new Entry(gone, null))));

        int before = held();
        makeGames(100000);
        System.out.println("100000 games made and dropped: " + later(() -> held() <= before));
        List<Game> games = Club.games(100000);
        System.out.println(held() - before + " held");
        games.clear();
        games = null;
        System.out.println("let go of: " + later(() -> held() <= before));

        List<WeakReference<Object>> rings = new ArrayList<>();
        Bell bell = bellOf(rings);
        System.gc();
        System.out.println("a function is there while the bell is: " + (rings.get(0).get() != null) + " " + bell.press());
        bell = null;
        System.out.println("and gone with it: " + later(() -> {
            Club.half(1L);
            return rings.get(0).get() == null;
        }));

        int[] wrong = new int[1];
        Thread[] threads = new Thread[8];
        for (int t = 0; t < threads.length; t++) {
            int number = t;
            threads[t] = new Thread(() -> {
                int mine = 0;
                for (int turn = 0; turn < 2000; turn++) {
                    int round = turn;
                    Game game = new Game("g" + number, turn);
                    if (game.play() != turn + 1 || !game.getTitle().equals("g" + number)) mine++;
                    // A function that calls the library, while the others wait for it.
                    if (Club.each(Arrays.asList("a", "b"), (name, place) -> Club.half((long) round) + place) != round / 2 * 2 + 1) mine++;
                    try {
                        game.play(-1);
                        mine++;
                    } catch (FrogletException error) {
                        if (!error.code().equals("NO_WAY_BACK")) mine++;
                    }
                    try {
                        Club.each(Arrays.asList("a"), (name, place) -> { throw new IllegalStateException("thread " + number); });
                        mine++;
                    } catch (IllegalStateException error) {
                        if (!error.getMessage().equals("thread " + number)) mine++;
                    }
                }
                synchronized (wrong) {
                    wrong[0] += mine;
                }
            });
            threads[t].start();
        }
        for (Thread thread : threads) {
            thread.join();
        }
        System.out.println("8 threads: " + wrong[0] + " wrong answers");

        URL jar = Club.class.getProtectionDomain().getCodeSource().getLocation();
        WeakReference<ClassLoader> one = anotherCopy(jar);
        anotherCopy(jar);
        System.out.println("a copy gone with its class loader: " + later(() -> one.get() == null));
        anotherCopy(jar);
        System.out.println(Club.half(9L));
    }
}
