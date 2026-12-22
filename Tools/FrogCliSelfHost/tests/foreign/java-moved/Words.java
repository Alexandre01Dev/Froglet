import java.util.List;

public class Words {
    public static List<String> of(String text) { return List.of(text.split(" ")); }
    /** What a class of the program reads beside itself. */
    public static boolean isAlone() { return !new java.io.File("Words.java").exists(); }
}
