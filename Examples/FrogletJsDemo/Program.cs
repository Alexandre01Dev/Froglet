using System;
using System.IO;

namespace FrogletJsDemo;

internal static class Program
{
    private static int Main(string[] args) => DemoGenerator.Run(args, Console.Out, Console.Error);
}
