#!/usr/bin/env bash
# Proves DEW, the shader language of .dew files (Docs/froglet/shader.md): what the parser accepts and lists, every
# mistake of tests/dew/mistakes.dew with its code and its place, the text of each example for each target, that text
# read by a compiler of GLSL, the library graphic.shader kept in step with the host surface, and what a Froglet program
# sees of a .dew file.
#
#   Tools/FletSelfHost/tests/dew.sh <native frog> <work folder> [parser]
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <work folder>: a new folder.
# With `parser`, only the parser and the checker. glslc is a reference of the tests, never a tool of frog: without it
# those checks are skipped, and said. One `FAIL` line per failing check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
usage="usage: dew.sh <native frog> <work folder> [parser]"
frog=${1:?$usage}
work=${2:?$usage}
only=${3:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
examples=$root/Examples/Froglet/shaders
passed=0; total=0
# The script a page build wrote in a folder: named after the project, or after the file.
script() {
    ls "$1"/*.js | grep -v froglet-vm.js | head -1
}

check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -4 "$work/$1.diff" | tr '\n' ' ')"; fi
}
is() { # is <name> <exit status>: a check that only asks for success
    total=$((total + 1))
    if [ "$2" = 0 ]; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -3 "$work/$1.log" | tr '\n' ' ')"; fi
}
# places <file>: `<code> <line>:<column>` of each problem frog printed there.
places() {
    awk '/^(error|warning) FLET/ { code = $2; sub(":", "", code) } /--> / { n = split($NF, at, ":"); print code, at[n - 1] ":" at[n] }' "$1"
}

# 1. The parser: every form is read, and listed with its types.
timeout 60 "$frog" dew "$here/dew/parts.dew" > "$work/parts.got" 2>&1
check parser-forms "$work/parts.got" "$here/dew/parts.want"

# 2. The checker: each mistake is said once, at its place, and what follows from it is not said again.
timeout 60 "$frog" dew "$here/dew/mistakes.dew" > "$work/mistakes.out" 2>&1
echo "exit $?" > "$work/mistakes.exit"; echo "exit 1" > "$work/mistakes.exit.want"
check checker-refuses "$work/mistakes.exit" "$work/mistakes.exit.want"
places "$work/mistakes.out" > "$work/mistakes.got"
check checker-places "$work/mistakes.got" "$here/dew/mistakes.want"
# What the merged program would drop, or the Froglet module could not hold, is said at its place too.
timeout 60 "$frog" dew "$here/dew/refused.dew" > "$work/refused.out" 2>&1
places "$work/refused.out" > "$work/refused.got"
check checker-refused "$work/refused.got" "$here/dew/refused.want"
for name in noise sea land world lamps blur; do
    timeout 60 "$frog" dew "$examples/$name.dew" > "$work/list-$name.log" 2>&1
    is "checker-accepts-$name" $?
done

if [ "$only" != parser ]; then
    # 3. The text of each shader for each target, read by a compiler of GLSL.
    glslc=$(command -v glslc || true)
    [ -n "$glslc" ] || echo "skip glslc: not installed"
    for pair in sea:Waves sea:Foam sea:Ocean land:Terrain land:Light land:Fog world:World lamps:Lamps blur:Blur; do
        file=${pair%%:*}; name=${pair##*:}
        for target in web opengl vulkan metal d3d12; do
            out=$work/$name-$target
            timeout 60 "$frog" dew "$examples/$file.dew" "$name" --target "$target" -o "$out" > "$work/text-$name-$target.log" 2>&1
            is "text-$name-$target" $?
            [ -n "$glslc" ] || continue
            case $target in web|opengl) client=--target-env=opengl ;; *) client=--target-env=vulkan1.0 ;; esac
            for stage in vert frag; do
                # glslc reads no GLSL ES 3.00: the web's text is read as 3.10, which holds it. A browser is its true test.
                sed '1s/^#version 300 es$/#version 310 es/' "$out/$name.$stage" > "$out/$name.read.$stage"
                "$glslc" $client -fauto-map-locations -fauto-bind-uniforms -fshader-stage=$stage "$out/$name.read.$stage" -o "$out/$name.$stage.reference" > "$work/glslc-$name-$target-$stage.log" 2>&1
                is "glslc-$name-$target-$stage" $?
            done
        done
        awk -f "$here/dew/unread.awk" "$work/$name-web/$name.vert" "$work/$name-web/$name.frag" > "$work/unread-$name.got"; : > "$work/unread.want"
        check "nothing-unread-$name" "$work/unread-$name.got" "$work/unread.want"
    done

    # WebGL refuses a name with two underscores side by side, which glslc lets pass.
    for target in web vulkan; do timeout 60 "$frog" dew "$here/dew/functions.dew" Halves --target $target; done > "$work/underscores.log" 2>&1
    { grep -c 'half_2' "$work/underscores.log"; cat "$work"/*-*/*.vert "$work"/*-*/*.frag "$work/underscores.log" | grep -c '[A-Za-z0-9]__[A-Za-z0-9]'; } > "$work/underscores.got"
    printf '8\n0\n' > "$work/underscores.want"
    check no-double-underscore "$work/underscores.got" "$work/underscores.want"

    # The same shaders as one module of Slang. Its compiler is not a tool of these tests: what they hold is that a
    # compiler of HLSL reads the text, which keeps to the forms the two have in common, and that what cannot cross is
    # an error. An exception (`on metal`) is Slang's own form: only its text is held.
    for pair in sea:Waves sea:Ocean land:Terrain land:Light world:World lamps:Lamps blur:Blur functions:Placed; do
        file=${pair%%:*}; name=${pair##*:}; from=$examples
        [ "$file" = functions ] && from=$here/dew
        timeout 60 "$frog" dew "$from/$file.dew" "$name" --slang -o "$work/slang" > "$work/slang-$name.log" 2>&1
        is "slang-$name" $?
        [ -n "$glslc" ] || continue
        for module in "$work/slang/$name"*.slang; do
            for stage in vertex:vertexMain fragment:fragmentMain; do
                pass=$(basename "$module" .slang)
                "$glslc" -x hlsl --target-env=vulkan1.0 -fauto-map-locations -fauto-bind-uniforms -fshader-stage=${stage%%:*} -fentry-point=${stage##*:} "$module" -o "$work/slang/$pass.${stage%%:*}.spv" > "$work/slang-$pass-${stage%%:*}.log" 2>&1
                is "slang-$pass-${stage%%:*}" $?
            done
        done
    done
    timeout 60 "$frog" dew "$here/dew/crossing.dew" Crossing --slang > "$work/crossing.got" 2>&1
    timeout 60 "$frog" dew "$here/dew/crossing.dew" Stopped --slang >> "$work/crossing.got" 2>&1
    check slang-crossing "$work/crossing.got" "$here/dew/crossing.want"

    # What a file has too much of does not reach the card either.
    timeout 60 "$frog" dew "$here/dew/spare.dew" Spare --target web -o "$work/Spare-web" > "$work/spare.log" 2>&1
    awk -f "$here/dew/unread.awk" "$work/Spare-web/Spare.vert" "$work/Spare-web/Spare.frag" > "$work/spare.got" 2>&1
    sed 's,//.*,,' "$work/Spare-web/Spare.vert" "$work/Spare-web/Spare.frag" | grep -cw 'never\|idle\|wet\|NEVER\|spare' >> "$work/spare.got"
    echo 0 > "$work/spare.want"
    check nothing-spare "$work/spare.got" "$work/spare.want"

    # What an engine wants reaches the text and the program, and one that is not there is an error. `normal` has the place
    # of `position`, which takes the next one.
    mkdir -p "$work/engine"; cp "$here/dew/functions.dew" "$here/dew/rules.dew" "$work/engine/"
    printf 'project engine {\n    include std\n    dew {\n        targets = [vulkan, metal]\n        engine = rules.frog\n    }\n}\n' > "$work/engine/project.pad"
    cat > "$work/engine/main.flet" <<'FLET'
import functions.{Placed};
import graphic.shader.{Attribute, Program, TextureSlot};
fun show(program: Program) {
    print("${program.blockBinding} ${program.textures[0].binding} ${program.multiplied}");
    for (attribute in program.attributes) { print("${attribute.name} ${attribute.location}"); }
}
show(Placed(1.0).program());
FLET
    (cd "$work/engine" && timeout 300 "$frog" run main.flet) > "$work/engine.got" 2>&1
    timeout 60 "$frog" dew "$work/engine/functions.dew" Placed --target vulkan --engine rules.frog -o "$work/engine/out" > "$work/engine-out.log" 2>&1
    grep -o 'binding = [0-9]*\|location = [0-9]*) in vec[23] dewV.*\|dewColor = .*' "$work/engine/out/Placed.vert" "$work/engine/out/Placed.frag" | sed 's/.*://' >> "$work/engine.got"
    timeout 60 "$frog" dew "$work/engine/functions.dew" Placed --engine rules.toad 2>&1 | grep -o "has no 'engine toad" >> "$work/engine.got"
    check engine-rules "$work/engine.got" "$here/dew/rules.want"

    # 4. A long text is never cut: 4,000 numbers in one constant, more than the 16 KiB a native program displays.
    {
        printf 'const MANY: Float[4000] = [0.5'; for i in $(seq 1 3999); do printf ', %s.25' "$i"; done; printf ']\n'
        printf 'export shader Long(at: Int) {\n    pixel { color.r = MANY[min(max(at, 0), 3999)] }\n}\n'
    } > "$work/long.dew"
    timeout 60 "$frog" dew "$work/long.dew" Long > "$work/long.out" 2>&1
    grep -o '[0-9]*\.25' "$work/long.out" | wc -l | tr -d ' ' > "$work/long.got"; echo 3999 > "$work/long.want"
    check text-long "$work/long.got" "$work/long.want"

    # 5. The library's text is the surface's, where a backslash is written twice.
    grep "^generatedSource	graphic.shader	" "$root/Tools/FrogCliSelfHost/surface/cli-host-surface.txt" | cut -f3- | tr '\t' '\n' | sed 's/\\\\/\\/g' > "$work/surface.got"
    check library-surface "$work/surface.got" "$root/Tools/FletSelfHost/Bundled/graphic.shader/shader.flet"

    # 6. What a program sees: typed classes, the places of the values, and a shader run as an ordinary function. The
    #    numbers of expected.txt were computed outside of DEW, from the formulas and the std140 rules.
    (cd "$examples" && timeout 300 "$frog" run main.flet > "$work/example.got" 2>&1)
    check froglet-example "$work/example.got" "$examples/expected.txt"
    mkdir -p "$work/functions"; cp "$here/dew/functions.dew" "$here/dew/calls.flet" "$examples/project.pad" "$work/functions/"
    (cd "$work/functions" && timeout 300 "$frog" run calls.flet > "$work/functions.got" 2>&1)
    check froglet-functions "$work/functions.got" "$here/dew/functions.want"
    #    Small numbers, defaults, arrays and structs of every kind. The numbers of numbers.want were computed outside of
    #    DEW too.
    mkdir -p "$work/numbers"; cp "$here/dew/numbers.dew" "$here/dew/exchange.flet" "$examples/project.pad" "$work/numbers/"
    (cd "$work/numbers" && timeout 300 "$frog" run exchange.flet > "$work/numbers.got" 2>&1)
    check froglet-numbers "$work/numbers.got" "$here/dew/numbers.want"
    #    A struct of one file that another uses is one class.
    mkdir -p "$work/together"; cp "$here/dew/lantern.dew" "$here/dew/street.dew" "$here/dew/together.flet" "$examples/project.pad" "$work/together/"
    (cd "$work/together" && timeout 300 "$frog" run together.flet > "$work/together.got" 2>&1)
    check froglet-together "$work/together.got" "$here/dew/together.want"
    # The same on a page: std.math is in its runtime, and it carries no SPIR-V.
    if command -v node > /dev/null; then
        mkdir -p "$work/page" "$work/world-page"
        (cd "$work/functions" && timeout 300 "$frog" build --target web calls.flet -o "$work/page" > "$work/page.log" 2>&1)
        timeout 30 node "$here/shortcuts_web.mjs" "$(script "$work/page")" > "$work/page.got" 2>&1
        check page-functions "$work/page.got" "$here/dew/functions.want"
        for pair in numbers:exchange together:together; do
            folder=${pair%%:*}; main=${pair##*:}
            (cd "$work/$folder" && timeout 300 "$frog" build --target web "$main.flet" -o "$work/$folder/page" > "$work/$folder-page.log" 2>&1)
            timeout 30 node "$here/shortcuts_web.mjs" "$(script "$work/$folder/page")" > "$work/$folder-page.got" 2>&1
            check "page-$folder" "$work/$folder-page.got" "$here/dew/$folder.want"
        done
        # The example of WebGL2 in the guide of the web is a program that compiles.
        mkdir -p "$work/guide"; cp "$examples/project.pad" "$work/guide/"
        awk '/^### WebGL2/ { section = 1 } text && /^```$/ { exit } text { print } section && /^```froglet$/ { text = 1 }' "$root/Docs/froglet/web.md" > "$work/guide/main.flet"
        grep -q 'webgl2(' "$work/guide/main.flet" && (cd "$work/guide" && timeout 300 "$frog" build --target web main.flet -o "$work/guide/page" > "$work/guide-webgl.log" 2>&1)
        is guide-webgl $?
        mkdir -p "$work/classes"; cp "$here/dew/animals.flet" "$here/dew/classes.flet" "$examples/project.pad" "$work/classes/"
        (cd "$work/classes" && timeout 300 "$frog" build --target web classes.flet -o "$work/classes/page" > "$work/classes.log" 2>&1)
        timeout 30 node "$here/shortcuts_web.mjs" "$(script "$work/classes/page")" > "$work/classes.got" 2>&1
        check page-classes "$work/classes.got" "$here/dew/classes.want"
        mkdir -p "$work/rooms"; cp "$here/dew/room.fletx" "$here/dew/rooms.flet" "$examples/project.pad" "$work/rooms/"
        (cd "$work/rooms" && timeout 300 "$frog" build --bytecode rooms.flet -o "$work/rooms/rooms.fletbc" > "$work/rooms.log" 2>&1)
        check bytecode-templates "$work/rooms/rooms.templates.html" "$here/dew/rooms.want"
        node "$here/webgl_runtime.mjs" > "$work/webgl-runtime.got" 2>&1
        check page-webgl-runtime "$work/webgl-runtime.got" "$here/dew/webgl_runtime.want"
        (cd "$examples" && timeout 300 "$frog" build --target web main.flet -o "$work/world-page" > "$work/world-page.log" 2>&1)
        timeout 30 node "$here/shortcuts_web.mjs" "$(script "$work/world-page")" > "$work/world-page.got" 2>&1
        check page-example "$work/world-page.got" "$examples/expected.txt"
        grep -lr "ju4j\|jwgmyD" "$work/world-page" > "$work/spirv-page.got"; : > "$work/spirv-page.want"
        check page-without-spirv "$work/spirv-page.got" "$work/spirv-page.want"
    else
        echo "skip page: node is not installed"
    fi
    mkdir -p "$work/wrong"; cp "$examples"/*.dew "$examples/project.pad" "$work/wrong/"
    printf 'import world.{World};\nconst world = World(tiem: 0.0);\nprint(world.level);\n' > "$work/wrong/main.flet"
    (cd "$work/wrong" && timeout 300 "$frog" check --no-fix main.flet > "$work/wrong.out" 2>&1); echo "exit $?" > "$work/wrong.got"
    echo "exit 1" > "$work/wrong.want"
    check froglet-wrong-name "$work/wrong.got" "$work/wrong.want"

    # 7. The SPIR-V a native program carries is, word for word, what `frog dew` writes.
    mkdir -p "$work/carried"; cp "$examples"/*.dew "$examples/project.pad" "$work/carried/"
    cat > "$work/carried/main.flet" <<'FLET'
import graphic.shader.{Program, Shader, Spirv, Target};
import world.{World};
fun show() {
    const spirv: Spirv? = World(time: 0.0).program().spirvFor(Target.Metal);
    if (spirv == null) { return; }
    for (word in spirv.vertex()) { print(word); }
    for (word in spirv.pixel()) { print(word); }
}
show();
FLET
    (cd "$work/carried" && timeout 300 "$frog" run main.flet > "$work/carried.got" 2>&1)
    cat "$work/World-vulkan/World.vert.spv" "$work/World-vulkan/World.frag.spv" | od -An -v -t u4 | tr -s ' ' '\n' | grep . > "$work/carried.want"
    check spirv-carried "$work/carried.got" "$work/carried.want"

    # 8. Each code is explained.
    for code in 1380 1381 1382 1383 1384 1385 1386 1387 1388 1389; do
        "$frog" explain FLET$code 2>&1 | grep -c "^FLET$code: " ; done | sort -u > "$work/explain.got"
    echo 1 > "$work/explain.want"
    check explain "$work/explain.got" "$work/explain.want"
fi

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
