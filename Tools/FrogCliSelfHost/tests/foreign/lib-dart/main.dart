// Every kind of value of club.flet, from Dart: what goes and comes, what is refused, what is let go of.
import 'dart:async';
import 'dart:ffi';
import 'dart:io';
import 'dart:isolate';
import 'dart:math';
import 'dart:typed_data';

import 'package:club/club.dart';
import 'package:club/src/library.dart' show answer;

void refused(String what, Object? Function() call) {
  try {
    call();
    print('$what: it should have been refused');
  } on ClubException catch (failure) {
    print('$what: ${failure.code}: ${failure.message}');
  } catch (failure) {
    print('$what: $failure');
  }
}

const kim = Member(name: 'Kim', level: Level.club, seat: Spot(row: 3, seat: 4), friends: ['Zoé', 'Lou'], points: {'b': 2, 'a': 1});

void values() {
  print('${areaFloat(3)} ${areaFloatFloat(2, 5)} ${widths(-1, 2, 3, 4, 0.5, true)}');
  print('${greeting(name: 'Zoé 🐸', times: 2, warmly: true, note: 'ça va')} | ${greeting()} | ${greeting(times: 3)}');
  const table = Table(from: Spot(row: 1, seat: 2), open: false, size: 1.5);
  print('${turned(table)} ${turned(turned(table)) == table.copyWith(from: Spot(row: 3, seat: 2), size: 6)}');
  print('${next(null)} ${next(Level.master)} ${half(9)} ${half(null)}');
  final promoted = promote(kim);
  print(promoted);
  print('${promoted == promote(kim)} ${promoted == kim} ${promoted.hashCode == promote(kim).hashCode} ${{promoted, promote(kim), kim}.length}');
  print('${kim.copyWith(seat: null).seat} ${kim.copyWith(rating: 5).rating} ${kim.copyWith() == kim} ${identical(kim.copyWith().friends, kim.friends)}');
  print('${ratings([kim, promoted])} ${levels([kim, promoted])} ${byLevel({Level.club: ['a', 'b'], Level.master: []})}');
  for (final ending in endings()) {
    print(switch (ending) {
      EndingDraw() => 'nobody',
      EndingWin(:final value) => '$value won',
      EndingScore(:final value1, :final value2) => 'score $value1 $value2',
      EndingMatch(:final value) => '${value.length} games',
      EndingAfter(value1: final first, value2: final level) => '$first, then $level',
    });
  }
  const ending = Ending.match([Ending.draw(), Ending.after(Ending.win('x'), null)]);
  print('${told(ending)} | $ending');
  print('${ending == Ending.match([Ending.draw(), Ending.after(Ending.win('x'), null)])} ${Ending.draw() == Ending.win('x')} ${{for (final one in endings()) one, ...endings()}.length}');
  final folder = deepest(Folder(name: 'a', inside: []));
  print('${folder.name} ${folder.inside.length} ${folder.next?.name} ${folder.next?.next} ${folder == deepest(Folder(name: 'a', inside: []))}');
  print('${reversed([1, 2, 0])} ${reversed(Uint8List(0))} ${lambda(1, 2)} ${parse('four')}');
  // An Iterable, whose elements are made while they are asked for.
  print('${each(['Zoé', 'Lou'].map((name) => name.toUpperCase()), (name, place) => name.length)} ${labels(games(3).map((game) => Entry(game: game)))}');
}

void objects() {
  final [first, second] = games(2);
  print('${first.runtimeType} ${second.runtimeType} ${(second as Timed).seconds} ${second.label()}');
  print(labels([Entry(game: second), Entry(game: Game.blitz(5), note: 'fast')]));
  print('${busiest(null, null)} ${busiest(first, null)?.title}');
  first.play();
  first.moves += 3;
  print('${busiest(first, second)?.moves} ${Game.limit()} ${Game.made}');
  Game.made = 0;
  print('${busiest(first, second) == first} ${first == second} ${[first].contains(busiest(first, null))} ${{first, busiest(first, null)}.length} ${Game.made}');
  final clock = Timed('clock', 2.5);
  print('${clock.title} ${clock.play(count: 2)} ${labelOf(clock)}');
  final Named named = clock;
  final Game game = clock;
  final seconds = switch (busiest(clock, null)) { Timed(:final seconds) => seconds, _ => null };
  print('${named.label()} ${game.label()} ${named == clock} $seconds');
  refused('a move back', () => clock.play(count: -1));
  clock.dispose();
  clock.dispose();
  refused('a game disposed of', clock.play);
  refused('its title', () => clock.title);
  refused('a game disposed of, in a list', () => labels([Entry(game: first), Entry(game: clock)]));
  refused('a game disposed of, as a parameter', () => labelOf(clock));
  print('${clock == clock} ${clock == first}');
}

