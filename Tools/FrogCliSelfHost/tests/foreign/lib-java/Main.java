// Every kind of value of club.flet, from Java. The same program runs on the two jars that frog makes of the library, the one that
// stays compiled for the machine and the one compiled to Java's own classes, and prints the same.
import club.*;
import dev.froglet.FrogletException;
import java.util.*;

public class Main {
    interface Call {
        Object run() throws Exception;
    }

    static void refused(String what, Call call) {
        try {
            System.out.println(what + ": NOT refused, gave " + call.run());
        } catch (FrogletException wrong) {
            System.out.println(what + ": " + wrong.code() + ": " + wrong.getMessage());
        } catch (Throwable wrong) {
            System.out.println(what + ": " + wrong.getClass().getName() + ": " + wrong.getMessage());
        }
    }

    @SuppressWarnings({"unchecked", "rawtypes"})
    public static void main(String[] args) throws Exception {
        System.out.println(Club.area(3) + " " + Club.area(2, 5) + " " + Club.widths(-1, 2, 3, 4, 0.5f, true));
        System.out.println(Club.greeting() + " | " + Club.greeting("Zoé \uD83D\uDC38", 2, true, "ça va") + " | " + Club.greeting("x", 3) + " | "
            + Club.greeting("a\0b").replace('\0', '0') + " | " + Club.greeting("", 1, false, "").length());
        System.out.println(Club.turned(new Table(new Spot(1, 2), false, 1.5f)) + " " + Club.turned(new Table(new Spot(-5, 0), true, 0)).getSize());
        System.out.println(Club.next(null) + " " + Club.next(Level.Club) + " " + Club.next(Level.Master) + " " + Club.half(9L) + " " + Club.half(null));

        Map<String, Long> points = new LinkedHashMap<>();
        points.put("a", 1L);
        points.put("b", 2L);
        List<String> friends = new ArrayList<>(Arrays.asList("Zoé", "Lou"));
        Member kim = new Member("Kim", Level.Club, null, new Spot(3, 4), friends, points);
        friends.add("later");
        kim.getFriends().add("later");
        Member promoted = Club.promote(kim);
        System.out.println(promoted + " " + promoted.getSeat() + " " + promoted.getRating() + " " + promoted.getFriends() + " " + promoted.getPoints());
        System.out.println(kim.withRating(7L).getRating() + " " + kim.getRating() + " " + new Spot(1, 2).equals(new Spot(1, 2)) + " "
            + (new Spot(1, 2).hashCode() == new Spot(1, 2).hashCode()) + " " + new Spot(1, 2).equals(new Spot(2, 1)));
        System.out.println(Club.ratings(Arrays.asList(kim, promoted)) + " " + Club.levels(Arrays.asList(kim, promoted, kim)));
        Map<Level, List<String>> names = new EnumMap<>(Level.class);
        names.put(Level.Club, Arrays.asList("a", "b"));
        names.put(Level.Master, new ArrayList<String>());
        System.out.println(Club.byLevel(names) + " " + Club.byLevel(new HashMap<Level, List<String>>()));
        for (Level level : Level.values()) {
            switch (level) {
                case Beginner:
                    System.out.println("starts");
                    break;
                case Club:
                    System.out.println("plays, " + Level.valueOf("Club").ordinal());
                    break;
                default:
                    System.out.println(level.name());
            }
        }

        for (Ending ending : Club.endings()) {
            System.out.println(ending.variant() + ": " + ending + ", " + Club.told(ending) + (ending.isScore() ? ", " + ending.getScore1() + " " + ending.getScore2() : ""));
        }
        System.out.println(Club.told(Ending.Match(Arrays.asList(Ending.Draw, Ending.After(Ending.Win("x"), null)))) + " " + (Club.endings().get(0) == Ending.Draw)
            + " " + Ending.Win("x").equals(Ending.Win("x")) + " " + Ending.Win("x").equals(Ending.Win("y")));
        Folder deepest = Club.deepest(new Folder("a", new ArrayList<Folder>(), null));
        System.out.println(deepest.getName() + " " + deepest.getInside().size() + " " + deepest.getNext().getName() + " " + deepest.getNext().getNext());

        List<Game> games = Club.games(2);
        System.out.println(games.get(0).getClass().getSimpleName() + " " + games.get(1).getClass().getSimpleName() + " " + ((Timed) games.get(1)).getSeconds());
        System.out.println(Club.labels(Arrays.asList(new Entry(games.get(1), null), new Entry(Game.blitz(5), "fast"))));
        System.out.println(Club.busiest(null, null) + " " + (Club.busiest(games.get(0), null) == games.get(0)) + " " + games.get(0));
        games.get(0).play();
        games.get(0).setMoves(games.get(0).getMoves() + 3);
        System.out.println(Club.busiest(games.get(0), games.get(1)).getMoves() + " " + Game.limit() + " " + Game.getMade());
        Timed clock = new Timed("clock", 2.5);
        Named named = clock;
        System.out.println(clock.getTitle() + " " + clock.play(2) + " " + named.label() + " " + Club.labelOf(clock) + " " + (named instanceof Game));

        System.out.println(Club.each(Arrays.asList("a", "Zoé \uD83D\uDC38"), (name, place) -> {
            System.out.println(name + " " + place);
            return (long) name.length();
        }));
        List<Game> chosen = Club.chosen(games, game -> game instanceof Timed);
        System.out.println(chosen.size() + " " + (chosen.get(0) == games.get(1)));
        System.out.println(Club.changed(kim, member -> member.withRating(member.getRating() == null ? 1 : member.getRating() + 1)).getRating());
        System.out.println(Club.played(() -> new Game("new", 4)) + " " + Club.played(() -> null));
        System.out.println(Club.attempt(() -> { }) + " | " + Club.attempt(() -> { throw new IllegalStateException("no"); }) + " | " + Club.attempt(() -> Club.parse("")));
        List<Long> rung = new ArrayList<>();
        Bell bell = new Bell(rung::add);
        bell.press();
        Thread other = new Thread(bell::press);
        other.start();
        other.join();
        bell.silence();
        bell.press();
        System.out.println(rung);
        System.out.println(Club.each(Collections.nCopies(100000, "x"), (name, place) -> 1L) + " " + Club.games(100000).size());
        System.out.println(Arrays.toString(Club.reversed(new byte[] {1, 2, -1})) + " " + Club.reversed(new byte[0]).length + " " + Club.lambda(1, 2) + " " + Club.parse("four"));

        // The ends of what numbers are.
        System.out.println(Club.half(Long.MIN_VALUE) + " " + Club.half(Long.MAX_VALUE) + " " + Club.widths(-128, 65535, 4294967295L, 0, Float.MAX_VALUE, false)
            + " " + Club.area(Double.NaN) + " " + Club.area(Double.NEGATIVE_INFINITY) + " " + Club.area(Double.MIN_VALUE));
        refused("an Int8 of 128", () -> Club.widths(128, 0, 0, 0, 0, false));
        refused("a UInt64 of -1", () -> Club.widths(0, 0, 0, -1, 0, false));
        refused("a seat of 256", () -> new Spot(1, 256));
        refused("a sum above the greatest", () -> Club.lambda(Long.MAX_VALUE, 1));

        refused("no number", () -> Club.parse(""));
        refused("a move back", () -> clock.play(-1));
        refused("a null text", () -> Club.parse(null));
        refused("a null game's title", () -> new Game(null));
        refused("a null function", () -> Club.each(Arrays.asList("a"), null));
        refused("a null list", () -> Club.ratings(null));
        refused("a null in a list", () -> Club.ratings(Arrays.asList(kim, null)));
        refused("a null in a record", () -> new Member("Kim", null, null, null, friends, points));
        refused("a function that fails", () -> Club.each(Arrays.asList("a"), (name, place) -> { throw new NoSuchElementException(name); }));
        refused("a function that fails without a word", () -> Club.each(Arrays.asList("a"), (name, place) -> { throw new UnsupportedOperationException(); }));
        refused("a function that gives null", () -> Club.each(Arrays.asList("a"), (name, place) -> null));
        refused("a raw list of numbers", () -> Club.ratings((List) Arrays.asList(1)));
        refused("a raw list of texts", () -> Club.byLevel(Collections.singletonMap(Level.Club, (List) Arrays.asList(1L))));
        refused("another variant's part", () -> Ending.Draw.getWin());

        StringBuilder many = new StringBuilder();
        for (int k = 0; k < 100000; k++) {
            many.append("\uD83D\uDC38");
        }
        System.out.println(Club.greeting(many.toString()).equals("hello " + many) + " " + Club.reversed(new byte[1000000]).length);
    }
}
