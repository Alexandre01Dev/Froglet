"""Check packed integer reductions against Python and the generic iterator."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile


SOURCE = """
fun extrema(n: Int, ascending: Bool) {
    List<Int> values = [];
    for (i in 0..n) {
        Int value = if (ascending) i - 117 else ((i * 193 + n * 79) % 521) - 260;
        values.add(value);
    }
    try { print(min(values), max(values)); }
    catch (e: Error) { print(e.code); }
}
fun boundary(a: Int, b: Int) {
    List<Int> values = [a, b, b, a];
    print(max(values), min(values));
}
for (i in 0..258) { extrema(i, false); extrema(i, true); }
Int high = 9223372036854775807;
Int low = -high - 1;
boundary(high, low);
boundary(low, low);
boundary(high, high);
print(min([42]), max([-37]));
print(min(9, -1), max(-4, 3));
List<Any> items = [1, 0.125, -1];
print(min(items), max(items), typeOf(max(items)));
items.add(false);
try { print(max(items)); } catch (e: Error) { print(e.code); }
"""


def oracle():
    rows = []
    for n in range(258):
        for ascending in (False, True):
            xs = [i-117 if ascending else (i*193+n*79) % 521-260 for i in range(n)]
            rows.append(f'{min(xs)} {max(xs)}' if xs else 'FLET2507')
    low, high = -(1 << 63), (1 << 63)-1
    rows.extend([f'{high} {low}', f'{low} {low}', f'{high} {high}', '42 -37', '-1 3',
                 '-1 1 Float', 'FLET3002'])
    return rows


def main(frog, scratch):
    root = Path(tempfile.mkdtemp(dir=scratch, prefix='int-extrema.')).resolve()
    src = root/'pick.flet'
    src.write_text(SOURCE)
    expected = oracle()
    for chunks, checked in ((128, 0), (1, 0), (128, 1)):
        exe = root/('pick.exe' if os.name == 'nt' else 'pick')
        env = dict(os.environ, HOME=str(root), USERPROFILE=str(root), NO_COLOR='1',
                   FROG_CHECK_KINDS=str(checked), FROG_CHECK_NATIVE_MODULE='1')
        subprocess.run([frog,'build','--native','--release','--no-cache','--keep-ir',
                        '--chunks',str(chunks),src,'-o',exe],check=True,env=env)
        ir = '\n'.join(p.read_text() for p in (root/'.frog/cache/selfhost-rt').glob(
            'work_pick-*/module.ll' if chunks > 1 else 'work_pick-*/unit_*.ll'))
        assert ir
        active = chunks > 1 and not checked and os.name != 'nt'
        for op in ('min','max'):
            assert ir.count(f'define internal i64 @fl.{op}.ints(') == int(active)
            assert (f'call i64 @fl.{op}.ints(' in ir) == active
        for limit in ({}, {'FROGLET_MEMORY_QUOTA':'16777216'}):
            p = subprocess.run([exe], env=dict(env, **limit), capture_output=True, text=True, check=True)
            got = p.stdout.splitlines()
            assert len(got)==len(expected), (len(got), got[-10:])
            for i, (actual, want) in enumerate(zip(got, expected)):
                assert actual==want, (i, actual, want)
            assert not p.stderr, p.stderr
    print(f'Integer extrema: {len(expected)} results in each of six runs.')


if __name__ == '__main__':
    main(*sys.argv[1:])
