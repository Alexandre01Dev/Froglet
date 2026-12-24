/// The compiler is run where .NET has no cultures, as in many containers.
public static class Prices
{
    public static string Shown(double price) => price.ToString("0.00");
}
