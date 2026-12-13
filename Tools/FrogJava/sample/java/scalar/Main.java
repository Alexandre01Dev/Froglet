package scalar;

import com.acme.scalar.Scalar;
import dev.froglet.FrogletException;

/** Calls sample/scalar.flet through its generated class: the same program for both engines (scripts/test-engines.sh). */
public final class Main {
    private Main() {
    }

    public static void main(String[] args) {
        System.out.println("score " + Scalar.score(5, 2));
        System.out.println("ratio " + Scalar.ratio(2, 1));
        System.out.println("perfect " + Scalar.perfect(0) + " " + Scalar.perfect(3));
        System.out.println("label " + Scalar.label("Ada", 3));
        System.out.println("area " + Scalar.area(7) + " " + Scalar.area(3, 4));
        try {
            Scalar.grow(5);
            System.out.println("grow no failure");
        } catch (FrogletException failure) {
            System.out.println("grow " + failure.code());
        }
        try {
            Scalar.divide(1, 0);
            System.out.println("divide no failure");
        } catch (FrogletException failure) {
            System.out.println("divide " + failure.code());
        }
        System.out.println("calls " + Scalar.callCount());
        long total = 0;
        for (int i = 0; i < 1000; i++) {
            total += Scalar.sum(i);
        }
        System.out.println("sums " + total);
    }
}
