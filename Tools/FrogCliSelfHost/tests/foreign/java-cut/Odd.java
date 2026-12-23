import java.util.*;

public class Odd {
    public static String half() { return "\uD83D"; }
    public static char high() { return '\uD83D'; }
    public static String whole() { return "\uD83D\uDC38"; }
    public static Object itself() { List<Object> list = new ArrayList<>(); list.add(list); return list; }
    public static String type(Object o) { return o.getClass().getSimpleName(); }
}
