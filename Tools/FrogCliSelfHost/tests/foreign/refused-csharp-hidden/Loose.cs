using System.Text;

if (args.Length > 3) { Console.WriteLine("many"); }
Console.WriteLine(Add(1, 2));
var built = new StringBuilder { Capacity = 5 };

int Add(int a, int b) => a + b;

static string Greet(string name)
{
    return "Hello " + name;
}
