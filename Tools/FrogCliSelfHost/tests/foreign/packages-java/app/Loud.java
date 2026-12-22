import org.example.tiny.Words;

public final class Loud {
    private Loud() {}

    public static String greet(String name) {
        return Words.shout("hello " + name);
    }
}
