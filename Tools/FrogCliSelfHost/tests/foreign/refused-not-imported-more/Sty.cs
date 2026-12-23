public class Pig
{
    public string Greet() => "hi";
}

public static class Sty
{
    public static Pig Make() => new Pig();
}
