using Drawing;

// No program imports it: Render.cs uses its extension method.
static class Helpers
{
    public static string Shown(this Shape shape, Point at) => $"{shape.Ink} {shape.GetType().Name} at {at.X:0}:{at.Y:0}";
}
