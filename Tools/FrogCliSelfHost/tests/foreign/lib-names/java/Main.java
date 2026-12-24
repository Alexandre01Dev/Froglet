import java.util.*;
import names.*;

public class Main {
    public static void main(String[] args) {
        names.Object held = new names.Object();
        held.setHandle(4);
        System.out.println(Names.call(1, 2, 3) + " " + names.Object.make(9) + " " + held.object() + " " + new Box(held));
        System.out.println(Names.bytes(Arrays.asList(1L, 2L), Collections.singletonMap("a", 1L), new Path("x", 5, 1), new byte[] {1, 2, 3}) + " "
            + Names.bytes(new ArrayList<Long>(), new HashMap<String, Long>(), null, new byte[0]));
        System.out.println(Names.each((count, text) -> count * 10 + text.length(), new Text(Arrays.asList(1L, 2L, 3L), new Path("ab", 0, 0)), new Value(7, true)));
        System.out.println(Names.keep(() -> null, held).object() + " " + Names.keep(() -> new names.Object(), held).object());
        Action some = Action.Go(Kind.Some);
        System.out.println(Names.go(some).equals(Action.Then(some)) + " " + Names.go(Action.Stop).equals(Action.Then(Action.Stop)) + " " + Names.go(Action.None).equals(Action.Then(Action.None)));
        List<Option> none = new ArrayList<>();
        System.out.println(Names.options(new Option(3L, none)).size() + " " + Names.options(new Option(3L, none)).get(1).getBox().get(0).getSome() + " "
            + (Names.options(new Option(null, none)).get(0).getSome() == null));
        System.out.println(Names.name("x", Kind.Default) + " " + Names.self(new Reader(), true, 0.5) + " " + new Given().getClass().getSimpleName() + " " + new Native().getClass().getSimpleName());
    }
}
