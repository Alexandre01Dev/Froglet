using Drawing;

public static partial class Render
{
    /// <summary>A circle, of a class of this file.</summary>
    public static Shape Circle(double radius) => new Circle(radius);

    public static Ink Other(Ink ink) => ink == Ink.Black ? Ink.Green : Ink.Black;
}

class Circle(double radius) : Shape
{
    public override double Area() => 3 * radius * radius;
}
