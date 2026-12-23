import dev.froglet.FrogletException;
import java.util.*;
import com.acme.games.*;

public class Main {
    interface Call { Object run() throws Exception; }
    static void refused(String what, Call call) {
        try { System.out.println(what + ": NOT refused, gave " + call.run()); }
        catch (FrogletException e) { System.out.println(what + ": " + e.code() + ": " + e.getMessage()); }
        catch (Throwable e) { System.out.println(what + ": " + e.getClass().getName() + ": " + e.getMessage()); }
    }
    @SuppressWarnings({"unchecked", "rawtypes"})
    public static void main(String[] args) throws Exception {
        System.out.println(Scoring.score(7, 2));
        System.out.println(Scoring.banner("ana \uD83D\uDC38 é", 64, null) + " | " + Scoring.banner("bob", 3, "late"));
        System.out.println(Scoring.best(Arrays.asList(3L, 9L, 4L)) + " " + Scoring.best(new ArrayList<Long>()));
        System.out.println(Scoring.ratio(1, 3));
        Point middle = Scoring.middle(new Point(0, 0), new Point(3, 4));
        System.out.println(middle + " " + middle.getX() + " " + middle.withY(9) + " " + middle.equals(new Point(1.5, 2)) + " " + (middle.hashCode() == new Point(1.5, 2).hashCode()));
        for (Hit hit : new Hit[] {Hit.Bullseye, Hit.Ring(3), Hit.Edge(1, "left")}) {
            switch (hit.variant()) {
                case "Ring": System.out.println("ring " + hit.getRing() + " worth " + Scoring.worth(hit)); break;
                case "Edge": System.out.println("edge " + hit.getEdge1() + " " + hit.getEdge2() + " " + hit.isEdge()); break;
                default: System.out.println(hit + " worth " + Scoring.worth(hit) + " " + (hit == Hit.Bullseye));
            }
        }
        Counter counter = new Counter(5, "ana");
        System.out.println(counter.bump(4) + " " + counter.getCount() + " " + counter.getName() + " " + counter + " " + counter.kinds());
        counter.setCount(40);
        List<Counter> all = Arrays.asList(counter, Counter.zero(), Counter.named("x"));
        System.out.println(Scoring.total(all) + " " + all.get(2) + " " + Scoring.parse("four"));
        counter.wait_();
        System.out.println(counter.getCount() + " " + Scoring.counts(Arrays.asList("a", "b", "a")));
        System.out.println(Scoring.both(3, 1.5f) + " " + Scoring.small(200));
        refused("Err", () -> Scoring.parse(""));
        refused("throw", () -> Scoring.half(3));
        refused("overflow", () -> Scoring.overflow());
        refused("null String", () -> Scoring.banner(null, 1, null));
        refused("null in a List", () -> Scoring.best(Arrays.asList(1L, null)));
        refused("null Point", () -> Scoring.middle(null, new Point(1, 1)));
        refused("Integer in a List<Long>", () -> Scoring.best((List) Arrays.asList(1)));
        refused("String in a List<Counter>", () -> Scoring.total((List) Arrays.asList("x")));
        refused("300 as UInt8", () -> Scoring.small(300));
        refused("another variant", () -> Hit.Bullseye.getRing());
        refused("no name", () -> new Counter(1, null));
        System.out.println(Scoring.apply(n -> n * 3, 14) + " " + Scoring.pick(Arrays.asList("frog", "cat", "newt"), w -> w.length() == 4));
        List<Long> seen = new ArrayList<>();
        Scoring.each(4, seen::add);
        java.util.function.Function<Long, Long> add = Scoring.adder(5);
        System.out.println(seen + " " + add.apply(10L) + " " + Scoring.apply(add, 1));
        System.out.println(Scoring.greet("ana") + " " + Scoring.greet("bob", "Hi") + " " + Scoring.greet("eve", "Yo", 2));
        System.out.println(Scoring.slowly(21));
        Scoring.nothing();
        refused("async failure", () -> Scoring.fails());
        refused("never", () -> Scoring.never());
        refused("a lambda that throws", () -> Scoring.apply(n -> { throw new IllegalStateException("mine"); }, 1));
        System.out.println(Scoring.guarded(n -> { throw new IllegalArgumentException("bad " + n); }) + "; " + Scoring.guarded(n -> null) + "; " + Scoring.guarded(n -> n / (n - n)));
        refused("a lambda that gives null", () -> Scoring.apply(n -> null, 1));
        refused("null function", () -> Scoring.apply(null, 1));
        refused("null to a Froglet function", () -> add.apply(null));
        Thread[] threads = new Thread[8];
        long[] sums = new long[8];
        for (int t = 0; t < 8; t++) { int me = t; threads[t] = new Thread(() -> { for (int k = 0; k < 20000; k++) sums[me] += Scoring.apply(n -> n + me, k) + (k % 5000 == 0 ? Scoring.slowly(1) : 0); }); threads[t].start(); }
        for (Thread thread : threads) thread.join();
        System.out.println(Arrays.toString(sums));
        StringBuilder big = new StringBuilder();
        for (int k = 0; k < 200000; k++) big.append("é");
        System.out.println(Scoring.parse(big.toString()) + " " + Scoring.banner("", 0, "").length());
        long sum = 0;
        for (int k = 0; k < 100000; k++) sum += Scoring.counts(Arrays.asList("a", "b")).size() + new Counter(k, "n").bump(1);
        System.out.println(sum);
    }
}