final class NoText implements Exception {
  @override
  String toString() => throw StateError('no');
}

void functions() {
  print(each(['a', 'Zoé 🐸'], (name, place) {
    print('$name $place');
    return place + 1;
  }));
  print(chosen(games(4), (game) => game is Timed).map((game) => game.title));
  print(changed(kim, (member) => member.copyWith(rating: (member.rating ?? 0) + 1)).rating);
  print('${played(() => Game('new', moves: 4))} ${played(() => null)}');
  print('${attempt(() {})} | ${attempt(() => throw FormatException('no'))} | ${attempt(() => parse(''))} | ${attempt(() => throw NoText())} | ${attempt(() => throw 'a text')}');
  print(attempt(() => throw ClubException('MINE', 'as I say')));
  // What a function throws comes out as itself, from where it was thrown.
  final wrong = FormatException('a\x00b, é');
  Never thrower() => throw wrong;
  try {
    each(['a'], (name, place) => thrower());
  } on FormatException catch (error, stack) {
    print('${identical(error, wrong)} ${'$stack'.contains('thrower')}');
  }
  refused('then a call as usual', () => parse(''));
  final rung = <int>[];
  final bell = Bell((number) => number == 3 ? throw StateError('enough') : rung.add(number));
  bell.press();
  bell.press();
  refused('a third time', bell.press);
  bell.silence();
  print('$rung ${bell.press()}');
  var count = 0;
  final sum = each(List.filled(100000, 'x'), (name, place) {
    count++;
    return 1;
  });
  print('$sum $count');
  int nested(int depth) => depth == 0 ? parse('four') : each(['x'], (name, place) => nested(depth - 1));
  print(nested(50));
  // In the zone where it was given.
  final own = runZoned(() => Bell((number) => print('$number in ${Zone.current[#name]}')), zoneValues: {#name: 'its zone'});
  own.press();
}

void refusals() {
  refused('no number', () => parse(''));
  refused('an Int8', () => widths(128, 0, 0, 0, 0, false));
  refused('a UInt16', () => widths(0, -1, 0, 0, 0, false));
  refused('a UInt64', () => widths(0, 0, 0, -1, 0, false));
  refused('a byte', () => reversed([1, 256]));
  final inside = <Folder>[];
  final folder = Folder(name: 'it is in itself', inside: inside);
  inside.add(folder);
  refused('a value without end', () => deepest(folder));
  print('${greeting(name: 'a\x00b') == 'hello a\x00b'} ${greeting(name: '\ud83d').codeUnits.last.toRadixString(16)} ${half(-9223372036854775808)}');
  final many = '🐸' * 100000;
  print('${greeting(name: many) == 'hello $many'} ${reversed(Uint8List(1000000)).length} ${reversed([]).length} ${each(const [], (_, _) => 1)}');
}

/// 1,000 turns of an isolate, and how many answers were wrong.
int turns(int number) {
  var wrong = 0;
  for (var turn = 0; turn < 1000; turn++) {
    final game = Game('g$number', moves: turn);
    if (game.play() != turn + 1 || game.title != 'g$number') wrong++;
    // A function that calls the library, while the others wait for it.
    if (each(['a', 'b'], (name, place) => half(turn)! + place) != turn ~/ 2 * 2 + 1) wrong++;
    try {
      game.play(count: -1);
      wrong++;
    } on ClubException catch (failure) {
      if (failure.code != 'NO_WAY_BACK') wrong++;
    }
    try {
      each(['a'], (name, place) => throw FormatException('$number $turn'));
      wrong++;
    } on FormatException catch (failure) {
      if (failure.message != '$number $turn') wrong++;
    }
  }
  return wrong;
}

Future<void> isolates() async {
  final wrong = await Future.wait([for (var number = 0; number < 8; number++) Isolate.run(() => turns(number))]);
  print('8 isolates: ${wrong.fold(0, (a, b) => a + b)} wrong answers');
  // Records, enums, lists and failures go from one isolate to another; an object of the library stays in its own.
  final promoted = await Isolate.run(() => promote(kim));
  print('${promoted == promote(kim)} ${promoted.level == Level.master}');
  try {
    await Isolate.run(() => parse(''));
  } on ClubException catch (failure) {
    print(failure);
  }
  final game = Game('mine');
  try {
    await Isolate.run(() => game.title);
    print('an object of another isolate: it should have been refused');
  } on ArgumentError catch (failure) {
    print('an object of another isolate: ${failure.runtimeType}');
  }
}

final class _MacHeap extends Struct {
  @Uint32()
  external int blocks;
  @Size()
  external int used;
  @Size()
  external int most;
  @Size()
  external int taken;
}

/// Of glibc's ten numbers, the bytes of the large blocks are the fifth, those of the others the eighth.
final class _LinuxHeap extends Struct {
  @Array(10)
  external Array<Size> numbers;
}

@Native<Void Function(Pointer<Void>, Pointer<_MacHeap>)>(symbol: 'malloc_zone_statistics')
external void _macHeap(Pointer<Void> zone, Pointer<_MacHeap> into);
@Native<_LinuxHeap Function()>(symbol: 'mallinfo2')
external _LinuxHeap _linuxHeap();
@Native<Pointer<Void> Function(Size, Size)>(symbol: 'calloc')
external Pointer<Void> _calloc(int count, int size);
final _heap = _calloc(1, 64).cast<_MacHeap>();

/// The bytes of C that are in use: what a call lends the library, and what stands there for a function of Dart. Not the objects of
/// the library, whose memory is its own.
int lent() {
  if (!Platform.isMacOS) return _linuxHeap().numbers[4] + _linuxHeap().numbers[7];
  _macHeap(nullptr, _heap);
  return _heap.ref.used;
}

/// The place that the library finds for one object more: it gives that of an object let go of again.
int place() {
  final game = Game('one more');
  final number = answer.cast<Pointer<Void>>().value.address & 0xffffff;
  game.dispose();
  return number;
}

/// After eight isolates that call `make` `turns` times and end: the highest place that the library finds, and how many bytes the last
/// six left.
Future<(int, int)> left(void Function() make, int turns) async {
  var highest = 0, before = 0;
  for (var round = 0; round < 8; round++) {
    await Isolate.run(() {
      for (var turn = 0; turn < turns; turn++) {
        make();
      }
    });
    highest = max(highest, place());
    if (round == 1) before = lent();
  }
  return (highest, lent() - before);
}

Future<void> memory() async {
  for (final (what, make, turns, objects) in <(String, void Function(), int, int)>[
    ('games', () => Game('dropped'), 50000, 1),
    ('games disposed of', () => Game('dropped').dispose(), 50000, 1),
    ('functions', () => each(['a'], (name, place) => 1), 50000, 0),
    ('bells', () => Bell((number) {}).press(), 50000, 1),
    ('lists of games', () => games(20), 5000, 20),
    ('texts', () => greeting(name: 'x' * 1000), 50000, 0),
    ('failures', () => attempt(() => parse('')), 50000, 0),
  ]) {
    final (highest, bytes) = await left(make, turns);
    // Objects that all stayed would fill the places of eight rounds; those that Dart has not collected yet fill two or three. The list
    // of the places is in the memory of C too.
    final kept = objects > 0 && highest > 5 * turns * objects ? '$highest places are taken' : bytes > 2 << 20 ? '$bytes bytes are left' : 'none is left';
    print('$turns $what: $kept');
  }
}

Future<void> main() async {
  values();
  objects();
  functions();
  refusals();
  await isolates();
  await memory();
}
