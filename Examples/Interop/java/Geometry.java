/** Plane geometry. */
public class Geometry {
    /** How many sides a square has. */
    public static final int SIDES = 4;

    /** The area of a rectangle. */
    public static double area(double width, double height) {
        return width * height;
    }

    /** What to say of a shape. */
    public static String describe(String name, double area) {
        return name + ": " + area + " m²";
    }
}
