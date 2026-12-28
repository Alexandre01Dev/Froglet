#!/usr/bin/env bash
# PadPlatforms.sh <self-hosted frog> <scratch folder>
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
work=$(mktemp -d "$2/pad-platforms.XXXXXX")
cp -R "$root/Examples/Froglet/pad-platforms/." "$work/"
cd "$work"
check() { "$frog" check --no-fix "$@" >/dev/null; }
refused() {
    local expected=$1
    shift
    if "$frog" check --no-fix "$@" >problem 2>&1 || ! grep -Fq "$expected" problem; then
        cat problem >&2
        echo "Expected refusal containing $expected" >&2
        exit 1
    fi
}

# Change the variant between two builds of the same project with its caches on.
[[ $("$frog" run --variant dev) == "keyboard / mock + inspector" ]]
[[ $("$frog" run --variant prod) == "keyboard / ticket" ]]
[[ $("$frog" run --variant dev) == "keyboard / mock + inspector" ]]
for system in windows macos linux ios android counter display desktop apple mobile kiosks; do
    check --platform "$system" --variant dev
done
check --platform mobile --variant prod
refused FLET4101 --variant other
refused FLET4101 --platform missing
refused FLET4102 --variant dev --variant prod
echo "ok   official platforms and families, inherited and local names, variant cache isolation"

# A shared source and a variant lose to the combination even when both contain errors.
printf 'variant dev\nexport fun readTicket(): String { return missing() }\n' > src/tools/Mock_reader.flet
check --platform counter --variant dev
refused missing --platform display --variant dev
check --platform display --variant prod
printf 'export fun readTicket(): String { return "test" }\n' > src/tools/reader_Bench.flet
refused FLET4131 --platform counter --variant dev
sed 's/^    files {/    requireHeader = false; files {/' project.pad > relaxed
cp relaxed project.pad
check --platform counter --variant dev
printf 'platform display\nvariant dev\nexport fun readTicket(): String { return "test" }\n' > src/tools/reader_Bench.flet
refused FLET4129 --platform counter --variant dev
printf 'platform counter\nvariant dev\nexport fun readTicket(x: Int): String { return "test" }\n' > src/tools/reader_Bench.flet
refused FLET4120 --platform counter --variant dev
echo "ok   combined selector, header opt-out, contradictions and shared contract"

cat > project.pad <<'PAD'
project {
    include std
    import std.platforms.{apple, mobile, desktop}
    import devices.platforms
    variant dev
    sources = "src"
    library ui { ios = [tools.inspector] }
    library app { dev = [tools.inspector] }
}
PAD
printf 'include ui as kit;\nprint(kit.touch(), kit.inspect());\n' > src/check.flet
check --platform ios src/check.flet
refused inspect --platform android src/check.flet
printf 'include ui;\nprint(haptics());\n' > src/check.flet
refused haptics --platform ios src/check.flet
printf 'include app;\nprint(inspect());\n' > src/check.flet
check --variant dev src/check.flet
printf 'export fun touch(): String { return "other" }\n' > src/tools/inspector.flet
printf 'include ui as kit;\nprint(kit.touch());\n' > src/check.flet
refused FLET1306 --platform ios src/check.flet
echo "ok   additive library catalogue, project override, alias without a base, duplicate export"

cat > project.pad <<'PAD'
project {
    import std.platforms
    include std
    files {
        apple = ["Apple_{module}.flet"]
        mobile = ["{module}.handheld.flet"]
        ios = ["ios/{module}.flet"]
    }
}
PAD
mkdir ios
echo 'include camera; print(read())' > main.flet
echo 'export fun read(): Int { return 1 }' > camera.flet
echo 'broken on purpose' > camera.ios.flet
check --platform ios
printf 'platform apple\nexport fun read(): Int { return 2 }\n' > Apple_camera.flet
printf 'platform mobile\nexport fun read(): Int { return 3 }\n' > camera.handheld.flet
refused FLET4128 --platform ios
printf 'platform ios\nexport fun read(): Int { return 4 }\n' > ios/camera.flet
check --platform ios
check --platform mobile
check --platform apple
echo 'project { include std; import std.platforms; module camera { ios = "Kit.flet" } }' > project.pad
refused FLET4121 --platform ios
cp ios/camera.flet Kit.flet
check --platform ios
echo "ok   no implicit suffixes, intersecting families, specific and literal names"

cat > project.pad <<'PAD'
project {
    include std
    import std.platforms
    platform screen { target = web }
    variant dev
    variant prod
}
PAD
cat > main.flet <<'FLET'
fun value(): String { return "default" }
@variant(dev)
fun value(): String { return "dev" }
@platform(screen) @variant(dev)
fun value(): String { return "screen" }
print(value(), when variant {
    prod => "prod"
    _ => "other"
})
FLET
[[ $("$frog" run --variant dev) == "dev other" ]]
[[ $("$frog" run --variant prod) == "default prod" ]]
[[ $("$frog" run) == "default other" ]]
"$frog" build --platform screen --variant dev -o site >/dev/null
test -f site/index.html
"$frog" build --platform ios --variant prod --bytecode -o ios.fletbc >/dev/null
test -s ios.fletbc
echo "ok   variant branches and declarations, web platform, bytecode"

echo 'project { import std.platforms; family bad = [bad] }' > project.pad
refused 'Cyclic'
echo 'project { platform a extends b; platform b extends a }' > project.pad
refused 'Cyclic'
echo 'project { import std.platforms; files { mobile = ["../{module}.flet"] } }' > project.pad
refused 'relative .flet path'
echo 'project { import std.platforms; variant dev; variant dev }' > project.pad
refused 'already declared'
echo 'project { import std.platforms.{mobile}; platforms windows }' > project.pad
refused 'Declare or import'
echo "ok   invalid definitions, paths and undeclared names"

# The application can import bindings from a direct dependency by its full name.
mkdir -p lib/widgets app
echo 'project acme.widgets { version = "0.1.0"; include std }' > lib/project.pad
cat > lib/platforms.pad <<'PAD'
project {
    import std.platforms.{mobile}
    library ui { mobile = [acme.widgets.touch]; ios = [acme.widgets.haptic] }
}
PAD
echo 'export fun touch(): String { return "mobile" }' > lib/widgets/touch.flet
echo 'export fun haptic(): String { return "haptic" }' > lib/widgets/haptic.flet
echo 'project app { include std; dependencies { acme.widgets { path = "../lib" } }; import acme.widgets.platforms }' > app/project.pad
echo 'include ui as kit; print(kit.touch(), kit.haptic())' > app/main.flet
check --platform ios app/main.flet
refused haptic --platform android app/main.flet
echo "ok   library catalogue in a folder dependency"

cat > devices/names.pad <<'PAD'
project {
    import std.platforms.{android}
    platform board extends android
    platform counter extends board
    family kiosks = [board, counter]
    variant demo
}
PAD
echo 'project { include std; import devices.names.{kiosks, demo}; platforms kiosks }' > project.pad
echo 'print(when platform { kiosks => "shared" })' > main.flet
check --platform kiosks --variant demo
check --platform counter --variant demo
echo "ok   selective import of a family, its members and an edition"


# The old manifest dialect still supports automatic module suffixes.
cases="$root/Tests/Froglet.Conformance/platforms/cases"
check --target ios "$cases/files-specificity/main.flet"
refused FLET4128 --target ios "$cases/files-ambiguous/main.flet"
echo "ok   legacy selection"
