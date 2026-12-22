public static class Calls
{
    public static double Twice(Func<double, double> f, double x) => f(f(x));
    public static double Mean(List<double> all) => all.Average();
}
