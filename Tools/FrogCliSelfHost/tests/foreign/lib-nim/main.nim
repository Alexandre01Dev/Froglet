## Every kind of value of club.flet, from Nim: what goes and comes, what is refused, what is let go of.
import std/[sequtils, strutils]
import club
import odd

template refused(what: string, call: untyped) =
  try:
    discard call
    echo what, ": it should have been refused"
  except ClubError as failure:
    echo what, ": ", failure.code, ": ", failure.msg

proc values() =
  echo area(3.0), " ", area(2.0, 5.0), " ", widths(-1, 2, 3, 4, 0.5, true)
  echo greeting("Zoé 🐸", 2, true, some("ça va")), " | ", greeting(), " | ", greeting(times = 3)
  echo turned(Table(`from`: Spot(row: 1, seat: 2), size: 1.5))
  echo next(none(Level)), " ", next(some(Level.master)), " ", half(some(9)), " ", half(none(int))
  let kim = Member(name: "Kim", level: Level.club, seat: some(Spot(row: 3, seat: 4)), friends: @["Zoé", "Lou"], points: {"b": 2, "a": 1}.toOrderedTable)
  let promoted = promote(kim)
  echo promoted
  echo promoted == promote(kim), " ", promoted == kim, " ", hash(promoted) == hash(promote(kim))
  echo ratings(@[kim, promoted])["KIM"], " ", ratings(@[kim])["Kim"].isNone, " ", levels(@[kim, promoted]) == [Level.club, Level.master].toHashSet
  echo byLevel({Level.club: @["a", "b"], Level.master: @[]}.toOrderedTable)
  for ending in endings():
    case ending.kind
    of EndingKind.score: echo "score ", ending.scoreValue1, " ", ending.scoreValue2
    of EndingKind.win: echo ending.winValue, " won"
    else: echo told(ending)
  echo told(Ending.match(@[Ending.draw, Ending.after(Ending.win("x"), none(Level))]))
  echo Ending.after(Ending.win("x"), none(Level)) == Ending.after(Ending.win("x"), none(Level)), " ", Ending.draw == Ending.win("x")
  let deepest = deepest(Folder(name: "a"))
  echo deepest.name, " ", deepest.inside.len, " ", deepest.next.name, " ", deepest.next.next == nil, " ", deepest == deepest(Folder(name: "a"))
  echo reversed(@[1'u8, 2, 0]), " ", reversed(@[]), " ", lambda(1, 2), " ", parse("four")

proc objects() =
  let games = games(2)
  echo games[0] of Timed, " ", Timed(games[1]).seconds, " ", games[1].label
  echo labels(@[Entry(game: games[1]), Entry(game: newGameBlitz(5), note: some("fast"))])
  echo busiest(nil, nil) == nil, " ", busiest(games[0], nil).title
  games[0].play()
  games[0].moves = games[0].moves + 3
  echo busiest(games[0], games[1]).moves, " ", Game.limit, " ", Game.made
  # One object of the library is one of Nim's.
  echo busiest(games[0], games[1]) == games[0], " ", games[0] == games[1], " ", busiest(games[0], nil) in games, " ", [games[0], busiest(games[0], nil)].toHashSet.len
  let clock = newTimed("clock", 2.5)
  echo clock.title, " ", clock.play(2), " ", labelOf(clock), " ", clock.asNamed.asTimed.seconds
  let game: Game = clock
  echo game.label, " ", clock.label
  refused("a move back", clock.play(-1))
  clock.close()
  clock.close()
  refused("a game let go", clock.play(1))
  refused("its title", clock.title)
  refused("a game let go, in a list", labels(@[Entry(game: clock)]))
  refused("a nil game", labels(@[Entry()]))
  refused("a nil game, as a parameter", labelOf(nil))

proc functions() =
  echo each(@["a", "Zoé 🐸"], proc (name: string, place: int): int =
    echo name, " ", place
    place + 1)
  echo chosen(games(4), proc (game: Game): bool = game of Timed).mapIt(it.title)
  echo changed(Member(name: "Lou"), proc (member: Member): Member =
    result = member
    result.rating = some(member.rating.get(0) + 1)).rating
  echo played(proc (): Game = newGame("new", 4)), " ", played(proc (): Game = nil)
  echo attempt(proc () = discard), " | ", attempt(proc () = raise newException(ValueError, "no")), " | ", attempt(proc () = discard parse(""))
  # What a function raises comes out as itself.
  try:
    discard each(@["a"], proc (name: string, place: int): int = raise newException(ValueError, name & " is wrong\0, é \xff"))
  except ValueError as wrong:
    echo "ValueError: ", wrong.msg.escape
  try:
    discard each(@["a"], proc (name: string, place: int): int = @[1, 2][place + 5])
  except IndexDefect as wrong:
    echo "IndexDefect: ", wrong.msg
  refused("then a call as usual", parse(""))
  refused("a nil function", each(@[], nil))

  var rung: seq[int]
  let bell = newBell(proc (number: int) =
    if number == 3: raise newException(KeyError, "enough")
    rung.add(number))
  bell.press()
  bell.press()
  try:
    bell.press()
  except ClubError as wrong:
    echo wrong.code, ": ", wrong.msg, " ", wrong.parent of KeyError
  bell.silence()
  echo rung
  var count = 0
  echo each(newSeqWith(100000, "x"), proc (name: string, place: int): int = (inc count; 1)), " ", count
  proc nested(depth: int): int =
    if depth == 0: parse("four") else: each(@["x"], proc (name: string, place: int): int = nested(depth - 1))
  echo nested(50)

proc refusals() =
  refused("no number", parse(""))
  refused("a UInt64 above the greatest Int", widths(0, 0, 0, high(uint64), 0, false))
  refused("half a letter", greeting("\xf0\x9f"))
  let folder = new Folder
  folder[] = Folder(name: "it is in itself", next: folder)
  refused("a value without end", deepest(folder[]))
  folder.next = nil
  let many = "🐸".repeat(100000)
  echo greeting(many) == "hello " & many, " ", reversed(newSeq[byte](1000000)).len, " ", greeting("a\0b") == "hello a\0b", " ", half(some(low(int)))

var wrong: array[8, int]

proc turns(number: int) {.thread.} =
  let title = "g" & $number
  for turn in 0 ..< 1000:
    let game = newGame(title, turn)
    if game.play(1) != turn + 1 or game.title != title:
      inc wrong[number]
    # A function that calls the library, while the others wait for it.
    if each(@["a", "b"], proc (name: string, place: int): int = half(some(turn)).get + place) != turn div 2 * 2 + 1:
      inc wrong[number]
    try:
      discard game.play(-1)
      inc wrong[number]
    except ClubError as failure:
      if failure.code != "NO_WAY_BACK": inc wrong[number]
    try:
      discard each(@["a"], proc (name: string, place: int): int = raise newException(ValueError, $number & " " & $turn))
      inc wrong[number]
    except ValueError as failure:
      if failure.msg != $number & " " & $turn: inc wrong[number]

proc threads() =
  var all: array[8, Thread[int]]
  for number, thread in all.mpairs:
    createThread(thread, turns, number)
  joinThreads(all)
  echo "8 threads: ", wrong.foldl(a + b), " wrong answers"

# A bell that another thread presses: its function stays with the one that gave it.
var shared: pointer

proc pressed() {.thread.} =
  {.cast(gcsafe).}:
    let bell = cast[Bell](shared)
    try:
      discard bell.press()
      echo "it should have been refused"
    except ClubError as failure:
      echo failure.code, ": ", failure.msg

proc elsewhere() =
  let bell = newBell(proc (number: int) = echo "pressed")
  shared = cast[pointer](bell)
  var thread: Thread[void]
  createThread(thread, pressed)
  joinThread(thread)
  bell.press()

type Stats = object
  size, allocator: uint32
  bytes, peakBytes, allocations, liveBlocks: uint64

proc sharedRuntime(runtime: ptr pointer): int32 {.importc: "club_runtime_shared", cdecl.}
proc collect(runtime: pointer, budget: uint64): uint64 {.importc: "club_memory_collect", cdecl, discardable.}
proc trim(runtime: pointer, bytes: uint64): uint64 {.importc: "club_memory_trim", cdecl, discardable.}
proc stats(runtime: pointer, stats: ptr Stats): int32 {.importc: "club_memory_stats", cdecl.}
var runtime: pointer

proc live(): int =
  ## How much the library holds.
  if runtime == nil: discard sharedRuntime(addr runtime)
  GC_fullCollect()
  var now = Stats(size: uint32(sizeof(Stats)))
  collect(runtime, 0)
  trim(runtime, 0)
  discard stats(runtime, addr now)
  int(now.liveBlocks)

proc few(count: int): string =
  ## Without ORC, Nim's collector may leave some for the next time.
  if count <= (if defined(gcRefc): 200 else: 0): "none" else: $count

proc memory() =
  let before = live()
  for _ in 1 .. 100000: discard newGame("dropped")
  echo "100000 games dropped, left: ", few(live() - before)
  for _ in 1 .. 100000: discard each(@["a"], proc (name: string, place: int): int = 1)
  for _ in 1 .. 1000:
    let bell = newBell(proc (number: int) = discard)
    bell.press()
    discard games(20)
    discard played(proc (): Game = newGame("new"))
  echo "functions, lists of games and answers dropped, left: ", few(live() - before)

values()
objects()
functions()
refusals()
threads()
elsewhere()
awkward()
memory()
