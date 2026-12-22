import java.util.List;

public class Things {
    public static int twice(int n) { return n * 2; }
    private static int secret() { return 1; }
    static int inPackage() { return 2; }
    /** An exception is no value: Froglet has them as errors. */
    public static String explain(IllegalStateException error) { return error.getMessage(); }
    public static void take(Missing what) { }
    public static class Thing {
        public class Inside { }
        private int hidden() { return 3; }
        public int seen() { return 4; }
    }
    public static Thing thing() { return new Thing(); }
}
