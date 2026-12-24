import java.util.ArrayList;
import java.util.List;
import java.util.function.Predicate;

/** Plane geometry. */
public class Geometry {
    /** How many sides a square has. */
    public static final int SIDES = 4;

    /** The area of a rectangle. */
    public static double area(double width, double height) {
        if (width < 0 || height < 0)
            throw new IllegalArgumentException("a side cannot be " + Math.min(width, height));
        return width * height;
    }

    /** A place of the plane. */
    public record Point(double x, double y) { }

    /** A path, drawn from one point to the next. */
    public static class Path {
        private final List<Point> points = new ArrayList<>();

        /** Goes on to a point, and gives the path back. */
        public Path to(Point next) {
            points.add(next);
            return this;
        }

        public double length() {
            double sum = 0;
            for (int k = 1; k < points.size(); k++)
                sum += Math.hypot(points.get(k).x() - points.get(k - 1).x(), points.get(k).y() - points.get(k - 1).y());
            return sum;
        }

        /** The points that `wanted` accepts. */
        public List<Point> those(Predicate<Point> wanted) {
            return points.stream().filter(wanted).toList();
        }
    }
}
