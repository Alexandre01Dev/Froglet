#!/usr/bin/env bash
# Proves DEW, the shader language of .dew files (Docs/froglet/shader.md): what the parser accepts and lists, every
# mistake of tests/dew/mistakes.dew with its code and its place, the text of each example for each target, that text
# read by a compiler of GLSL, the library graphic.shader kept in step with the host surface, and what a Froglet program
# sees of a .dew file.
#
#   Tools/FletSelfHost/tests/dew.sh <native frog> <work folder> [parser]
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <work folder>: a new folder.
# With `parser`, only the parser and the checker. $FLETVM: a FletVm that runs the file named by FLETVM_FILE. glslc, spirv-val, spirv-cross, dxc and slangc are references of the
# tests, never tools of frog: they are looked for on PATH and in $VULKAN_SDK/bin, and without one its checks are skipped,
# and said. One `FAIL` line per failing check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
usage="usage: dew.sh <native frog> <work folder> [parser]"
frog=${1:?$usage}
work=${2:?$usage}
only=${3:-}
fletvm=${FLETVM:-}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
examples=$root/Examples/Froglet/shaders
passed=0; total=0
[ -z "${VULKAN_SDK:-}" ] || PATH=$PATH:$VULKAN_SDK/bin
tool() { # tool <name>: where it is, or nothing, and then it is said
    command -v "$1" || { echo "skip $1: not installed" >&2; true; }
}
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
    glslc=$(tool glslc); validator=$(tool spirv-val); cross=$(tool spirv-cross); dxc=$(tool dxc); slangc=$(tool slangc)
    for pair in sea:Waves sea:Foam sea:Ocean land:Terrain land:Light land:Fog world:World lamps:Lamps blur:Blur; do
        file=${pair%%:*}; name=${pair##*:}
        for target in web opengl vulkan metal d3d12; do
            out=$work/$name-$target
            timeout 60 "$frog" dew "$examples/$file.dew" "$name" --target "$target" -o "$out" > "$work/text-$name-$target.log" 2>&1
            is "text-$name-$target" $?
            # The SPIR-V frog writes is right by the rules of Vulkan 1.0; and for Direct3D 12 it becomes HLSL the way an
            # engine does it, which that system's own compiler takes.
            for stage in vert frag; do
                case $target in web|opengl) continue ;; esac
                [ -z "$validator" ] || {
                    "$validator" --target-env vulkan1.0 "$out/$name.$stage.spv" > "$work/spirv-$name-$target-$stage.log" 2>&1
                    is "spirv-$name-$target-$stage" $?
                }
                [ "$target" = d3d12 ] && [ -n "$cross" ] && [ -n "$dxc" ] || continue
                case $stage in vert) profile=vs_6_0 ;; *) profile=ps_6_0 ;; esac
                "$cross" "$out/$name.$stage.spv" --hlsl --shader-model 60 --output "$out/$name.$stage.hlsl" > "$work/hlsl-$name-$stage.log" 2>&1 &&
                    "$dxc" -T $profile -E main "$out/$name.$stage.hlsl" -Fo "$out/$name.$stage.dxil" >> "$work/hlsl-$name-$stage.log" 2>&1
                is "hlsl-$name-$stage" $?
            done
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

    # The same shaders as one module of Slang: its own compiler takes them for each of the systems, a compiler of HLSL
    # reads the text, which keeps to the forms the two have in common, and what cannot cross is an error.
    for pair in sea:Waves sea:Ocean land:Terrain land:Light world:World lamps:Lamps blur:Blur functions:Placed; do
        file=${pair%%:*}; name=${pair##*:}; from=$examples
        [ "$file" = functions ] && from=$here/dew
        timeout 60 "$frog" dew "$from/$file.dew" "$name" --slang -o "$work/slang" > "$work/slang-$name.log" 2>&1
        is "slang-$name" $?
        for module in "$work/slang/$name"*.slang; do
            [ -n "$slangc" ] || break
            pass=$(basename "$module" .slang)
            for target in spirv metal hlsl; do
                for stage in vertex:vertexMain fragment:fragmentMain; do
                    "$slangc" "$module" -target $target -stage ${stage%%:*} -entry ${stage##*:} -o "$work/slang/$pass.${stage%%:*}.$target" 2>&1 ||
                        echo "exit $?"
                done > "$work/slangc-$pass-$target.log"
                # A warning is a fault too: the module is ours.
                [ ! -s "$work/slangc-$pass-$target.log" ]; is "slangc-$pass-$target" $?
            done
        done
        [ -n "$glslc" ] || continue
        for module in "$work/slang/$name"*.slang; do
            for stage in vertex:vertexMain fragment:fragmentMain; do
                pass=$(basename "$module" .slang)
                "$glslc" -x hlsl --target-env=vulkan1.0 -fauto-map-locations -fauto-bind-uniforms -fshader-stage=${stage%%:*} -fentry-point=${stage##*:} "$module" -o "$work/slang/$pass.${stage%%:*}.spv" > "$work/slang-$pass-${stage%%:*}.log" 2>&1
                is "slang-$pass-${stage%%:*}" $?
            done
        done
    done
    # An exception (`on metal`) is Slang's own form: its compiler takes the branch of the system it writes for.
    if [ -n "$slangc" ]; then
        timeout 60 "$frog" dew "$here/dew/crossing.dew" Crossing --slang -o "$work/crossing" > "$work/slangc-crossing.log" 2>&1
        for target in spirv metal hlsl; do
            for stage in vertex:vertexMain fragment:fragmentMain; do
                "$slangc" "$work/crossing/Crossing.slang" -target $target -stage ${stage%%:*} -entry ${stage##*:} -o "$work/crossing/$target.${stage%%:*}" 2>&1 || echo "exit $?"
            done > "$work/slangc-crossing-$target.log"
            [ ! -s "$work/slangc-crossing-$target.log" ]; is "slangc-crossing-$target" $?
        done
        for target in metal hlsl; do echo "$target $(grep -c '= dewMod' "$work/crossing/$target.fragment")"; done > "$work/slangc-own-branch.got"
        printf 'metal 1\nhlsl 0\n' > "$work/slangc-own-branch.want"
        check slangc-own-branch "$work/slangc-own-branch.got" "$work/slangc-own-branch.want"
    fi
    timeout 60 "$frog" dew "$here/dew/crossing.dew" Crossing --slang > "$work/crossing.got" 2>&1
    timeout 60 "$frog" dew "$here/dew/crossing.dew" Stopped --slang >> "$work/crossing.got" 2>&1
    check slang-crossing "$work/crossing.got" "$here/dew/crossing.want"

    # What a file has too much of does not reach the card either.
    timeout 60 "$frog" dew "$here/dew/spare.dew" Spare --target web -o "$work/Spare-web" > "$work/spare.log" 2>&1
    awk -f "$here/dew/unread.awk" "$work/Spare-web/Spare.vert" "$work/Spare-web/Spare.frag" > "$work/spare.got" 2>&1
    sed 's,//.*,,' "$work/Spare-web/Spare.vert" "$work/Spare-web/Spare.frag" | grep -cw 'never\|idle\|wet\|NEVER\|spare' >> "$work/spare.got"
    echo 0 > "$work/spare.want"
    check nothing-spare "$work/spare.got" "$work/spare.want"

    # The direction of a surface is not made one long twice, but where something may have changed it.
    for name in Straight Bent Foreign; do
        timeout 60 "$frog" dew "$here/dew/unit.dew" $name --target web -o "$work/$name-unit" > "$work/unit-$name.log" 2>&1
        helpers=$(grep -c '^vec3 dewUnit3(' "$work/$name-unit/$name.frag")
        echo "$name: $(($(grep -o 'dewUnit3(' "$work/$name-unit/$name.frag" | wc -l) - helpers)) calls, $helpers helpers"
    done > "$work/unit.got"
    check unit-once "$work/unit.got" "$here/dew/unit.want"
    # A block of GLSL inside a piece is read by a compiler of GLSL too.
    if [ -n "$glslc" ]; then
        timeout 60 "$frog" dew "$here/dew/unit.dew" Foreign --target opengl -o "$work/Foreign-opengl" > "$work/glslc-block.log" 2>&1
        "$glslc" --target-env=opengl -fauto-map-locations -fauto-bind-uniforms -fshader-stage=frag "$work/Foreign-opengl/Foreign.frag" -o "$work/Foreign-opengl/reference" >> "$work/glslc-block.log" 2>&1
        is glslc-block $?
    fi

    # GLSL has no way to a target that reads SPIR-V: said when building, with the piece that holds the block, and never
    # where the block is kept to one side.
    {
        for pair in blocks:Grain blocks:Paper blocks:Sided half:Half; do
            name=${pair##*:}
            for target in web opengl vulkan metal d3d12; do
                timeout 60 "$frog" dew "$here/dew/${pair%%:*}.dew" $name --target $target -o "$work/blocks" > "$work/blocks.log" 2>&1
                echo "$name $target: exit $? $(grep -o 'FLET1388: [A-Za-z]* holds a glsl block\|[A-Za-z]* cannot be made for [^.]*' "$work/blocks.log" | tr '\n' ' ')"
            done
        done
        mkdir -p "$work/sides"; cp "$here/dew/blocks.dew" "$here/dew/half.dew" "$work/sides/"
        cat > "$work/sides/main.flet" <<'FLET'
import blocks.{Sided};
import graphic.shader.{Program, Shader, Target};
const program = Sided(0.5).program();
for (target in [Target.Vulkan, Target.Metal, Target.Direct3d12]) { print("${program.spirvFor(target) != null}"); }
FLET
        printf 'import graphic.shader.{Program};\nimport half.{Half};\nprint(Half(0.5).program().name);\n' > "$work/sides/other.flet"
        for targets in none vulkan 'web, opengl'; do
            if [ "$targets" = none ]; then line=""; else line="dew { targets = [$targets] }"; fi
            printf 'project sides {\n    include std\n    %s\n}\n' "$line" > "$work/sides/project.pad"
            for module in main other; do
                (cd "$work/sides" && timeout 300 "$frog" check --no-fix --warnings $module.flet) > "$work/sides.log" 2>&1
                echo "$module, targets $targets: exit $? $(grep -o '^[a-z]* FLET138[89]: [A-Za-z]* holds a glsl block\|[A-Za-z]* cannot be made for [^.]*' "$work/sides.log" | tr '\n' ' ')"
            done
        done
        (cd "$work/sides" && timeout 300 "$frog" run --gc-warning off main.flet 2>&1)
    } | sed 's/ *$//' > "$work/blocks.got"
    check glsl-block-targets "$work/blocks.got" "$here/dew/blocks.want"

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
    (cd "$work/engine" && timeout 300 "$frog" run --gc-warning off main.flet) > "$work/engine.got" 2>&1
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
    (cd "$examples" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/example.got" 2>&1)
    check froglet-example "$work/example.got" "$examples/expected.txt"
    mkdir -p "$work/functions"; cp "$here/dew/functions.dew" "$here/dew/calls.flet" "$examples/project.pad" "$work/functions/"
    (cd "$work/functions" && timeout 300 "$frog" run --gc-warning off calls.flet > "$work/functions.got" 2>&1)
    check froglet-functions "$work/functions.got" "$here/dew/functions.want"
    #    Small numbers, defaults, arrays and structs of every kind. The numbers of numbers.want were computed outside of
    #    DEW too.
    mkdir -p "$work/numbers"; cp "$here/dew/numbers.dew" "$here/dew/exchange.flet" "$examples/project.pad" "$work/numbers/"
    (cd "$work/numbers" && timeout 300 "$frog" run --gc-warning off exchange.flet > "$work/numbers.got" 2>&1)
    check froglet-numbers "$work/numbers.got" "$here/dew/numbers.want"
    #    A struct of one file that another uses is one class.
    mkdir -p "$work/together"; cp "$here/dew/lantern.dew" "$here/dew/street.dew" "$here/dew/together.flet" "$examples/project.pad" "$work/together/"
    (cd "$work/together" && timeout 300 "$frog" run --gc-warning off together.flet > "$work/together.got" 2>&1)
    check froglet-together "$work/together.got" "$here/dew/together.want"
    # A struct of one file is one class for all: its values go from the shaders of a file to those of another.
    mkdir -p "$work/shared"; cp "$here"/dew/shared/*.dew "$here/dew/shared/main.flet" "$examples/project.pad" "$work/shared/"
    (cd "$work/shared" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/shared.got" 2>&1)
    check struct-of-two-files "$work/shared.got" "$here/dew/shared.want"
    if [ -n "$fletvm" ]; then
        (cd "$work/shared" && timeout 300 "$frog" build --bytecode main.flet -o "$work/shared/main.fletbc" > "$work/shared-build.log" 2>&1)
        FLETVM_FILE=$work/shared/main.fletbc timeout 30 "$fletvm" > "$work/shared-vm.got" 2>&1 < /dev/null
        check struct-of-two-files-bytecode "$work/shared-vm.got" "$here/dew/shared.want"
    else
        echo "skip struct-of-two-files-bytecode: \$FLETVM names no FletVm binary"
    fi
    mkdir -p "$work/circle"; cp "$examples/project.pad" "$work/circle/"
    printf 'import two.{Two}\nexport struct One { a: Float }\nexport shader Left(two: Two) { pixel { color = vec4(two.b) } }\n' > "$work/circle/one.dew"
    printf 'import one.{One}\nexport struct Two { b: Float }\nexport shader Right(one: One) { pixel { color = vec4(one.a) } }\n' > "$work/circle/two.dew"
    printf 'import one.{One};\nprint(One(1.0).a);\n' > "$work/circle/main.flet"
    (cd "$work/circle" && timeout 60 "$frog" check --no-fix main.flet 2>&1) | grep -o "FLET1303\|put these structs in a file of their own" | sort -u > "$work/circle.got"
    printf 'FLET1303\nput these structs in a file of their own\n' > "$work/circle.want"
    check structs-in-a-circle "$work/circle.got" "$work/circle.want"
    mkdir -p "$work/twice"; cp "$examples/project.pad" "$here/dew/shared/lamps.dew" "$work/twice/"
    printf 'import lamps.{Pair as Lamps}\nexport struct Pair { a: Float }\nexport shader Left(lamps: Lamps, pair: Pair) {\n    pixel { color = vec4(lamps.one.power * pair.a) }\n}\n' > "$work/twice/two.dew"
    printf 'import two.{Left};\nprint(Left.name);\n' > "$work/twice/main.flet"
    (cd "$work/twice" && timeout 60 "$frog" check --no-fix main.flet 2>&1) | grep -o "FLET1381\|'Pair' is a struct of two.dew\|two.dew:2:15" | sort > "$work/twice.got"
    printf "'Pair' is a struct of two.dew\nFLET1381\ntwo.dew:2:15\n" | sort > "$work/twice.want"
    check structs-of-one-name "$work/twice.got" "$work/twice.want"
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
        (cd "$work/shared" && timeout 300 "$frog" build --target web main.flet -o "$work/shared/page" > "$work/shared-page.log" 2>&1)
        timeout 30 node "$here/shortcuts_web.mjs" "$(script "$work/shared/page")" > "$work/shared-page.got" 2>&1
        check page-struct-of-two-files "$work/shared-page.got" "$here/dew/shared.want"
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

    # 7. The SPIR-V a native program carries is, word for word, what `frog dew` writes, and so is what a program gives.
    mkdir -p "$work/carried"; cp "$examples"/*.dew "$examples/project.pad" "$work/carried/"
    cat > "$work/carried/main.flet" <<'FLET'
import graphic.shader.{GlslShader, Program, Shader, Spirv, Target, shaderFromSpirv};
import world.{World};
fun show() {
    const program = World(time: 0.0).program();
    const made: Spirv? = program.spirvFor(Target.Metal);
    if (made == null) { return; }
    const again = shaderFromSpirv(program.vertex(Target.Web), program.pixel(Target.Web), made.vertex(), made.pixel());
    const spirv: Spirv? = again.program().spirvFor(Target.Metal);
    if (spirv == null) { return; }
    for (word in spirv.vertex()) { print(word); }
    for (word in spirv.pixel()) { print(word); }
}
show();
FLET
    (cd "$work/carried" && timeout 300 "$frog" run --gc-warning off main.flet > "$work/carried.got" 2>&1)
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
