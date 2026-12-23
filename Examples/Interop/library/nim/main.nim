# frog build --lib --for nim scoring.flet && cd nim && nim c -r --path:../build/nim/scoring/src main.nim
import scoring

let
  kim = newCard("Kim")
  lou = newCard("Lou")
echo kim.add(Jump(distance: 120, height: 30, clean: true)), " points for ", kim.player, " ", kim.medal.get
lou.add(Jump(distance: 80, height: 5))
echo "the best first: ", podium(@[lou, kim])
try:
  lou.add(Jump(distance: -5))
except ScoringError as foul:
  echo foul.code, ": ", foul.msg
