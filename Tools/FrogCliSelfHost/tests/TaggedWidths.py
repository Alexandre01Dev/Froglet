"""TaggedWidths.py <native frog> <scratch directory> [reference frog]"""
from pathlib import Path
import os
import re
import subprocess
import sys
import tempfile


def fixture():
    limits = {}
    values = {0, 1, -1, 2**63 - 1, -2**63 + 1}
    for bits in (8, 16, 32):
        half = 1 << (bits - 1)
        limits[f'Int{bits}'] = (-half, half - 1)
        limits[f'UInt{bits}'] = (0, half * 2 - 1)
        for n in (-half, half - 1, half * 2 - 1):
            values.update([n - 1, n, n + 1])
    values = sorted(values) + ['true', 'false', '1.0', '"2"', '"🐸"']
    code = ['fun widths(x: Any) {']
    for name in limits:
        code.append(f'    try {{ {name} item = x; print(item); }} catch (e: Error) {{ print(e.code); }}')
    code.extend(['}', 'List<Any> items = [' + ', '.join(map(str, values)) + '];',
                 'for (item in items) { widths(item); }'])
    expected = [str(x) if type(x) is int and low <= x <= high else 'FLET2005'
                for x in values for low, high in limits.values()]
    return '\n'.join(code) + '\n', expected


def main(frog, scratch, reference=None):
    source, expected = fixture()
    root = Path(tempfile.mkdtemp(dir=scratch, prefix='tagged-widths.'))
    for name, compiler, checks, chunks in [('reference', reference, 0, 128),
                                            ('merged', frog, 0, 128), ('split', frog, 0, 1),
                                            ('checked', frog, 1, 128)]:
        if compiler is None:
            continue
        folder = root / name
        folder.mkdir()
        (folder / 'widths.flet').write_text(source)
        env = dict(os.environ, HOME=str(folder), USERPROFILE=str(folder), FROG_CHECK_KINDS=str(checks))
        exe = folder / ('probe.exe' if os.name == 'nt' else 'probe')
        subprocess.run([compiler, 'build', '--native', '--release', '--chunks', str(chunks),
                        '--keep-ir', 'widths.flet', '-o', exe], cwd=folder, env=env, check=True, timeout=120)
        result = subprocess.check_output([exe], cwd=folder, env=env, text=True, timeout=20).splitlines()
        assert result == expected, (name, len(result), [(i, a, b) for i, (a, b) in
                                    enumerate(zip(result, expected)) if a != b][:10])
        if name == 'merged':
            ir = '\n'.join(f.read_text() for f in folder.rglob('module.ll'))
            for width in [256, 65536, 4294967296]:
                assert len(re.findall(rf'icmp ult i64 [^,]+, {width}\b', ir)) >= 2, width
            assert 'call void @fletllvm_check_type(' in ir
        print(f'ok   {name}: {len(result)} tagged integer conversions')


if __name__ == '__main__':
    main(*(Path(x).absolute() for x in sys.argv[1:]))
