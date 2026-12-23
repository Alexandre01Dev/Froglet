import java.util.Arrays;
import tools.Size;
import tools.Tools;

public class Main {
    public static void main(String[] args) {
        Tools.each(Arrays.asList(new Size(2, 3), new Size(4, 5)), size -> System.out.println(size + " " + Tools.area(size)));
    }
}
