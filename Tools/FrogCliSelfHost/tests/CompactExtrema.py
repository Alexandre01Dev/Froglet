"""CompactExtrema.py <native frog> <scratch directory> [reference frog]"""
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile


CASES = """
include std.math as math;
fun reduce(count: Int) {
    List<Int> values = [];
    for (i in 0..count) { values.add(i * i - 9); }
    print(values.length, min(values), max(values));
}
fun floats(x: Float) {
    List<Float> real = [x, -0.0, 0.0];
    print(min(real), max(real));
    real.add(math.sqrt(-1.0));
    print(min(real), max(real));
}
List<Int> whole = [4, -2, 9];
print(min(whole), max(whole));
print(min([9.5, 5.25]));
floats(0.0);
try { reduce(4096); } catch (e: Error) { print(e.code); }
"""

FALLBACKS = """
List<Any> mixed = [2, 1.5, 7];
print(min(mixed), max(mixed), typeOf(max(mixed)));
List<Any> changed = [4, 1];
List<Any> alias = changed;
alias[0] = -3.25;
print(min(changed), max(changed), alias[0]);
changed.add("text");
try { print(min(changed)); } catch (e: Error) { print(e.code); }
List<Int> empty = [];
try { print(max(empty)); } catch (e: Error) { print(e.code); }
List<Any> grown = [];
grown.add(2);
grown.add(1.5);
print(min(grown), typeOf(max(grown)));
List<Int> shared = [3, 5];
fun change() { shared[1] = 8; }
change();
print(max(shared));
fun captured() {
    List<Int> items = [1, 2];
    fun(): Int read = fun(): Int => items[0];
    print(min(items), read());
}
captured();
"""

OBSERVER = """
include std.memory as memory;
fun bytes(): Int { return memory.bytes(); }
fun observed() {
    Int before = bytes();
    List<Int> values = [];
    for (i in 0..4096) { values.add(i); }
    print(bytes() - before, min(values), max(values));
}
observed();
"""


def main(frog, scratch, reference=None):
    root = Path(tempfile.mkdtemp(dir=scratch, prefix='extrema.')).resolve()
    env = dict(os.environ, HOME=str(root), USERPROFILE=str(root), FROG_DEV_OPT='1',
               FROG_CHECK_KINDS='0', FROG_CHECK_NATIVE_MODULE='1', NO_COLOR='1')

    def build(name, source, control=False):
        src = root / (name + '.flet')
        src.write_text(source)
        exe = root / (name + ('.exe' if os.name == 'nt' else ''))
        compiler = (reference or frog) if control else frog
        checked = '1' if control and not reference else '0'
        subprocess.run([compiler, 'build', '--native', '--dev', '--malloc', 'malloc',
                        '-o', exe, src], env=dict(env, FROG_CHECK_KINDS=checked), check=True)
        cache = root / '.frog/cache/selfhost-rt'
        return exe, next(cache.glob(f'work_{name}-*/module.ll')).read_text()

    def run(exe, **settings):
        p = subprocess.run([exe], env=dict(env, **settings), capture_output=True, text=True)
        return p.returncode, p.stdout, p.stderr

    def forms(ir):
        return re.findall(r'select i1 %\w+, i32 (?:0|-1), i32 ([12])\b', ir)

    exe, ir = build('numbers', CASES)
    assert sorted(forms(ir)) == ['1', '1', '2', '2'], forms(ir)
    assert ir.count('load i8, ptr @froglet_oom_catchable') == 4
    expected = '-2 9\n5.25\n-0 0\nNaN NaN\n4096 -9 16769016\n'
    actual = run(exe)
    assert actual == (0, expected, ''), actual
    control, original = build('control', CASES, True)
    assert not forms(original)
    assert run(control) == actual
    # 4096 tagged elements exceed this quota; compact elements would fit.
    quota = run(control, FROGLET_MEMORY_QUOTA='49152')
    assert quota == (0, expected.rsplit('4096', 1)[0] + 'FLET9030\n', ''), quota
    assert run(exe, FROGLET_MEMORY_QUOTA='49152') == quota
    # Find caught failures during growth, independent of startup allocations.
    for mode in ['FROGLET_FAIL_ALLOC_AT', 'FROGLET_FAIL_ALLOC_ONE_IN']:
        for n in range(1, 81):
            setting = {mode: str(n)} if mode.endswith('_AT') else {mode: '31', 'FROGLET_FAIL_ALLOC_SEED': str(n)}
            if run(control, **setting) == quota:
                assert run(exe, **setting) == quota, setting
                break
        else:
            raise AssertionError(f'no caught growth failure for {mode}')
    for settings in [dict(FROGLET_MEMORY_QUOTA='262144'),
                     dict(FROGLET_FAIL_ALLOC_ONE_IN='1000000', FROGLET_FAIL_ALLOC_SEED='7')]:
        assert run(exe, **settings) == run(control, **settings) == (0, expected, '')
    other, ir = build('fallbacks', FALLBACKS)
    assert not forms(ir)
    result = run(other)
    assert result == (0, '1.5 7 Float\n-3.25 1 -3.25\nFLET3002\nFLET2507\n1.5 Float\n8\n1 1\n', ''), result
    observed, ir = build('observed', OBSERVER)
    assert not forms(ir)
    status, out, err = run(observed)
    assert status == 0 and not err and out.endswith(' 0 4095\n') and int(out.split()[0]) >= 4096 * 16
    print('Compact extrema: storage, failures, aliases and observers passed.')


if __name__ == '__main__':
    main(*sys.argv[1:])
