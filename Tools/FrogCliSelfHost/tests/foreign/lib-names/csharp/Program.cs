using Names;
using static Names.NamesLibrary;
using Action = Names.Action;
using Object = Names.Object;
using Path = Names.Path;

var held = new Object { Handle = 4 };
Console.WriteLine($"{Call(1, 2, 3)} {Object.Make(9)} {held.Object_()} {new Box(held)}");
Console.WriteLine($"{Bytes([1, 2], new Dictionary<string, long> { ["a"] = 1 }, new Path("x", 5, 1), "abc"u8.ToArray())} {Bytes([], new Dictionary<string, long>(), null, [])}");
Console.WriteLine(Each((count, text) => count * 10 + text.Length, new Text([1, 2, 3], new Path("ab", 0, 0)), new Value(7, true)));
Console.WriteLine($"{Keep(() => null, held).Object_()} {Keep(() => new Object(), held).Object_()}");
Console.WriteLine($"{(Go(new Action.Go(Kind.Some)) == new Action.Then(new Action.Go(Kind.Some))).ToString().ToLower()} {(Go(new Action.Stop()) == new Action.Then(new Action.Stop())).ToString().ToLower()} {(Go(new Action.None()) == new Action.Then(new Action.None())).ToString().ToLower()}");
Console.WriteLine($"{Options(new Option(3, [])).Count} {Options(new Option(3, []))[1].Box[0].Some} {(Options(new Option(null, []))[0].Some is null).ToString().ToLower()}");
Console.WriteLine($"{Name("x", Kind.Default)} {Self(new Reader(), true, 0.5)} {new Given().GetType().Name} {new Native().GetType().Name}");
