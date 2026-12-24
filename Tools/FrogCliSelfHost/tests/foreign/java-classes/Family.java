import java.util.ArrayList;
import java.util.List;

/** Classes made from others, in the ways Java has. */
public class Family {
    /** What moves, and gives itself back moved. */
    public interface Moving {
        Moving moved(double by);
        double at();
        /** Written once, for all of them. */
        default String where() { return "at " + at(); }
        static Moving still() { return new Still(); }
    }
    /** Not public: its objects are known by their interface. */
    static class Still implements Moving {
        public Moving moved(double by) { return this; }
        public double at() { return 0; }
        @Override public String toString() { return "still"; }
    }
    public interface Named { String name(); String say(Object what); String say(long times); }
    /** An interface made from two. */
    public interface Animal extends Moving, Named { int legs(); }

    /** Answers with its own type, where the interface says Moving. */
    public static class Frog implements Animal {
        private final String name;
        protected final double at;
        public Frog(String name, double at) { this.name = name; this.at = at; }
        @Override public Frog moved(double by) { return new Frog(name, at + by); }
        @Override public double at() { return at; }
        @Override public String name() { return name; }
        @Override public int legs() { return 4; }
        @Override public String say(Object what) { return name + " says " + what; }
        @Override public String say(long times) { return name + " says " + times + " times"; }
        public String jump() { return name + " jumps"; }
        @Override public String toString() { return "Frog(" + name + ", " + at + ")"; }
        public static final int LEGS = 4;
        public static Frog named(String name) { return new Frog(name, 0); }
    }
    /** Answers with a class that is not public: its method is the interface's. */
    public static class Rock implements Moving {
        @Override public Still moved(double by) { return new Still(); }
        @Override public double at() { return -1; }
    }
    public static class TreeFrog extends Frog implements Comparable<TreeFrog>, Named {
        public TreeFrog(String name) { super(name, 10); }
        @Override public TreeFrog moved(double by) { return new TreeFrog(name() + "'"); }
        public double height() { return at; }
        @Override public int compareTo(TreeFrog other) { return name().compareTo(other.name()); }
    }

    /** An interface with a type parameter, which Froglet does not see. */
    public interface Box<T> { T open(); void put(T what); }
    public static class TextBox implements Box<String> {
        private String text;
        public TextBox(String text) { this.text = text; }
        @Override public String open() { return text; }
        @Override public void put(String what) { text = what; }
    }
    public static String openBox(Box<String> box) { return "<" + box.open() + ">"; }

    public static abstract class Tool {
        public abstract String use();
        public String twice() { return use() + use(); }
        public static Tool hammer() { return new Tool() { @Override public String use() { return "bang "; } }; }
    }
    public static class Saw extends Tool { @Override public String use() { return "zzz "; } }

    public enum Size implements Named {
        SMALL, LARGE;
        @Override public String say(Object what) { return this + ": " + what; }
        @Override public String say(long times) { return this + " x" + times; }
    }

    public static double walk(List<? extends Moving> all) { double sum = 0; for (Moving one : all) sum += one.moved(1).at(); return sum; }
    public static String call(Named one) { return one.name() + "/" + one.say(2) + "/" + one.say("hi"); }
    public static Animal animal(boolean high) { return high ? new TreeFrog("tree") : new Frog("pond", 1); }
    public static List<Moving> pond() { return new ArrayList<>(List.of(new Frog("a", 1), new TreeFrog("b"), new Still())); }
}
