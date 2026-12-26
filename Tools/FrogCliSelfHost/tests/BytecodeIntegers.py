"""python3 BytecodeIntegers.py <native frog> <scratch directory>"""
import os
from pathlib import Path
import random
import shutil
import subprocess
import sys
import tempfile


HERE = Path(__file__).resolve().parents[2]
READERS = {'FletLlvm': 'FLETLLVM6001', 'FletJvm': 'FLETJVM6001', 'FletVm': 'FLET6001'}
DRIVER = '''
include std.fs as fs;
fun probe(bytes: List<UInt8>, start: Int, end: Int, signed: Bool) {
    ByteSource reader = ByteSource(bytes, start, end);
    try {
        Int result = if (signed) reader.readLong() else reader.readIndex();
        print(reader.position, result);
    } catch (e: Error) {
        print(reader.position, e.code, e.message);
    }
}
List<UInt8> data = fs.readBytes("cases.bin");
Int pos = 0;
while (pos < data.length) {
    Int end = pos + 1 + data[pos];
    probe(data, pos + 1, end, false);
    probe(data, pos + 1, end, true);
    pos = end;
}
'''


def encode(value):
    out = bytearray()
    while value >= 128:
        out.append(128 | (value & 127))
        value >>= 7
    out.append(value)
    return bytes(out)


def cases():
    rng = random.Random(177)
    for i in range(256):
        yield bytes([i])
    for shift in range(65):
        for delta in (-1, 0, 1):
            number = (1 << shift) + delta
            if number < 1 << 64:
                yield encode(number)
    for i in range(2048):
        yield encode(rng.getrandbits(i % 65)) + b'\x64'
    for length in range(11):
        prefix = b'\x80' * length
        yield prefix
        for last in (0, 1, 128, 255):
            yield prefix + bytes([last])
    yield b'\xff' * 9 + b'\x01'


def expected(raw, start, signed, code):
    strict = code == 'FLET6001'
    value = 0
    for j in range(10):
        if j == len(raw):
            return f'{start+j} {code} the file ends in the middle of a value. (at byte {start+j})'
        b = raw[j]
        if j == 9 and strict and b > 1:
            break
        value |= (b & 127) << (j * 7)
        if b >= 128:
            continue
        end = start+j+1
        if strict and j and not b:
            return f'{end} {code} an integer with a needless trailing byte. (at byte {start})'
        if signed:
            return f'{end} {(value >> 1) ^ -(value & 1)}'
        if strict and value > 2147483647:
            return f'{end} {code} {value} is too large for an index. (at byte {start})'
        if j >= 5:
            return f'{end} {code} an index too large. (at byte {start})'
        return f'{end} {value}'
    return f'{start+10} {code} an integer longer than 64 bits. (at byte {start})'


def prepare(tools, name, folder, driver):
    source = tools / name / 'Bytecode'
    if name == 'FletVm':
        source /= 'Serialization'
        (folder / 'Host').mkdir()
        for lib in ['Floats.flet', 'Text.flet']:
            shutil.copyfile(tools / name / 'Host' / lib, folder / 'Host' / lib)
    (folder / 'Reader.flet').write_bytes((source / 'ByteSource.flet').read_bytes())
    (folder / 'main.flet').write_text('import Reader.{ByteSource};\n' + driver)


def main(frog, scratch):
    work = Path(tempfile.mkdtemp(dir=scratch, prefix='bytecode-integers.'))
    env = dict(os.environ, HOME=str(work), USERPROFILE=str(work))
    for name, code in READERS.items():
        folder = work / name
        folder.mkdir()
        prepare(HERE, name, folder, DRIVER)
        data = bytearray()
        lines = []
        for raw in cases():
            data.append(len(raw))
            for signed in (False, True):
                lines.append(expected(raw, len(data), signed, code))
            data.extend(raw)
        (folder / 'cases.bin').write_bytes(data)
        exe = folder / ('probe.exe' if os.name == 'nt' else 'probe')
        subprocess.run([frog,'build','--native','--release','main.flet','-o',exe],
                       env=env, cwd=folder, check=True, timeout=120)
        result = subprocess.check_output([exe], cwd=folder, env=env, text=True, timeout=60).splitlines()
        assert len(result)==len(lines), (name, len(result), len(lines))
        for i, (actual, wanted) in enumerate(zip(result, lines)):
            assert actual == wanted, (name, i, actual, wanted)
        print(f'ok   {name}: {len(lines)} values, offsets and diagnostics')


if __name__ == '__main__':
    main(*(Path(x).resolve() for x in sys.argv[1:]))
