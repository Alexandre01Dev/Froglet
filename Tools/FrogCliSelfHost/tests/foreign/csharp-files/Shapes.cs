namespace Drawing;

/// <summary>A place on the canvas.</summary>
public record Point(double X, double Y);

public enum Ink { Black, Green }

public abstract class Shape
{
    public abstract double Area();
    public Ink Ink { get; set; }
}

public class Square(double side) : Shape
{
    public double Side => side;
    public override double Area() => side * side;
}

public class Canvas
{
    internal readonly List<(Shape shape, Point at)> shapes = [];
    public int Count => shapes.Count;
    // Written in another file, which uses this one.
    public string Drawn() => Render.Draw(this);
}
