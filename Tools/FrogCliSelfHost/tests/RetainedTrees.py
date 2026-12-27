"""RetainedTrees.py <native frog> <scratch directory>"""
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile


SOURCE = """include std.cli as cli;
record Fork { second: Fork?, first: Fork? }
fun produce(n: Int): Fork {
    if (n == 0) { return Fork(first: null, second: null); }
    return Fork(first: produce(n - 1), second: produce(n - 1));
}
fun weigh(f: Fork?): Int {
    if (f == null) { return 7; }
    return 5 + weigh(f.first) + weigh(f.second);
}
fun inspect(n: Int, stop: Int): Int {
    if (stop == 4) { return 40; }
    print("before");
    Fork saved = produce(n);
    Int total = 0;
    for (i in 0..n) { total += i; }
    print("during", total);
    if (stop == 1) { return 10; }
    if (stop == 2) { throw Error("FLET2005", "stopped"); }
    if (stop == 3) { total += 9223372036854775807; }
    Int score = weigh(saved);
    print("after");
    return score + total;
}
print(inspect(7, cli.args().length));
"""


# Record the order of operations in a private copy of the emitted IR.
# Null is a no-op on the ordinary path and after the reader's release.
PROBE = """
@trace = internal global i64 0
declare void @exit(i32) noreturn
define internal void @event(i64 %digit) {
  %old = load i64, ptr @trace
  %shift = mul i64 %old, 10
  %next = add i64 %shift, %digit
  store i64 %next, ptr @trace
  ret void
}
define internal void @observe_free(ptr %p) {
  %empty = icmp eq ptr %p, null
  br i1 %empty, label %done, label %release
release:
  call void @event(i64 3)
  call void @froglet_mem_free(ptr %p)
  br label %done
done:
  ret void
}
define internal void @verify() {
  %seen = load i64, ptr @trace
  %ok = icmp eq i64 %seen, EXPECTED
  br i1 %ok, label %pass, label %fail
fail:
  call void @exit(i32 79)
  unreachable
pass:
  ret void
}
"""


