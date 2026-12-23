public class Shelf(int room)
{
    readonly List<string> things = [];
    public void Put(string thing) { if (things.Count < room) things.Add(thing); }
    public Memory<string> All() => things.ToArray();
    public List<T> Sorted<T>() => [];
    public StringWriter Listed() => new();
    public static ref int Largest(Shelf shelf) => throw new NotSupportedException();
}
