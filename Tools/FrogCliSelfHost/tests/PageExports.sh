#!/usr/bin/env bash
# FROG=/path/to/self-hosted/frog bash Tools/FrogCliSelfHost/tests/PageExports.sh
# Test the page VM's JavaScript exports. This does not test WebAssembly generation.
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
frog=${FROG:?set FROG to the self-hosted frog}
work=$(mktemp -d "${TMPDIR:-/tmp}/frog-page-exports.XXXXXX")
trap 'rm -rf "$work"' EXIT
cp "$root/Examples/Froglet/wasm-demo/graph.flet" "$work/"
cat > "$work/names.flet" <<'FLET'
include std.math as math;
fun unused(): Int { return 7; }
internal fun hidden(): Int { return 8; }
export fun sqrt(x: Float): Float { return math.sqrt(x) + 1.0; }
export fun run(): Float { return sqrt(9.0); }
export fun call(): Int { return 42; }
FLET
for name in graph names; do
    "$frog" build --target web "$work/$name.flet" -o "$work/$name"
done
echo '{"type":"module"}' > "$work/package.json"
cd "$work"
node --input-type=module <<'JS'
import assert from 'node:assert/strict';
import * as g from './graph/graph.js';
import * as names from './names/names.js';
g.reset(16);
assert.deepEqual([g.count(), g.edges(), g.edgeA(0), g.edgeB(0)], [16, 15, 1, 0]);
assert.deepEqual([g.x(0), g.y(0)], [10, 0]);
const energy = g.step(2);
assert.ok(Number.isFinite(energy) && Math.abs(energy - 13.50595368609236) < 1e-10);
assert.notEqual(g.x(0), 10);
g.call('reset', 16);
assert.equal(g.call('step', 2).f, energy);
assert.equal(g.layout, undefined);
assert.equal(g.call('tan', 0), undefined);
assert.equal(names.sqrt(9), 4);
assert.equal(names.run(), 4);
assert.equal(names.call('call'), 42);
for (const name of ['hidden', 'unused']) {
    assert.equal(names[name], undefined);
    assert.equal(names.call(name), undefined);
}
console.log('PASS: named exports, dependencies, Float results and unused function removal');
JS