def main(frog, scratch):
    root = Path(tempfile.mkdtemp(dir=scratch, prefix='retained.')).resolve()
    repo = Path(__file__).resolve().parents[3]
    env = dict(os.environ, HOME=str(root), USERPROFILE=str(root), FROG_REPO_ROOT=str(repo),
               FROG_CHECK_NATIVE_MODULE='1', FROG_FLETOBJ='0', NO_COLOR='1')
    for key in ('FROGLET_MEMORY_QUOTA', 'FROGLET_FAIL_ALLOC_AT', 'FROGLET_FAIL_ALLOC_ONE_IN',
                'FROGLET_FAIL_ALLOC_SEED', 'FROGLET_GC_THRESHOLD', 'FROG_RUNTIME_GC_THRESHOLD'):
        env.pop(key, None)

    def build(name, source, mode='auto', checked=False, entry=None):
        src = root / (name + '.flet')
        src.write_text(source)
        exe = root / (name + '-' + mode + ('.exe' if os.name == 'nt' else ''))
        subprocess.run([frog, 'build', '--native', '--dev', '--clang', '--keep-ir', '--chunks', '128',
                        '--malloc', 'malloc', '--gc', mode, *(['--entry', entry] if entry else []),
                        src, '-o', exe], check=True, env=dict(env, FROG_CHECK_KINDS=str(int(checked))))
        path, = root.glob('.frog/cache/selfhost-rt/work_' + name + '-*/module.ll')
        return exe, path.read_text(), path

    def run(exe, count=0, **settings):
        p = subprocess.run([exe, *(['x'] * count)], capture_output=True, timeout=15, env=dict(env, **settings))
        assert p.returncode >= 0, (exe, p)
        return p.returncode, p.stdout, p.stderr

    ref, slow, _ = build('hold', SOURCE, 'reference')
    opt, ir, path = build('hold', SOURCE)
    assert 'tree.build:' not in slow and ir.count('tree.build:') == 1
    expected = [run(ref, i) for i in range(5)]
    assert [run(opt, i) for i in range(5)] == expected
    assert expected[0] == (0, b'before\nduring 21\nafter\n3088\n', b''), expected
    assert expected[1] == (0, b'before\nduring 21\n10\n', b'')
    assert b'stopped' in expected[2][2] and b'FLET2003' in expected[3][2]
    assert expected[4] == (0, b'40\n', b'')

    if os.name == 'posix':
        link = [Path(s.strip('"')) for s in path.with_name('link.rsp').read_text().splitlines()]
        rt = [p for p in link if p.name != 'module.o']
        assert len(rt) == 2, link
        code = ir.replace('call void @froglet_mem_free(', 'call void @observe_free(')
        for label, digit in [('build', 1), ('visit', 2), ('original', 4), ('record', 5)]:
            marker = 'tree.' + label + ':'
            assert code.count(marker) == 1
            code = code.replace(marker, marker + f'\n  call void @event(i64 {digit})')
        code, changed = re.subn(r'^tree.done:\n  .* = phi i64 .*$', r'\g<0>\n  call void @event(i64 6)', code, flags=re.M)
        assert changed == 1
        code, changed = re.subn(r'^  call void @flet_top\(.*$', r'\g<0>\n  call void @verify()', code, flags=re.M)
        assert changed == 1

        def probe(trace, text=code):
            ll = root / ('trace' + str(trace) + '.ll')
            ll.write_text(text + PROBE.replace('EXPECTED', str(trace)))
            exe = ll.with_suffix('')
            subprocess.run(['clang', '-O2', '-Wno-override-module', ll, *rt,
                            '-lm', '-ldl', '-lpthread', '-o', exe], check=True, env=env)
            return exe

        assert run(probe(1236)) == expected[0]
        # Replace the actual root's links after the loop. The traversal
        # must now visit just one leaf, irrespective of the original depth.
        cut = code.replace('tree.visit:', '''tree.visit:
  %base = load ptr, ptr %tree.rows
  %index = load i32, ptr %base
  %root = getelementptr i64, ptr %base, i32 %index
  store i64 0, ptr %root''')
        assert run(probe(1236, cut)) == (0, b'before\nduring 21\nafter\n40\n', b'')
        early = probe(13)
        for count in (1, 2, 3):
            assert run(early, count) == expected[count]
        none = probe(0)
        assert run(none, 4) == expected[4]
        assert run(none, FROGLET_MEMORY_QUOTA='1048576') == expected[0]
        assert run(none, FROGLET_FAIL_ALLOC_AT='999999') == expected[0]
        refused = code.replace('@froglet_mem_alloc(', '@refuse(').replace(
            'declare ptr @refuse(i64)', 'define internal ptr @refuse(i64 %n) { ret ptr null }')
        assert run(probe(456, refused)) == expected[0]
        # Stop at the guard's destination, before any shift or recursion.
        guard = code.replace('tree.reserve:', 'tree.reserve:\n  call void @exit(i32 71)').replace(
            'tree.original:', 'tree.original:\n  call void @exit(i32 72)')
        for depth, status in [(-1, 72), (0, 71), (22, 71), (23, 72)]:
            altered, changed = re.subn(r'(call i64 @flcall_flet_fn_\d+\(ptr %mod, ptr %status, i64 )7,',
                                       rf'\g<1>{depth},', guard)
            assert changed == 1 and run(probe(0, altered))[0] == status, depth

    for key, values in [('FROGLET_FAIL_ALLOC_AT', (1, 4, 16, 32, 64, 128, 256, 512)),
                        ('FROGLET_MEMORY_QUOTA', (32, 256, 1024, 4096, 8192, 1048576)),
                        ('FROGLET_FAIL_ALLOC_ONE_IN', (2, 7, 17, 127, 997))]:
        failures = 0
        for v in values:
            settings = {key: str(v)}
            want = run(ref, **settings)
            assert run(opt, **settings) == want, (key, v, want)
            failures += b'FLET9030' in want[2]
        assert failures, key

    # A program entry has the tagged return ABI. Its private tree remains
    # alive across allocations made by a separate short-lived wrapper.
    entry = SOURCE.split('fun inspect')[0] + """
fun temporary(n: Int): Int { return weigh(produce(n)); }
fun runCase(): Int {
    Int n = cli.args().length + 4;
    Fork saved = produce(n);
    Int sum = 0;
    for (i in 0..n) { sum += temporary(i); }
    Int value = weigh(saved);
    print(sum, value);
    return 0;
}
"""
    control, _, _ = build('entry', entry, 'reference', entry='runCase')
    exe, code, _ = build('entry', entry, entry='runCase')
    assert 'tree.build:' in code and code.count('define internal fastcc i32 @fl_tree_make(') == 1
    assert run(control) == run(exe) == (0, b'340 379\n', b'')

    def reject(name, source, checked=False):
        old, _, _ = build(name, source, 'reference')
        exe, code, _ = build(name, source, checked=checked)
        assert 'tree.build:' not in code and run(exe) == run(old), name

    read = 'Int score = weigh(saved);'
    reject('noLoop', SOURCE.replace('for (i in 0..n) { total += i; }', 'total += n;'))
    reject('secondWrite', SOURCE.replace(read, 'saved = produce(n - 1); ' + read))
    reject('secondRead', SOURCE.replace(read, read + ' score += weigh(saved);'))
    reject('alias', SOURCE.replace(read, 'Fork copy = saved; Int score = weigh(copy);'))
    reject('capture', SOURCE.replace(read, 'fun(): Int f = fun(): Int => weigh(saved); Int score = f();'))
    reject('loopRead', SOURCE.replace(read, 'Int score = 0; for (j in 0..2) { Int value = weigh(saved); score += value; }'))
    reject('loopWrite', SOURCE.replace('Fork saved = produce(n);', 'for (j in 0..2) { Fork saved = produce(n);')
           .replace('return score + total;', 'print(score + total); }\n    return 0;'))
    reject('escape', SOURCE.replace('fun inspect', 'Fork? published = null;\nfun inspect')
           .replace(read, 'published = saved; ' + read))
    reject('observer', 'include std.memory as memory;\n' + SOURCE.replace(read, 'print(memory.collect()); ' + read))
    reject('handler', SOURCE + 'try { print(1); } catch (e: Error) { print(e.code); }')
    reject('checked', SOURCE, True)
    print('Retained trees: lifetime, errors, refusal, quotas, aliases and escapes passed.')


if __name__ == '__main__':
    main(*sys.argv[1:])
