"""python3 Utf8Sizes.py <native frog> <scratch directory>"""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile


CLI = Path(__file__).resolve().parents[1] / "src/Cli"
DRIVER = '''
import Framing.{writeMessage};
fun compare(text: String) {
    if (text.utf8Length != toUtf8(text).length) { throw Error("Length", "mismatched byte counts"); }
}
fun test() {
    List<UInt8> zero = [0];
    String face = "🐸";
    for (s in ["", "A", "é", "→", face, face.substring(0, 1), face.substring(1),
            fromUtf8(zero), "a" + fromUtf8(zero) + "b"]) {
        compare(s);
        for (n in [71, 72, 73, 254, 255, 256, 65535, 65536, 65537]) {
            compare("x".repeat(n) + s);
        }
    }
    for (s in ["", "a", "Café", "→", face, "a\\r\\nb", "é" + face + "→"]) {
        writeMessage(s);
    }
    writeMessage("aé🐸".repeat(131072));
}
test();
'''


def main(frog, scratch):
    work = Path(tempfile.mkdtemp(dir=scratch, prefix='utf8-size.'))
    env = dict(os.environ, HOME=str(work), USERPROFILE=str(work))
    shutil.copyfile(CLI / 'Framing.flet', work / 'Framing.flet')
    (work / 'main.flet').write_text(DRIVER)
    exe = work / ('sizes.exe' if os.name == 'nt' else 'sizes')
    subprocess.run([frog,'build','--native','--release','main.flet','-o',exe],
                   env=env, cwd=work, check=True, timeout=120)
    out = subprocess.check_output([exe], cwd=work, env=env, timeout=60)
    expected = bytearray()
    for text in ['', 'a', 'Café', '→', '🐸', 'a\r\nb', 'é🐸→', 'aé🐸'*131072]:
        data = text.encode('utf-8')
        expected.extend(f'Content-Length: {len(data)}\r\n\r\n'.encode('ascii'))
        expected.extend(data)
    assert out == expected, (len(out), len(expected), out[:200])
    print('ok   90 UTF-8 counts and 8 consecutive byte-exact message frames')


if __name__ == '__main__':
    main(*(Path(x).resolve() for x in sys.argv[1:]))
