import std/[macros, strscans, strutils]

macro table(file: static string): untyped =
  result = newStmtList()
  for line in staticRead(file).strip.splitLines:
    var name: string
    var level, chance: int
    if not scanf(line, "drop $w at level $i chance $i%$.", name, level, chance):
      error("not a reward: " & line)
    let reward = ident(name)
    result.add quote do:
      proc `reward`*(level, roll: int): bool =
        level >= `level` and roll in 0 .. 99 and roll < `chance`

table "rewards.loot"
