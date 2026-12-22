#!/usr/bin/env bash
# Values the runtime of native programs (Tools/FletLlvm/runtime/fletllvm-full-rt.c) handles as the virtual machine does:
# a Deque read by index and iterated, U+0000 in a text's UTF-8, a channel of records in a parameter's type, and the
# fields of a class that start as an empty Deque or PersistentList.
#
#   Tools/FrogCliSelfHost/tests/NativeValues.sh <frog> <work folder>
#
# Exit 0 when the program prints what the C# frog's virtual machine prints.
set -u
frog=${1:?usage: NativeValues.sh <frog> <work folder>}
work=${2:?usage: NativeValues.sh <frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root" FROG_JOBS="${FROG_JOBS:-2}"
cat > "$work/values.flet" <<'END'
record Delivery { source: String, number: Int }

class Holder {
    var bytes: PersistentList<UInt8>
    var waiting: Deque<Int>

    init() {
        this.bytes = this.bytes.add(1);
        this.waiting.pushBack(5);
    }
}

fun deliver(channel: WorkerChannel<Delivery>, count: Int): Int {
    for (i in 0..count) {
        channel.send(Delivery(source: "worker", number: i));
    }
    return count;
}

fun deques() {
    Deque<Int> queue = Deque<Int>();
    queue.pushBack(1);
    queue.pushBack(2);
    queue.pushFront(0);
    print(queue[0], queue[2], queue[-1], queue.length);
    for (item in queue) {
        print("item", item);
    }
    try {
        print(queue[3]);
    } catch (e: Error) {
        print(e.code, e.message);
    }
    try {
        for (item in queue) {
            queue.pushBack(item);
        }
    } catch (e: Error) {
        print(e.code, e.message);
    }
}

fun bytes() {
    List<UInt8> zero = [0];
    String text = "a${fromUtf8(zero)}é";
    print(toUtf8(text), text.utf8Length, "".utf8Length);
}

fun channels() {
    var channel = WorkerChannel<Delivery>(capacity: 4);
    Worker<Int> worker = Worker.spawn(deliver, channel, 2);
    print(channel.receiveBlocking(), channel.receiveBlocking(), worker.joinBlocking());
}

deques();
bytes();
channels();
Holder holder = Holder();
print(holder.waiting[0], holder.bytes.length, holder.bytes);
END
expected="0 2 2 3
item 0
item 1
item 2
FLET2501 Deque index must be an Int within bounds.
FLET2504 A collection cannot be modified while it is being iterated.
[97, 0, 195, 169] 4 0
Delivery(worker, 0) Delivery(worker, 1) 2
5 1 PersistentList[1]"
actual=$("$frog" run "$work/values.flet" 2> "$work/errors")
if [ "$actual" = "$expected" ]; then
    echo "ok   the values are those of the virtual machine"
else
    echo "FAIL the values are not those of the virtual machine"
    diff <(printf '%s\n' "$expected") <(printf '%s\n' "$actual")
    grep -v FLET1961 "$work/errors" | head -5
    exit 1
fi
