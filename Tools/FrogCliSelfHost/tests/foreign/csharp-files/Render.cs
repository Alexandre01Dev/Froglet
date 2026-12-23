using Drawing;

/// <summary>Draws what Shapes.cs has.</summary>
public static partial class Render
{
    public static void Put(Canvas canvas, Shape shape, Point at) => canvas.shapes.Add((shape, at));

    public static string Draw(Canvas canvas) => string.Join(", ", canvas.shapes.Select(one => one.shape.Shown(one.at)));

    public static Point Middle(IEnumerable<Point> points) => new(points.Average(point => point.X), points.Average(point => point.Y));

    public static Shape Largest(Canvas canvas) => canvas.shapes.MaxBy(one => one.shape.Area()).shape;
}
