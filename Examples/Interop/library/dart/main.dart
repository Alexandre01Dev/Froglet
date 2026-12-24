// frog build --lib --for dart scoring.flet && cd dart && dart pub get && dart run main.dart
import 'package:scoring/scoring.dart';

void main() {
  final kim = Card('Kim'), lou = Card('Lou');
  final points = kim.add(Jump(distance: 120, height: 30, clean: true));
  print('$points points for ${kim.player} ${kim.medal()?.name}');
  lou.add(Jump(distance: 80, height: 5, clean: false));
  print('the best first: ${podium([lou, kim])}');
  try {
    lou.add(Jump(distance: -5, height: 0, clean: false));
  } on ScoringException catch (foul) {
    print('${foul.code}: ${foul.message}');
  }
}
