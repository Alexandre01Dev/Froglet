"""Calls the sample Froglet library (Tools/FrogJava/sample/scoring.flet) through its generated Python package, then
reloads its code while it runs. Prints one line per check; scripts/test.sh compares the output with
sample/expected.txt, the same checks as the Java sample's.

Arguments: the bytecode of version 2 of the library (scoring-v2.flet, built with frog build --python), and a scratch
folder for the watch check.
"""

import gc
import os
import shutil
import sys
import time

import scoring
from scoring import Counter
from froglet import FrogletError


def main() -> None:
    module = scoring.module()
    print("engine", module.engine)
    print("score", scoring.score(7, 2))
    print("banner", scoring.banner("Ada", 64))
    print("average", scoring.average([1.5, 2.5, 4.0]))
    print("average-empty", scoring.average([]))
    print("shout", scoring.shout(("ada", "linus")))
    print("valid", scoring.valid(0.7), scoring.valid(0.2))
    try:
        scoring.disqualify("Bob")
        print("disqualify did not raise")
    except FrogletError as error:
        print("disqualify", error.code, "|", error)
    try:
        scoring.score((1 << 63) - 1, 0)
        print("overflow did not raise")
    except FrogletError as error:
        print("overflow", error.code)
    try:
        scoring.score(1 << 64, 0)
        print("too big did not raise")
    except OverflowError:
        print("too big OverflowError")
    try:
        scoring.score("7", 2)
        print("wrong type did not raise")
    except TypeError:
        print("wrong type TypeError")

    ada = Counter("Ada")
    ada.add(10)
    print("counter", ada.name, ada.add(5), ada.total)
    ada.total = 100
    linus = Counter.withPoints("Linus", 42)
    print("withPoints", linus.name, linus.total)
    top = scoring.best([linus, ada])
    print("best", top.name, top.total)
    print("best-empty", scoring.best([]))
    print("rules", scoring.rules(), "calls", scoring.callCount())

    # Many calls, objects let go: handles are released as the collector finds them.
    total = 0
    for round_ in range(20000):
        total += scoring.score(round_ % 10, 1)
        Counter(f"temp{round_}").add(round_)
    gc.collect()
    print("loop", total)

    # Hot reload: version 2 of the code, the module's global 'calls' kept, the old objects refused.
    v2 = sys.argv[1]
    before = scoring.callCount()
    module.reload(v2)
    print("reloaded generation", module.generation, "rules", scoring.rules(), "score", scoring.score(7, 2),
          "calls kept", scoring.callCount() == before + 1)
    try:
        ada.add(1)
        print("old object still works")
    except FrogletError as error:
        print("old object", error.code)
    try:
        scoring.banner("Ada", 1)
        print("banner still there")
    except FrogletError as error:
        print("banner", error.code)
    fresh = Counter("Grace")
    print("new object", fresh.add(3))

    # Watch: copying version 1 over the watched file reloads it from the watcher's thread.
    folder = sys.argv[2]
    watched = os.path.join(folder, "scoring.fletbc")
    shutil.copyfile(v2, watched)
    module.reload(watched)
    module.watch(watched)
    generation = module.generation
    time.sleep(0.3)
    partial = watched + ".partial"
    shutil.copyfile(os.path.join(os.path.dirname(scoring.__file__), "scoring.fletbc"), partial)
    os.replace(partial, watched)
    deadline = time.time() + 10
    while module.generation == generation and time.time() < deadline:
        time.sleep(0.05)
    module.stop_watching()
    print("watched generation", module.generation - generation, "rules", scoring.rules())


main()
