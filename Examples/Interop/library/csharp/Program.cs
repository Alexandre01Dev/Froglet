// frog build --lib --for csharp scoring.flet && dotnet run --project csharp
using Scoring;

using var kim = new Card("Kim");
using var lou = new Card("Lou");
Console.WriteLine($"{kim.Add(new Jump(120, 30, Clean: true))} points for {kim.Player} {kim.Medal()}");
lou.Add(new Jump(80, 5, Clean: false));
Console.WriteLine($"the best first: {string.Join(", ", ScoringLibrary.Podium([lou, kim]))}");
try
{
    lou.Add(new Jump(-5, 0, Clean: false));
}
catch (ScoringException foul)
{
    Console.WriteLine($"{foul.Code}: {foul.Message}");
}
