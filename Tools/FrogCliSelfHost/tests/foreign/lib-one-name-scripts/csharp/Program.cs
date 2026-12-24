using Twice;
using static Twice.TwiceLibrary;

Box box = new(1);
Tall tall = new(2);
box.Value = 5;
Console.WriteLine($"C# {MaxHeight()} {MaxHeight2()} {Usage(1, 2)} {Server().PortNumber}{Server().PortNumber2} {box.Value} {box.SetValue(4)} {box.Value} {box.GetValue()} {box.MaxHeight()} {tall.MaxHeight()} {tall.MaxHeight2()} {Level(1)}");
Console.WriteLine($"C# {Mixed(new RgbColor2(1, 2)).Red} {new IOBox().Size()} {Larger(new IoBox2()).Twice()}");
