// Libraries whose names Dart, or the code frog writes in it, has a use for; and more.flet: 64 bits, overloads, what a library keeps.
import 'dart:async';
import 'dart:isolate';
import 'dart:typed_data';

import 'package:more/more.dart' as more;
import 'package:names/names.dart' as names;
import 'package:pixels/pixels.dart' as pixels;
import 'package:words/words.dart';

void refused(String what, Object? Function() call) {
  try {
    call();
    print('$what: it should have been refused');
  } catch (failure) {
    print('$what: $failure');
  }
}

void ownWords() {
  print(score(Score(points: 1, userId: 'abc', userId2: 7)));
  print(error(Error(code: 1), 2));
  print('${typeProtocol(Type_.none, 1, 2, 'abc', true, 4, 4, 1)} ${Type_.values}');
  print('${ptr('a', 5)} ${empty(Empty(), [Empty()])} ${Empty() == empty(Empty(), [])}');
  final cell = Cell(row: 1, column: 2);
  final corners = grid(Grid(corners: {cell: 'a'}, marks: {cell}, by: {true: [cell, null]}));
  print(corners);
  print('${corners.corners[Cell(row: 2, column: 2)]} ${corners.marks.contains(cell)} ${corners == grid(Grid(corners: {cell: 'a'}, marks: {cell}, by: {true: [cell, null]}))}');
  print(order({'b': 1, 'a': 2}, {3, 1, 2}));
  final lines = strings(String_(string: 'a', int_: 1, bytes: Uint8List.fromList([1, 2]), lines: ['b']));
  print('$lines ${lines == lines.copyWith(bytes: Uint8List.fromList([1, 2]))} ${strings(lines.copyWith(bytes: null)).bytes}');
  print('${result(Result.none(1, null))} ${result(Result.optional(null)) == Result.optional(Result.optional(null))} ${result(Result.err(Error(code: 1)))}');
  print(rows({cell}, {cell: 'a name'}));
  refused('a row of 8 bits', () => rows({Cell(row: 128, column: 0)}, {}));
  print(call((n) => n * 2, () => 'given'));
}

void ownObjects() {
  final file = newFile('the file');
  print('$file ${file.readInt(3)} ${file.readIntInt(4, 4)} ${file.string()} ${file.code()} ${File.openFiles}');
  file.close();
  refused('closed twice', file.close);
  refused('its text', file.toString);
  final all = closers();
  print('${all.map((one) => one.runtimeType)} ${closeAll(all, (one) => one is Socket ? null : one)} ${all[1].code()}');
  print(Socket('s').fletHeld(1, 2, 3));
}

void ownNames() {
  final held = names.Object_()..handle = 7;
  final box = names.Box(held);
  print('$box ${box.held == held} ${names.Object_.make(3)} ${held.object()} ${names.Reader().read('r')}');
  print('${names.call(1, 2, 3)} ${names.bytes([1, 2], {'a': 1}, names.Path(type: 't', self: 4, class_: 5), [1])}');
  print(names.each((n, text) => n + text.length, names.Text(value: [1, 2, 3], from: names.Path(type: 'four', self: 0, class_: 0)), names.Value(out: 10, own: true)));
  print('${names.keep(() => null, held) == held} ${names.go(names.Action.go(names.Kind.default_))}');
  print(names.options(names.Option(some: 1, box: [])));
  print('${names.name('n', names.Kind.some)} ${names.self(names.Reader(), true, 0.5)}');
}

void numbers() {
  for (final number in [0, -1, 9007199254740993, 9223372036854775807, -9223372036854775808]) {
    if (more.same(number) != number || more.exact(number) != number || more.names([number])[number] != '$number') print('$number is another');
  }
  print('${more.greatest()} ${more.mixed(2).last.number} ${more.widest([more.Interval(from: -9223372036854775808, to: -9223372036854775803), more.Interval(from: 1, to: 3)])}');
  print('${more.small(0.1)} ${more.small(double.infinity)} ${more.small(double.nan)} ${more.small(-0.0)} ${more.small(1e300)}');
}

void overloads() {
  final box = more.Box.fromInt(3);
  print('${box.size} ${more.Box.fromBox(box).size} ${more.Box.fromStringInt('four', more: 1).size}');
  print('${box.withInt(2).size} ${box.withBox(box).size} ${more.Box.ofListInt([1, 2]).size} ${more.Box.ofFunInt(() => 9).size}');
  print('${more.Crate(4).with_('a crate')} ${more.Crate(4).withInt(1).size}');
  print('${more.showInt(1)} ${more.showStringInt('a', times: 3)} ${more.showListInt([1])} ${more.showSetInt({1})} ${more.showMapStringInt({'a': 1})} ${more.showFunInt(() => 1)} ${more.showShape(more.Shape.dot())}');
  final odd = more.Odd()..name = 'even';
  print('${odd.name} ${odd.dispose()} ${more.Odd.prototype()}');
  odd.letGo();
  refused('an object let go of', () => odd.name);
}

String toldElsewhere() {
  try {
    return '${more.tell('x')}';
  } on more.MoreException catch (failure) {
    return '$failure';
  }
}

void listensAndEnds() {
  more.listen((text) => 1);
  more.store(more.Box.fromInt(8));
}

int longSum() {
  var sum = 0;
  for (var k = 0; k < 200; k++) {
    sum += pixels.squares(1000);
  }
  return sum;
}

Future<void> kept() async {
  more.listen((text) => text.length);
  more.listen((text) => 100);
  print(more.tell('four'));
  final thrown = StateError('not now');
  more.listen((text) => throw thrown);
  try {
    more.tell('x');
  } on StateError catch (failure) {
    print('as itself: ${identical(failure, thrown)}');
  }
  // Another isolate asks for a function of this one.
  print(await Isolate.run(toldElsewhere));
  more.deafen();
  // One that has ended by then gave these: Dart would end the process if one were called.
  await Isolate.run(listensAndEnds);
  await Future<void>.delayed(const Duration(milliseconds: 100));
  refused('a function of an isolate that ended', () => more.tell('x'));
  more.deafen();
  print('${more.tell('x')} ${more.storedSizes()} ${more.storedBoxes().single.size}');
}

Future<void> cores() async {
  print('${pixels.squares(1000)} ${pixels.halves([2, 4])}');
  refused('a failure of another core', () => pixels.halves([2, 3]));
  final said = <int>[];
  print('${pixels.told([1, 2, 3], (n) => (said..add(n)).length < 3)} $said');
  // A long call goes to an isolate of its own, and this one goes on.
  var ticks = 0;
  final timer = Timer.periodic(const Duration(milliseconds: 1), (_) => ticks++);
  final sum = await Isolate.run(longSum);
  timer.cancel();
  print('$sum ${ticks > 0}');
}

Future<void> main() async {
  ownWords();
  ownObjects();
  ownNames();
  numbers();
  overloads();
  await kept();
  await cores();
}
