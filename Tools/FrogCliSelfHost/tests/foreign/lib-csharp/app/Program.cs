// Every kind of value of club.flet, from C#: what goes and comes, what is refused, what is let go of.
using Club;
using static Club.ClubLibrary;

static void Refused(string what, Action call)
{
    try
    {
        call();
        Console.WriteLine($"{what}: should have been refused");
    }
    catch (Exception wrong)
    {
        Console.WriteLine($"{what}: {wrong.GetType().Name}: {wrong.Message.Split('\n')[0]}");
    }
}

static string Shown<T>(IEnumerable<T> values) => $"[{string.Join(", ", values)}]";

Console.WriteLine($"{Area(3)} {Area(2, 5)} {Widths(-1, 2, 3, 4, 0.5f, true)}");
Console.WriteLine($"{Greeting()} | {Greeting("Zoé 🐸", 2, true, "ça va")} | {Greeting(note: "x")}");
Console.WriteLine(Turned(new Table(new Spot(1, 2), false, 1.5f)));
Console.WriteLine($"{Next(null)} {Next(Level.Club)} {Next(Level.Master) is null} {Half(9)} {Half(null) is null}");

var kim = new Member("Kim", Level.Club, null, new Spot(3, 4), ["Zoé", "Lou"], new Dictionary<string, long> { ["a"] = 1, ["b"] = 2 });
var promoted = Promote(kim);
Console.WriteLine($"{promoted.Name} {promoted.Level} {promoted.Rating} {promoted.Seat is null} {Shown(promoted.Friends)} {Shown(promoted.Points)}");
Console.WriteLine($"{Shown(Ratings([kim, promoted]))} {Shown(Levels([kim]))} {ByLevel(new Dictionary<Level, List<string>> { [Level.Club] = ["a", "b"], [Level.Master] = [] })}");
Console.WriteLine(Shown(Endings().Select(Told)));
Console.WriteLine(Told(new Ending.Match([new Ending.Draw(), new Ending.After(new Ending.Win("x"), null)])));
foreach (var ending in Endings())
{
    if (ending is Ending.Draw) Console.WriteLine("a draw");
    if (ending is Ending.Score(var points, var share)) Console.WriteLine($"score {points} {share}");
}
var deepest = Deepest(new Folder("a", [], null));
Console.WriteLine($"{deepest.Name} {deepest.Inside.Count} {deepest.Next?.Name}");

var games = Games(2);
Console.WriteLine($"{Shown(games.Select(game => game.GetType().Name))} {((Timed)games[1]).Seconds} {games[1].Label()}");
Console.WriteLine(Shown(Labels([new Entry(games[1], null), new Entry(Game.Blitz(5), "fast")])));
Console.WriteLine($"{Busiest(null, null) is null} {Busiest(games[0], null)?.Title}");
games[0].Play();
games[0].Moves += 3;
Console.WriteLine($"{Busiest(games[0], games[1])?.Moves} {Game.Limit()} {Game.Made}");
using (var clock = new Timed("clock", 2.5))
{
    INamed named = clock;
    Console.WriteLine($"{clock.Title} {clock.Play(2)} {LabelOf(clock)} {named.Label()}");
    Refused("a move back", () => clock.Play(-1));
}

Console.WriteLine(Each(["a", "Zoé 🐸"], (name, place) => { Console.WriteLine($"{name} {place}"); return name.Length; }));
Console.WriteLine(Shown(Chosen(games, game => game is Timed).Select(game => game.Title)));
Console.WriteLine(Changed(kim, member => member with { Rating = (member.Rating ?? 0) + 1 }).Rating);
Console.WriteLine($"{Played(() => new Game("new", 4))} {Played(() => null)}");
Console.WriteLine($"{Attempt(() => { })} | {Attempt(() => throw new InvalidOperationException("no"))} | {Attempt(() => Parse(""))}");
var rung = new List<long>();
var bell = new Bell(rung.Add);
bell.Press();
await Task.Run(bell.Press);
bell.Silence();
bell.Press();
Console.WriteLine(Shown(rung));

static WeakReference Rung()
{
    var ring = new object();
    using var bell = new Bell(_ => ring.ToString());
    bell.Press();
    return new WeakReference(ring);
}
var ring = Rung();
Half(1);
GC.Collect();
Console.WriteLine($"gone with the bell: {!ring.IsAlive}");
Console.WriteLine(Each(Enumerable.Repeat("x", 100000), (_, _) => 1));

Console.WriteLine($"{Shown(Reversed([1, 2, 0]))} {Reversed([]).Length} {Lambda(1, 2)} {Parse("four")}");

Refused("no number", () => Parse(""));
Refused("a UInt64 above the greatest Int", () => Widths(0, 0, 0, ulong.MaxValue, 0, false));
Refused("a null text", () => Parse(null!));
Refused("a null game", () => LabelOf(null!));
Refused("a null function", () => Each(["a"], null!));
Refused("a function that fails", () => Each(["a"], (name, place) => throw new KeyNotFoundException(name)));
Refused("a null list", () => Ratings(null!));
Refused("a null in a list", () => Told(new Ending.Match([null!])));
Refused("half a letter", () => Greeting("\ud800"));
Refused("a level of 3", () => Next((Level)3));
Refused("a level of 3 in a member", () => Promote(kim with { Level = (Level)3 }));
var gone = new Game("gone");
gone.Dispose();
gone.Dispose();
Refused("a game let go", () => gone.Play());
Refused("a game let go, in a list", () => Labels([new Entry(gone, null)]));
try
{
    Parse("");
}
catch (ClubException wrong) when (wrong.Code == "EMPTY")
{
    Console.WriteLine($"its code: {wrong.Code}");
}
var many = string.Concat(Enumerable.Repeat("🐸", 100000));
Console.WriteLine($"{Greeting(many) == $"hello {many}"} {Reversed(new byte[1000000]).Length}");

var wrongAnswers = 0;
Parallel.For(0, 20000, number =>
{
    // Never disposed: the collector lets go of it, on its own thread.
    var game = new Game($"g{number}", number);
    if (game.Play() != number + 1 || game.Title != $"g{number}") Interlocked.Increment(ref wrongAnswers);
    // A function that calls the library, while the others wait for it.
    if (Each(["a", "b"], (name, place) => Half(number)!.Value + place) != number / 2 * 2 + 1) Interlocked.Increment(ref wrongAnswers);
    try
    {
        game.Play(-1);
        Interlocked.Increment(ref wrongAnswers);
    }
    catch (ClubException wrong)
    {
        if (wrong.Code != "NO_WAY_BACK") Interlocked.Increment(ref wrongAnswers);
    }
});
GC.Collect();
GC.WaitForPendingFinalizers();
Console.WriteLine($"many threads: {wrongAnswers} wrong answers");
