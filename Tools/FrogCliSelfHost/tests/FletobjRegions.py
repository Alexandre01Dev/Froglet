"""python3 -I FletobjRegions.py [fletobj [scratch directory]] — no frog or target linker required."""
from pathlib import Path
import os
import struct
import subprocess
import sys
import tempfile


def calls(obj):
    """Read the call targets left in .rela.text on both Linux targets, including on a Mac host."""
    headers, = struct.unpack_from('<Q', obj, 40)

    def section(index):
        start, size = struct.unpack_from('<QQ', obj, headers + 64 * index + 24)
        return obj[start:start + size]

    # writeElf: .rela.text, .symtab, .strtab. The fixtures have no data relocations.
    relocations, symbols, strings = map(section, (4, 7, 8))
    result = set()
    for _, info, _ in struct.iter_unpack('<QQq', relocations):
        offset, = struct.unpack_from('<I', symbols, 24 * (info >> 32))
        result.add(strings[offset:strings.index(b'\0', offset)].decode())
    return result


def wrapper(kind, note='', attributes='', between=''):
    value = kind != 'void'
    return f"""declare {kind} @delegate(ptr)
declare void @failed_path()
declare void @ok_path({'i64' if value else ''})
define {kind} @flcall_wrapper(ptr %mod, ptr noalias nonnull %status) {attributes}{{
entry:
  {'%v = ' if value else ''}call {kind} @delegate(ptr %status)
{between}  ret {kind}{' %v' if value else ''}{note}
}}
define void @caller(ptr %status, ptr %status.alt, ptr %loaded.alt, i1 %test.alt) {{
entry:
  {'%result = ' if value else ''}call {kind} @flcall_wrapper(ptr %status.alt, ptr %status)
  %loaded = load ptr, ptr %status, !tbaa !20
  %test = icmp ne ptr %loaded, null
  br i1 %test, label %failed, label %ok, !prof !0
failed:
  call void @failed_path()
  ret void
ok:
  call void @ok_path({'i64 %result' if value else ''})
  ret void
}}
!0 = !{{!"branch_weights", i32 1, i32 100}}
!2 = !{{}}
!20 = !{{!21, !21, i64 0}}
!21 = !{{!"status", !22}}
!22 = !{{!"root"}}
"""


def errors(emit, kind):
    both = {'delegate', 'failed_path', 'ok_path'}

    def check(ir, expected):
        actual = calls(emit(ir))
        assert actual == expected, (actual, expected, ir)

    # Old wrappers returned the delegated call directly. The new marker also
    # covers returns separated from the call by another instruction.
    check(wrapper(kind), both)
    check(wrapper(kind, ', !either !2'), both)
    check(wrapper(kind, ', !either !2', between='  %unused = add i64 1, 2\n'), both)
    check(wrapper(kind, ', !fails !2', 'cold noinline '), both | {'flcall_wrapper'})
    failed = wrapper(kind, ', !fails !2')
    check(failed, {'delegate', 'failed_path'})
    check(failed.replace(', !tbaa !20', ''), {'delegate', 'failed_path'})
    check(wrapper(kind).replace('@delegate(ptr %status)', '@delegate(ptr %mod)'), {'delegate', 'ok_path'})
    # The unmarked return after a failure has its own outcome.
    success = 'ret i64 7' if kind == 'i64' else 'ret void'
    mixed = failed.replace('entry:', '''entry:
  %absent = icmp eq ptr %mod, null
  br i1 %absent, label %error, label %success
error:''', 1)
    check(mixed.replace('!fails !2', f'!fails !2\nsuccess:\n  {success}'), both)

    # The caller is testing a different value. Each branch must remain reachable.
    for old, new in [
        ('load ptr, ptr %status', 'load ptr, ptr %status.alt'),
        ('icmp ne ptr %loaded,', 'icmp ne ptr %loaded.alt,'),
        ('br i1 %test,', 'br i1 %test.alt,'),
    ]:
        check(failed.replace(old, new), both)
    check(failed.replace('%loaded.alt', '%second').replace('ptr %loaded,', 'ptr %second,'), both)
    check(failed.replace('%test.alt', '%cond').replace('br i1 %test,', 'br i1 %cond,'), both)
    check(failed.replace('nonnull %status)', 'nonnull %other)').replace(
        '@delegate(ptr %status)', '@delegate(ptr %other)'), both)
    swapped = failed.replace('ptr %status.alt, ptr %status)', 'ptr %status, ptr %status.alt)')
    check(swapped, both)
    # Inside the inline helper the callee receives the outer %status, but the
    # load of the helper's own %status reads %other.
    nested = swapped.replace('define void @caller(', 'define internal void @helper(')
    nested = nested.replace('i1 %test.alt) {', 'i1 %test.alt) alwaysinline {')
    check(nested + """define void @caller(ptr %status, ptr %other) {
entry:
  call void @helper(ptr %other, ptr %status, ptr null, i1 false)
  ret void
}
""", both)
    for bad in [', !tbaa !', ', !tbaa !20extra', ', !unknown !2']:
        emit(failed.replace(', !tbaa !20', bad), refuse=True)
    emit(failed.replace('!prof !0', '!prof !'), refuse=True)
    emit(failed.replace('!fails !2', '!fails !'), refuse=True)


