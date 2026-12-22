import dev.froglet.FrogletException;

public class Main {
    public static void main(String[] args) {
        System.out.println("java starts");
        System.out.println(left.Left.count() + " " + right.Right.count() + " " + left.Left.count() + " " + right.Right.count());
        System.out.println(new left.Item("a").shown() + ", " + new right.Item("b").shown());
        for (int k = 0; k < 2; k++) {
            try {
                broken.Broken.read();
            } catch (FrogletException error) {
                System.out.println(error.code() + ": " + error.getMessage());
            }
        }
        try {
            left.Left.count();
            throw new IllegalStateException("a program's own exception");
        } catch (IllegalStateException error) {
            System.out.println(error.getMessage());
        }
    }
}
