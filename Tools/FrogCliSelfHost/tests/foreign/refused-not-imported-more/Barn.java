import java.time.LocalDate;

public class Barn {
    private final String name;
    public Barn(String name) { this.name = name; }
    public String greet() { return "hi " + name; }
    public static Barn make() { return new Barn("bob"); }
    public static LocalDate built() { return LocalDate.of(1999, 12, 31); }
}
