## words.flet and names.flet, two libraries more in the same program: names that Nim, or the code of the packages, has a use for.
import std/sequtils
import words
from names import nil

proc awkward*() =
  let score = score(Score(points: 1, userId: "abc", userId2: 9))
  echo score.points, " ", score.userId, " ", score.userId2
  echo error(Error(code: 40, message: some("text")), 2), " ", empty(Empty(), @[]) == Empty()
  echo typeProtocol(Type.`type`, 1, 2, "len", true, 4, 2, 3), " ", Type.none
  let grid = grid(Grid(corners: {Cell(row: 1, column: -300): "a", Cell(row: 2): "b"}.toOrderedTable, marks: [Cell(row: 5)].toHashSet,
    by: {true: @[none(Cell), some(Cell(row: 7))]}.toOrderedTable))
  echo grid.corners, " ", grid.marks, " ", grid.seen.isNone, " ", grid.by
  let strings = strings(String(string: "x", int: 1, bytes: some(@[1'u8])))
  echo strings.string, " ", strings.int, " ", strings.bytes, " ", strings.lines
  echo resultValue(Result.err(Error(code: 1))).optionalValue.errValue.code

  let closers = closers()
  for closer in closers:
    if closer.asSocket != nil: echo "a socket ", closer.asSocket.url, " ", closer.asSocket.file, " ", closer.asSocket
    elif closer.asFile != nil: echo closer.asFile
    else: echo "what the library keeps to itself ", closer.code
  echo closeAll(closers, proc (closer: Closer): Closer =
    let file = closer.asFile
    if file == nil: return closer
    file.close()), " ", File.openFiles
  let file = newFile("url")
  echo file.read(1), " ", file.read(1, 2), " ", newFileOf("free")
  file.close()
  try:
    file.close()
  except WordsError as wrong:
    echo wrong.code
  file.letGo()
  echo call(proc (n: int): int = n * 2, proc (): string = "given")

  let held = names.newObject()
  names.`handle=`(held, 4)
  echo names.call(1, 2, 3), " ", names.make(names.Object, 9), " ", names.`object`(held), " ", names.`$`(names.newBox(held))
  echo names.bytes(@[1, 2], {"a": 1}.toOrderedTable, some(names.Path(`type`: "x", self: 5, class: 1)), @[1'u8, 2, 3])
  echo names.each(proc (count: int, text: string): int = count * 10 + text.len, names.Text(value: @[1, 2, 3], `from`: names.Path(`type`: "ab")), names.Value(`out`: 7, own: true))
  echo names.`object`(names.keep(proc (): names.Object = nil, held)), " ", names.`object`(names.keep(proc (): names.Object = names.newObject(), held))
  echo names.go(names.go(names.Action, names.Kind.some)).thenValue.goValue
  echo names.options(names.Option(some: some(3))).mapIt(it.some)
  echo names.name("x", names.Kind.default), " ", names.selfValue(names.newReader(), true, 0.5)
