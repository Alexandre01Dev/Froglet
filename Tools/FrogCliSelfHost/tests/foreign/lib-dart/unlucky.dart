// A library whose first line fails: each call says so, and the program goes on.
import 'package:unlucky/unlucky.dart';

void main() {
  for (var turn = 0; turn < 2; turn++) {
    try {
      print(luck());
    } on UnluckyException catch (failure) {
      print(failure);
    }
  }
}
