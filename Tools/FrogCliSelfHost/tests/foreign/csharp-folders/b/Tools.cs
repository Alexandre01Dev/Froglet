namespace B;

public record Item(int Number);
public static class Tools { public static string Who() => "b"; public static Item Make(int number) => new(number); }
