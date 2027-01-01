#!/usr/bin/env bash
# The cache of LLVM units of `frog build --native` (Cli/NativeToolchain.flet): a unit whose key (what its IR is written
# from, FullUnits.key, with the frog's identity) and whose object's SHA-256 match is reused without writing its IR;
# anything else is compiled again. On a small program cut into units of two functions (--chunks 2), each case is a
# build after a change, whose executable must be the same program (same_program.sh) as a build from scratch (FROG_NO_CACHE=1) of the same
# sources:
#   body        one function's body changed: its unit compiled, the others reused on their key
#   corrupted   a reused unit's object with a byte changed: compiled again
#   truncated   an object cut short, and a key file cut short: both compiled again
#   foreign     a key file written by another frog (another identity): compiled again
#   together    two builds at once in the same cache: both right, no lock left behind
#   namesakes   two programs of the same name, in two folders, built at once: each is its own
#   stale       a lock of a frog of before, left by a build that ended: it holds nobody back (not on Windows)
#   killed      a build stopped by force in the middle: the next one is right, and does not wait for it
#
#   bash Tools/FrogCliSelfHost/tests/UnitCache.sh <native frog> [work folder]
#
# Last line: "UnitCache.sh: N of N cases".
set -u
usage="usage: UnitCache.sh <native frog> [work folder]"
frog=${1:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
. "$here/same_program.sh"
work=${2:-$(mktemp -d /tmp/unit-cache.XXXXXX)}
mkdir -p "$work"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT="$root"
# The machine is shared: four clang processes at a time unless told otherwise (FROG_JOBS, NativeToolchain.flet).
export FROG_JOBS="${FROG_JOBS:-4}"
home="$work/home"
rm -rf "$home" "$work/scratch-home" "$work/p"
mkdir -p "$home" "$work/scratch-home" "$work/p" "$work/out"
cache="$home/.frog/cache/selfhost-rt"

# Seven functions in units of about two (--chunks 2: four buckets, each function in the one of a hash of its name),
# the top-level code and the initialization.
write_program() {
    local step="$1" body="$2"
    cat > "$work/p/p.flet" <<EOF
// step ${step}
fun twice(x: Int): Int {
    return x * 2;
}
fun square(x: Int): Int {
    return ${body};
}
fun cube(x: Int): Int {
    return x * x * x;
}
fun greet(name: String): String {
    return "hello " + name;
}
fun total(xs: List<Int>): Int {
    var sum = 0;
    for (x in xs) {
        sum += x;
    }
    return sum;
}
fun shout(text: String): String {
    return text + "!";
}
fun main() {
    print(shout(greet("units")));
    print(total([twice(1), square(3), cube(2)]));
}
EOF
}

build() {
    # build <log name> [extra environment...]: the cached build of p.flet into out/<log name>.
    local name="$1"
    shift
    env "$@" HOME="$home" USERPROFILE="$home" "$frog" build --native --verbose --chunks 2 --entry main \
        -o "$work/out/$name" "$work/p/p.flet" > "$work/$name.log" 2>&1
}

scratch() {
    rm -rf "$work/scratch-home"
    mkdir -p "$work/scratch-home"
    FROG_NO_CACHE=1 HOME="$work/scratch-home" USERPROFILE="$work/scratch-home" "$frog" build --native --chunks 2 \
        --entry main -o "$work/out/scratch" "$work/p/p.flet" > "$work/scratch.log" 2>&1
}

reused_line() {
    grep -E "reused [0-9]+ of [0-9]+ LLVM objects" "$work/$1.log" | sed 's/^ *//'
}

# The units reused on their key in a build: every unit of functions (all units but the top-level code and the
# initialization) less those the case invalidated.
on_key() {
    sed -nE 's/.*\(([0-9]+) on their key.*/\1/p' "$work/$1.log"
}
unit_count() {
    sed -nE 's/.*emitting ([0-9]+) LLVM IR units.*/\1/p' "$work/$1.log"
}

passed=0
total=0
check() {
    # check <case> <log name> <units invalidated, or "" for no expectation> <second line printed>: the build succeeded,
    # its program prints what it should and equals the one built from scratch.
    local name="$1" log="$2" expected="$3"
    total=$((total + 1))
    scratch
    local why=""
    [ -x "$work/out/$log" ] || why="no executable"
    [ -z "$why" ] && ! same_program "$work/out/$log" "$work/out/scratch" && why="the executable differs from a build from scratch"
    if [ -z "$why" ] && [ "$("$work/out/$log" | tr -d '\r')" != "$(printf 'hello units!\n%s' "$4")" ]; then
        why="wrong output: $("$work/out/$log" | tr '\n' ' ')"
    fi
    if [ -z "$why" ] && [ -n "$expected" ]; then
        local want=$(( $(unit_count "$log") - 2 - expected ))
        [ "$(on_key "$log")" = "$want" ] || why="expected $want units reused on their key: $(reused_line "$log")"
    fi
    if [ -z "$why" ]; then
        passed=$((passed + 1))
        echo "ok   $name: $(reused_line "$log")"
    else
        echo "FAIL $name: $why"
    fi
}

write_program 0 "x * x"
build first
units=$(ls -d "$cache"/work_p-* | head -1)
check first first "" 19
# The objects of the units of functions (unit_<bucket>.o), which the cases below damage: three at least.
fu=($(cd "$units" && ls | grep -E '^unit_[0-9]+\.o$' | sort))
if [ "${#fu[@]}" -lt 3 ]; then
    echo "FAIL layout: ${#fu[@]} units of functions, the cases need three"
    exit 1
fi

write_program 1 "x * x - x + x"
build body
check body body 1 19

write_program 2 "x * x - x + x"
printf 'X' | dd of="$units/${fu[0]}" bs=1 seek=100 conv=notrunc status=none
build corrupted
check corrupted corrupted 1 19

write_program 3 "x * x - x + x"
head -c 50 "$units/${fu[1]}" > "$units/${fu[1]}.cut" && mv "$units/${fu[1]}.cut" "$units/${fu[1]}"
head -c 20 "$units/${fu[2]}.from" > "$units/${fu[2]}.from.cut" && mv "$units/${fu[2]}.from.cut" "$units/${fu[2]}.from"
build truncated
check truncated truncated 2 19

write_program 4 "x * x - x + x"
foreign=$units/${fu[3]:-${fu[0]}}.from
sed '1s/^frog .*/frog foreign/' "$foreign" > "$foreign.new" && mv "$foreign.new" "$foreign"
build foreign
check foreign foreign 1 19

write_program 5 "x * x"
build together1 &
first_pid=$!
build together2
wait "$first_pid"
check together together1 "" 19
total=$((total + 1))
if same_program "$work/out/together2" "$work/out/scratch" && [ ! -e "$units.lock" ] && { [ -n "${WINDIR:-}" ] || ! ls -d "$units"-* > /dev/null 2>&1; }; then
    passed=$((passed + 1))
    echo "ok   together (the second build): no lock nor private folder left"
else
    echo "FAIL together (the second build): $(ls -d "$units"* | tr '\n' ' ')"
fi

# Two programs of one name: their folders differ, and one's functions are not the other's.
mkdir -p "$work/other"
write_program 6 "x * x"
sed 's/hello /bye /; s/x \* x;/x * 100;/' "$work/p/p.flet" > "$work/other/p.flet"
why=""
for turn in 1 2 3; do
    echo "// turn $turn" >> "$work/other/p.flet"
    echo "// turn $turn" >> "$work/p/p.flet"
    build mine &
    first_pid=$!
    HOME="$home" USERPROFILE="$home" "$frog" build --native --chunks 2 --entry main -o "$work/out/other" "$work/other/p.flet" > "$work/other.log" 2>&1
    wait "$first_pid"
    [ "$("$work/out/mine" | tr -d '\r')" = "$(printf 'hello units!\n19')" ] || why="$why turn $turn: $("$work/out/mine" | tr '\n' ' ')"
    [ "$("$work/out/other" | tr -d '\r')" = "$(printf 'bye units!\n702')" ] || why="$why turn $turn, the other: $("$work/out/other" | tr '\n' ' ')"
done
total=$((total + 1))
if [ -z "$why" ]; then
    passed=$((passed + 1))
    echo "ok   namesakes"
else
    echo "FAIL namesakes:$why"
fi

case "$(uname -s)" in
MINGW* | MSYS* | CYGWIN*)
    # The lock is the kernel's there and ends with its holder: there is none to leave behind.
    echo "skip stale: not on Windows"
    echo "UnitCache.sh: $passed of $total cases"
    [ "$passed" = "$total" ]
    exit
    ;;
esac

write_program 6 "x * x"
sleep 0.1 &
dead=$!
wait "$dead"
mkdir -p "$units.lock"
echo "$dead" > "$units.lock/pid"
build stale
check stale stale 0 19
rm -rf "$units.lock"

write_program 7 "x * x * x"
HOME="$home" USERPROFILE="$home" "$frog" build --native --chunks 2 --entry main -o "$work/out/stopped" "$work/p/p.flet" > "$work/stopped.log" 2>&1 &
building=$!
sleep 0.1
kill -9 "$building" 2> /dev/null
wait "$building" 2> /dev/null
build killed
check killed killed "" 37

echo "UnitCache.sh: $passed of $total cases"
[ "$passed" = "$total" ]