def allocation(spec):
    return f"""declare void @use(ptr)
define void @region() {{
entry:
  %a = alloca {spec}
  call void @use(ptr %a)
  ret void
}}
"""


def sizes(emit):
    expected = emit(allocation('[18 x i8]'))
    assert expected != emit(allocation('[9 x i8]'))
    assert expected == emit(allocation('[9 x i16]'))
    for align in (1, 2, 4, 8, 16):
        assert expected == emit(allocation(f'i16, i64 9, align {align}'))
    stride = """define ptr @next(ptr %p) {
entry:
  %next = getelementptr [3 x i16], ptr %p, i64 1
  ret ptr %next
}
"""
    assert emit(stride) == emit(stride.replace('[3 x i16]', '[6 x i8]'))
    for count in (0, -1, 2**30, 2**63, 2**64 + 1, 1 - 2**64, '9' * 100):
        emit(allocation(f'i16, i64 {count}'), refuse=True)
        emit(allocation(f'[{count} x i16]'), refuse=True)
    for align in (0, -1, 3, 12, 17, 32, 2**64 + 8, '8, align 16'):
        emit(allocation(f'i8, i64 3, align {align}'), refuse=True)
    for spec in ('void', 'i64, i64 %n', 'i64, i64 268435456', '[2147483632 x i8]', '[2 x [4 x i16]]'):
        emit(allocation(spec), refuse=True)
    # Each slot fits separately. Rounding them up and adding them must not wrap.
    emit(allocation('i8, i64 1073741823').replace('  ret void', '''  %b = alloca [1073741823 x i8]
  call void @use(ptr %b)
  ret void'''), refuse=True)


def widths(emit):
    def integer(instructions):
        return emit('define i64 @probe() {\nentry:\n  ' + instructions + '\n}\n')

    assert integer(f'ret i64 {2**64 - 1}') == integer('ret i64 -1')
    assert integer(f'ret i64 {2**63}') == integer(f'ret i64 {-2**63}')
    for bits in (8, 16, 32):
        half = 1 << (bits - 1)
        for value in (half - 1, -half, -1, 0):
            high = value + 3 * (1 << bits)
            actual = integer(f'%n = trunc i64 {high} to i{bits}\n  %v = sext i{bits} %n to i64\n  ret i64 %v')
            assert actual == integer(f'ret i64 {value}'), (bits, value)
    emit("""define i64 @link(ptr %base, i64 %index, i64 %value) {
entry:
  %p = getelementptr i16, ptr %base, i64 %index
  %n = trunc i64 %value to i16
  store i16 %n, ptr %p, align 2
  %prev = load i16, ptr %base, align 2
  %result = sext i16 %prev to i64
  ret i64 %result
}
""")


def run(tool, root, target):
    total = 0

    def emit(ir, refuse=False):
        nonlocal total
        total += 1
        source, obj = root / 'unit.ll', root / f'{target}-{total}.o'
        source.write_text(ir)
        result = subprocess.run([tool, '-target', target, source, obj], capture_output=True, text=True, timeout=10)
        assert result.returncode == (3 if refuse else 0), (target, result.returncode, result.stderr, ir)
        if refuse:
            assert 'refused' in result.stderr and not obj.exists(), ir
            return
        data = obj.read_bytes()
        assert data[:4] == b'\x7fELF' and data[18] == (62 if target == 'linux-x64' else 183)
        return data

    for kind in ('i64', 'void'):
        errors(emit, kind)
    sizes(emit)
    widths(emit)
    print(f'FletobjRegions.py: {target}: {total} units passed')


def main(tool=None, scratch=None):
    with tempfile.TemporaryDirectory(dir=scratch, prefix='fletobj-regions.') as folder:
        root = Path(folder)
        if not tool:
            tool = root / 'fletobj'
            source = Path(__file__).resolve().parents[2] / 'FletLlvm/runtime/fletobj.c'
            subprocess.run([os.environ.get('CC', 'cc'), '-std=c11', '-O2', '-pthread', source, '-o', tool], check=True)
        for target in ('linux-x64', 'linux-arm64'):
            run(tool, root, target)


if __name__ == '__main__':
    main(*sys.argv[1:])
