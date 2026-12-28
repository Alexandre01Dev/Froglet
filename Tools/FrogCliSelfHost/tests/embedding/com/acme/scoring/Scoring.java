package com.acme.scoring;

import dev.froglet.FrogletModule;
import dev.froglet.embed.EmbeddedModule;
import java.util.List;
import java.util.function.Supplier;

/**
 * The class {@code frog build --java} makes of Tools/FrogJava/sample/scoring.flet, written by hand: the self-compiled
 * frog has no generator yet, and what is tested is FletVm's embedding library under the Java runtime.
 */
public final class Scoring {
    static final EmbeddedModule M = EmbeddedModule.open(Scoring.class, "Scoring.fletbc", "Scoring", new String[] {
        "score", "banner", "average", "shout", "valid", "disqualify", "callCount", "rules", "best", "counterNew",
        "counterWithPoints", "counterAdd", "counterName", "counterTotal", "counterSetTotal" });

    private Scoring() {}

    static <T> T call(int index, Runnable arguments, Supplier<T> result) {
        M.enter();
        try {
            arguments.run();
            M.invoke(index);
            return result.get();
        } finally {
            M.exit();
        }
    }

    public static FrogletModule module() {
        return M;
    }

    public static long score(long hits, long misses) {
        return call(0, () -> { M.arg(hits); M.arg(misses); }, M::resultLong);
    }

    public static String banner(String name, long points) {
        return call(1, () -> { M.arg(name); M.arg(points); }, M::resultString);
    }

    public static Double average(List<Double> jumps) {
        return call(2, () -> M.argList(jumps), M::resultBoxedDouble);
    }

    public static List<String> shout(List<String> names) {
        return call(3, () -> M.argList(names), () -> M.resultList(null, 'S'));
    }

    public static boolean valid(double length) {
        return call(4, () -> M.arg(length), M::resultBoolean);
    }

    public static void disqualify(String name) {
        call(5, () -> M.arg(name), () -> null);
    }

    public static long callCount() {
        return call(6, () -> {}, M::resultLong);
    }

    public static String rules() {
        return call(7, () -> {}, M::resultString);
    }

    public static Counter best(List<Counter> counters) {
        return call(8, () -> M.argList(counters, counter -> counter.handle), () -> Counter.of(M.resultHandle()));
    }
}
