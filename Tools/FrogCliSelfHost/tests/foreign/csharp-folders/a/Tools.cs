namespace A;

public record Item(string Name);
public static class Tools { public static string Who() => "a"; public static Item Make(string name) => new(name); }
