// frog build --lib --for swift scoring.flet && swift run --package-path swift
import Scoring

let kim = try Card(player: "Kim")
let lou = try Card(player: "Lou")
print(try kim.add(jump: Jump(distance: 120, height: 30, clean: true)), "points for", kim.player, try kim.medal()!)
try lou.add(jump: Jump(distance: 80, height: 5, clean: false))
print("the best first:", try podium(cards: [lou, kim]))
do {
    try lou.add(jump: Jump(distance: -5, height: 0, clean: false))
} catch let foul as ScoringError {
    print(foul)
}
