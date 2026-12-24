# frog build --lib --for python scoring.flet && PYTHONPATH=build/python python3 python/main.py
from scoring import Card, Jump, ScoringError, podium

kim, lou = Card("Kim"), Card("Lou")
print(kim.add(Jump(120, 30, clean=True)), "points for", kim.player, kim.medal())
lou.add(Jump(80, 5, clean=False))
print("the best first:", podium([lou, kim]))
try:
    lou.add(Jump(-5, 0, clean=False))
except ScoringError as foul:
    print(foul)
