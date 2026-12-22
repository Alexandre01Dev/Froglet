import java.util.*;
import price_rules.*;

public class Types {
    public static void main(String[] args) {
        System.out.println(PriceRulesLib.unique(Arrays.asList("b", "a", "b", "c"), new HashSet<>(Arrays.asList("c"))));
        Map<String, List<Long>> all = new LinkedHashMap<>();
        all.put("x", Arrays.asList(1L, null));
        all.put("y", new ArrayList<Long>());
        System.out.println(PriceRulesLib.turned(all));
        List<Float> parts = PriceRulesLib.small(Arrays.asList(1, -2), Arrays.asList(0.5f, 0.1f), Arrays.asList(255L, 0L));
        System.out.println(parts + " " + parts.get(1).getClass().getSimpleName());
        System.out.println(PriceRulesLib.fold(Arrays.asList(1L, 2L, 3L), 10, (a, b) -> a * b));
        System.out.println(PriceRulesLib.lazily(() -> null, () -> System.out.println("done"), (s, n) -> s.length() == n));
        System.out.println(PriceRulesLib.kinds(Arrays.asList(Kind.Net, null, Kind.Gross(1.2)), new Rate("base", Arrays.asList(5L))));
        System.out.println(PriceRulesLib.kinds(new ArrayList<Kind>(), null));
        PriceRules mine = new PriceRules();
        System.out.println((PriceRulesLib.kept(Arrays.asList(mine)).get(0) == mine) + " " + mine.getUsed() + " " + mine);
        System.out.println(PriceRulesLib.table() + " " + PriceRulesLib.maybe(4L, null, 1.0, "") + " " + PriceRulesLib.maybe(4L, true, null, null));
        List<Long> steps = new ArrayList<>(Arrays.asList(1L));
        Rate rate = new Rate("copied", steps);
        steps.add(2L);
        rate.getSteps().add(3L);
        System.out.println(rate + " " + rate.equals(new Rate("copied", Arrays.asList(1L))));
        Label label = new Label("a");
        System.out.println(label + " " + label.text() + " " + label.equals(new Label("a")) + " " + label.equals(new Label("b")) + " " + label.copied().text()
            + " " + label.kinds() + " " + label.isStruct() + " " + label.show() + " " + label.hash() + " " + label.variant());
        System.out.println(PriceRulesLib.textOf(label));
        PriceRulesLib.starts();
        System.out.println("started");
        System.out.println(PriceRulesLib.waits());
        try {
            PriceRulesLib.deep(3);
        } catch (dev.froglet.FrogletException error) {
            System.out.println(error.code());
            for (StackTraceElement call : error.getStackTrace()) {
                if (!call.getClassName().startsWith("dev.froglet")) System.out.println("  at " + call.getMethodName() + " (" + call.getFileName() + ":" + call.getLineNumber() + ")");
            }
        }
    }
}
