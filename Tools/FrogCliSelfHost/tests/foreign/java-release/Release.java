import java.io.InputStream;
import java.util.Arrays;
import java.util.List;
import java.util.function.Function;

public class Release {
    /** The Java that this very class is compiled for: its class file says it. */
    public static int target() throws Exception {
        try (InputStream file = Release.class.getResourceAsStream("Release.class")) {
            byte[] head = new byte[8];
            return file.read(head) == 8 ? head[7] - 44 : 0;
        }
    }
    public interface Greeter { String greet(String name); default Greeter twice() { return name -> greet(greet(name)); } }
    public static String greeted(Greeter greeter, List<String> names) { return greeter.twice().greet(names.get(0)); }
    public static List<Integer> lengths(List<String> words, Function<String, Integer> length) {
        Integer[] all = new Integer[words.size()];
        for (int k = 0; k < all.length; k++) all[k] = length.apply(words.get(k));
        return Arrays.asList(all);
    }
}
