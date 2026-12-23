#!/usr/bin/env bash
# `import cloud.slang.{density}` in a .dew file (Docs/froglet/shader.md, Cli/SlangTools.flet): what a Slang file gives,
# who allows it, and what is refused. Needs slangc and spirv-cross ($VULKAN_SDK/bin or PATH) for the shaders it makes;
# without them those checks are skipped, and the refusals still run. spirv-val, glslangValidator and glslc are used
# when they are there.
#
#   Tools/FrogCliSelfHost/tests/SlangImport.sh <frog> <work folder>
#
# Exit 0 when every check passes.
set -u
frog=${1:?usage: SlangImport.sh <frog> <work folder>}
work=${2:?usage: SlangImport.sh <frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
rm -rf "$work"
mkdir -p "$work/home"
work=$(cd "$work" && pwd -P)
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root" FROG_JOBS="${FROG_JOBS:-3}"
failed=0
ok() { echo "ok   $1"; }
bad() { echo "FAIL $1"; failed=1; }
has() { # <name> <file> <text>...: every text is in the file
    local name="$1" file="$2" text
    shift 2
    for text in "$@"; do
        grep -qF -- "$text" "$file" || { bad "$name: no '$text' in: $(head -c 600 "$file")"; return; }
    done
    ok "$name"
}
tool() { # <name>: its path, from $VULKAN_SDK/bin then PATH
    if [ -n "${VULKAN_SDK:-}" ] && [ -x "$VULKAN_SDK/bin/$1" ]; then echo "$VULKAN_SDK/bin/$1"; else command -v "$1"; fi
}

manifest() { # <folder> <what is in dew { }> [name]
    printf 'project %s {\n    version = "0.1.0"\n    include std\n    dependencies {\n        acme.water { path = "../water" }\n    }\n    dew {\n        %s\n    }\n}\n' "${3:-game}" "$2" > "$1/project.pad"
}
mkdir -p "$work/game/fx" "$work/water"
cd "$work/game" || exit 1
manifest . 'slang = [game, acme.water]'
printf 'project acme.water {\n    version = "0.1.0"\n    include std\n    dew { slang = [acme.water] }\n}\n' > ../water/project.pad
cat > fx/cloud.slang <<'SLANG'
// The clouds of another engine: none of this file is DEW.
import hash;

static const float SCALE = 3.0;

/* float hidden(float x) { return x; } */
[ForceInline]
public float density(float3 at, float time = 0.0) {
    float total = 0.0;
    for (int i = 0; i < 4; i++) {
        total += hash(at * SCALE * float(i + 1) + time) / float(i + 1);
    }
    return saturate(total * 0.5);
}

public float3x3 turned(in float angle) {
    return float3x3(cos(angle), -sin(angle), 0, sin(angle), cos(angle), 0, 0, 0, 1);
}

public int chosen(bool first, int one, int two) { return first ? one : two; }
float hiddenOne(float x) { return x; }
public T twice<T : __BuiltinFloatingPointType>(T x) { return x * T(2.0); }
public void split(float3 at, out float a, out float b) { a = at.x; b = at.y; }
public float mix(float x) { return x; }
public float half3(float x) { return x; }
public float half3(float3 x) { return x.x; }
SLANG
echo 'public float hash(float3 p) { return frac(sin(dot(floor(p), float3(12.9898, 78.233, 37.719))) * 43758.5453); }' > fx/hash.slang
cat > sky.dew <<'DEW'
// A sky with the clouds of another engine.
import fx.cloud.slang.{density, turned, chosen}

export shader Sky(time: Float, line: Texture, density2: Float = 0.5, tint: Color = #3af) {
    vary count: Int
    vertex { count = chosen(position.x > 0.0, 1, 2) }
    pixel {
        const cloud = density(vec3(uv, 0.0), time) * density2
        const moved = turned(time) * vec3(uv, 1.0)
        color = mix(tint, texture(line, moved.xy), cloud) * Float(count)
        on metal { color.r = 0.25 } else { color.r = 0.75 }
    }
}
DEW
cat > ../water/foam.slang <<'SLANG'
public float foam(float2 at) { return step(0.5, frac(at.x * 4.0 + at.y)); }
SLANG
cat > ../water/water.dew <<'DEW'
import foam.slang.{foam}

export shader Waves(strength: Float = 1.0) { pixel { color = vec4(vec3(foam(uv) * strength), 1.0) } }
DEW
cat > main.flet <<'FLET'
import sky.{Sky};
import acme.water.{Waves};
import graphic.shader.{Program, TextureSlot};

for (program in Sky(0.0).passes()) {
    print("${program.name}: ${program.uniforms.length} numbers, ${program.textures.length} textures, ${program.spirv.length} times SPIR-V");
    print("block ${program.webPixel.contains("uniform Dew")}, texture ${program.webPixel.contains("sampler2D ${program.textures[0].name};")}");
}
print(Waves().passes()[0].webPixel.contains("fract"));
FLET

# refused <name> <text...>: `frog dew bad.dew` says every text, and gives nothing.
refused() {
    local name="$1"
    shift
    if "$frog" dew bad.dew Bad > "$work/out" 2>&1; then bad "$name: accepted"; return; fi
    has "$name" "$work/out" "FLET1390" "$@"
}
bad_dew() { # <import line> <expression>
    printf 'import %s\n\nexport shader Bad(time: Float) { pixel { color = vec4(vec3(%s), 1.0) } }\n' "$1" "$2" > bad.dew
}

# ==== who allows it ====

bad_dew 'fx.cloud.slang.{density}' 'density(vec3(uv, 0.0), time)'
manifest . 'targets = [web, vulkan]'
refused project-does-not-say 'started for it only when the project says so: slang = [game] in the dew { } of its project.pad'
manifest . 'slang = [acme.water]'
refused project-names-only-its-package 'slang = [game]'
mkdir -p "$work/loose"
cp bad.dew fx/cloud.slang fx/hash.slang "$work/loose/"
sed -i.bak 's/fx\.//' "$work/loose/bad.dew"
(cd "$work/loose" && "$frog" dew bad.dew Bad) > "$work/out" 2>&1
has file-of-no-project "$work/out" FLET1390 "<the project's name>"
manifest . 'slang = [game]'
"$frog" check main.flet > "$work/out" 2>&1
has package-the-project-does-not-allow "$work/out" FLET1390 'slang = [acme.water] in the dew { } of its project.pad'
manifest . 'slang = [game, acme.water]'
cp ../water/project.pad "$work/water.pad"
sed -i.bak '/dew {/d' ../water/project.pad
"$frog" check main.flet > "$work/out" 2>&1
has package-that-does-not-say "$work/out" FLET1390 'the package acme.water does not say that it has Slang files'
cp "$work/water.pad" ../water/project.pad

"$frog" build --bytecode -o "$work/page.fletbc" main.flet > "$work/out" 2>&1
has bytecode "$work/out" FLET1390 'never for a bytecode file, which is what a page of a server is'

# ==== what DEW can call ====

for each in "hiddenOne|hiddenOne(time)|it is not public" "twice|twice(time)|it is generic" "split|split(time)|it gives 'void'" "half3|half3(time)|it is there more than once" ; do
    IFS='|' read -r name call text <<< "$each"
    bad_dew "fx.cloud.slang.{$name}" "$call"
    refused "function-$name" "$text"
done
bad_dew 'fx.cloud.slang.{hidden}' 'hidden(time)'
"$frog" dew bad.dew Bad > "$work/out" 2>&1
has function-in-a-comment "$work/out" FLET1381 "has no 'hidden'"

# ==== the tools ====

# A tool of ours in the place of the real one: what frog gives it, and what frog bears of it.
fake() { # <what it does when it compiles>
    mkdir -p "$work/fake/bin"
    printf '#!/bin/sh\ncase "$1" in -v|--revision) echo fake 1; exit 0 ;; esac\n%s\n' "$1" > "$work/fake/bin/slangc"
    cp "$work/fake/bin/slangc" "$work/fake/bin/spirv-cross"
    chmod +x "$work/fake/bin/slangc" "$work/fake/bin/spirv-cross"
}
bad_dew 'fx.cloud.slang.{density}' 'density(vec3(uv, 0.0), time)'
PATH=/usr/bin:/bin VULKAN_SDK= refused no-slangc 'slangc is neither in $VULKAN_SDK/bin nor in a folder of PATH'
mkdir -p "$work/here"
fake 'exit 0'
cp "$work/fake/bin/"* .
PATH=.:/usr/bin:/bin VULKAN_SDK=. refused no-tool-of-the-current-folder 'slangc is neither in'
fake '/usr/bin/env > "$0.env"; echo "error[E1]: said by a fake"; exit 1'
SECRET_OF_THE_USER=1 VULKAN_SDK="$work/fake" refused tool-fails 'slangc: error[E1]: said by a fake'
if grep -v '^\(PWD\|SHLVL\|_\)=' "$work/fake/bin/slangc.env" | grep -q .; then bad "empty-environment: $(cat "$work/fake/bin/slangc.env")"; else ok empty-environment; fi
fake '/usr/bin/yes wrong | /usr/bin/head -c 30000000; exit 1'
VULKAN_SDK="$work/fake" refused much-text 'slangc: wrong'
[ "$(wc -c < "$work/out")" -lt 40000 ] && ok much-text-is-cut || bad "much-text-is-cut: $(wc -c < "$work/out")"
fake '/bin/sleep 60'
start=$(date +%s)
VULKAN_SDK="$work/fake" refused too-long 'slangc: it took more than twenty seconds'
[ $(($(date +%s) - start)) -lt 40 ] && ok too-long-is-ended || bad "too-long-is-ended: $(($(date +%s) - start)) s"
fake 'while [ $# -gt 0 ]; do [ "$1" = -o ] && echo not SPIR-V > "$2"; [ "$1" = -depfile ] && echo "x: /etc/hosts" > "$2"; shift; done; exit 0'
VULKAN_SDK="$work/fake" refused not-spirv 'could not be made for web'

if [ -z "$(tool slangc)" ] || [ -z "$(tool spirv-cross)" ]; then
    echo "skip the shaders themselves: slangc or spirv-cross is not installed"
    [ "$failed" = 0 ] && echo "ALL OK"
    exit "$failed"
fi

# ==== a shader made of both languages ====

"$frog" run main.flet > "$work/out" 2>&1
printf 'Sky: 5 numbers, 1 textures, 4 times SPIR-V\nblock true, texture true\ntrue\n' > "$work/want"
if diff "$work/want" "$work/out" > "$work/diff"; then ok run; else bad "run: $(head -c 600 "$work/out")"; fi

for target in web opengl vulkan metal d3d11 d3d12; do
    "$frog" dew sky.dew Sky --target $target -o "$work/$target" > "$work/out" 2>&1 || bad "dew-$target: $(head -c 600 "$work/out")"
done
has names-of-the-block "$work/web/Sky.frag" 'layout(std140) uniform Dew' 'uniform highp sampler2D dewLine;'
grep -q '0\.25' "$work/metal/Sky.frag" && ! grep -q '0\.25' "$work/vulkan/Sky.frag" && ok exceptions || bad exceptions
out=$(sed -n 's/^\(flat \)\{0,1\}out .* \(.*\);/\2/p' "$work/web/Sky.vert" | sort)
in=$(sed -n 's/^\(flat \)\{0,1\}in .* \(.*\);/\2/p' "$work/web/Sky.frag" | sort)
[ -n "$out" ] && [ "$out" = "$in" ] && ok names-from-stage-to-stage || bad "names-from-stage-to-stage: '$out' and '$in'"
validator=$(tool glslangValidator)
if [ -n "$validator" ]; then
    for target in web opengl; do
        for stage in vert frag; do
            "$validator" "$work/$target/Sky.$stage" > "$work/out" 2>&1 && ok "glsl-$target-$stage" || bad "glsl-$target-$stage: $(head -c 600 "$work/out")"
        done
    done
fi
validator=$(tool spirv-val)
if [ -n "$validator" ]; then
    for target in vulkan metal d3d11 d3d12; do
        for stage in vert frag; do
            "$validator" --target-env vulkan1.0 "$work/$target/Sky.$stage.spv" > "$work/out" 2>&1 && ok "spirv-$target-$stage" || bad "spirv-$target-$stage: $(head -c 600 "$work/out")"
        done
    done
fi

# The program that is built needs none of the tools.
"$frog" build --native -o "$work/program" main.flet > "$work/out" 2>&1 || bad "build: $(head -c 600 "$work/out")"
PATH=/usr/bin:/bin VULKAN_SDK= "$work/program" > "$work/out" 2>&1
if diff "$work/want" "$work/out" > "$work/diff"; then ok built-program-alone; else bad "built-program-alone: $(head -c 600 "$work/out")"; fi
"$frog" build --target web main.flet -o "$work/site" > "$work/out" 2>&1
if grep -rqF 'uniform Dew' "$work/site"; then ok page-has-the-glsl; else bad "page-has-the-glsl: $(head -c 600 "$work/out")"; fi

# ==== what is kept ====

# The name of a kept result is a hash of all that made it, each part with its length before it.
mkdir -p "$work/keys/Cli" "$work/keys/Host"
cp "$root/Tools/FrogCliSelfHost/src/Cli/Sha256.flet" "$work/keys/Cli/"
cp "$root/Tools/FletSelfHost/Host/Chars.flet" "$root/Tools/FletSelfHost/Host/UnicodeTables.flet" "$work/keys/Host/"
printf 'project keys {\n    include std\n}\n' > "$work/keys/project.pad"
cat > "$work/keys/main.flet" <<'FLET'
import Cli.Sha256.{sha256OfTexts};

print(sha256OfTexts(["a\n\nb"]) == sha256OfTexts(["a", "b"]));
print(sha256OfTexts(["a", "1:b"]) == sha256OfTexts(["a1:", "b"]));
print(sha256OfTexts(["ab", ""]) == sha256OfTexts(["ab"]));
print(sha256OfTexts(["ab", "c"]) == sha256OfTexts(["ab", "c"]));
FLET
(cd "$work/keys" && "$frog" run main.flet) > "$work/out" 2>&1
if [ "$(tr '\n' ' ' < "$work/out")" = "false false false true " ]; then ok keys-of-two-jobs; else bad "keys-of-two-jobs: $(head -c 600 "$work/out")"; fi

# With a compiler that only fails behind the same name, a kept result is still used: the version is the same.
kept() { find "$work/home/.frog/cache/selfhost-rt/slang" -name made.txt | wc -l | tr -d ' '; }
"$frog" dew sky.dew Sky > "$work/first" 2>&1
before=$(kept)
"$frog" dew sky.dew Sky > "$work/second" 2>&1
[ "$before" -gt 0 ] && [ "$before" = "$(kept)" ] && cmp -s "$work/first" "$work/second" && ok kept || bad "kept: $before then $(kept)"
sed -i.bak 's/43758\.5453/43758.25/' fx/hash.slang
"$frog" dew sky.dew Sky > "$work/third" 2>&1
grep -q '43758\.25' "$work/third" && ok changed-import-is-seen || bad "changed-import-is-seen: $(head -c 300 "$work/third")"
one=$(find "$work/home/.frog/cache/selfhost-rt/slang" -name fragment.glsl | head -1)
for each in $(find "$work/home/.frog/cache/selfhost-rt/slang" -name fragment.glsl); do echo "// changed" >> "$each"; done
"$frog" dew sky.dew Sky > "$work/fourth" 2>&1
grep -q uniform "$work/fourth" && cmp -s "$work/third" "$work/fourth" && ok changed-result-is-made-again || bad "changed-result-is-made-again ($one)"

# ==== what comes back from the compiler ====

wrong() { # <name> <Slang text> <text...>
    local name="$1"
    printf '%s\n' "$2" > fx/wrong.slang
    shift 2
    bad_dew 'fx.wrong.slang.{wrong}' 'wrong(time)'
    refused "$name" "$@"
}
wrong error-in-the-slang-file 'public float wrong(float x) { return y; }' 'slangc: error' 'wrong.slang:1:'
wrong value-of-its-own 'cbuffer Own { float mine; }; public float wrong(float x) { return x + mine; }' 'it reads a value of its own'
wrong texture-of-its-own 'Texture2D<float4> own; public float wrong(float x) { return own.Load(int3(1, 1, 0)).x; }' 'it reads a value of its own'
wrong buffer-of-its-own 'RWStructuredBuffer<float> own; public float wrong(float x) { own[0] = x; return x; }' 'it reads a value of its own'
wrong more-than-every-card-has 'public float wrong(float x) { return float(double(x) * 1.5lf); }' FP64
echo 'public float secret(float x) { return x; }' > "$work/secret.slang"
wrong import-that-leaves 'import "../../secret"; public float wrong(float x) { return secret(x); }' 'secret.slang, which is outside of its own project or package'
ln -s "$work/secret.slang" fx/linked.slang
wrong link-that-leaves 'import linked; public float wrong(float x) { return secret(x); }' 'which is outside of its own project or package'
# Slang has no way to write these names in an import, and none may become a word of the program. (A backslash is refused
# with them, but frog reads no folder that has one.)
for each in 'quote"here' $'line\nbreak'; do
    mkdir -p "$work/$each"
    cp -R project.pad main.flet sky.dew fx "$work/$each/"
    (cd "$work/$each" && "$frog" dew sky.dew Sky) > "$work/out" 2>&1 && bad "folder-with-a-${each:0:4}: accepted"
    has "folder-with-a-${each:0:4}" "$work/out" FLET1390 'has a quotation mark, a backslash or a line break, that Slang cannot import'
done
# A home with a line break in its name: what is kept there could not be told apart, so nothing is kept.
mkdir -p "$work/home"$'\n'"two"
HOME="$work/home"$'\n'"two" USERPROFILE="$work/home"$'\n'"two" "$frog" dew sky.dew Sky > "$work/out" 2>&1
has kept-in-a-folder-with-a-line-break "$work/out" FLET1390 'has a line break: what is kept of it could not be read back'
"$frog" dew sky.dew Sky --slang > "$work/out" 2>&1
has export-says-why-not "$work/out" 'it calls density of cloud.slang, which your engine can import itself'

[ "$failed" = 0 ] && echo "ALL OK"
exit "$failed"
