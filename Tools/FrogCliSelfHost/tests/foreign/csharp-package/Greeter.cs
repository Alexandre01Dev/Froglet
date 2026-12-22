#:package Tiny.Greeting@2.0.0
using Tiny;

public static class Greeter
{
    public static string Greet(string name) => Greeting.To(name) + "!";
}
