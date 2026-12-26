# Sourced by the scripts of this folder that compare two builds of one program.
# same_program <a> <b>: one program. A Mac's linker writes the objects' paths and dates in it, and an identifier made of
# them (16 bytes): there they are taken out, and nothing else may differ.
same_program() {
    cmp -s "$1" "$2" && return 0
    [ "$(uname)" = Darwin ] && [ -f "$1" ] && [ -f "$2" ] || return 1
    # Removing a signature first can leave padding at the end of __LINKEDIT.
    # Apple's strip then refuses the file, depending on the length of the build path.
    # Strip the copies first, and ignore only LC_UUID's payload, never 16 arbitrary bytes.
    python3 - "$1" "$2" <<'PY'
import pathlib, shutil, struct, subprocess, sys, tempfile

def normalized(original, copy):
    shutil.copyfile(original, copy)
    subprocess.run(["strip", "-S", copy], check=True)
    subprocess.run(["codesign", "--remove-signature", copy], check=True)
    image = bytearray(copy.read_bytes())
    magic, _, _, _, count, size, _, _ = struct.unpack_from("<8I", image)
    if magic != 0xfeedfacf or 32 + size > len(image):
        sys.exit("Expected a 64-bit Mach-O executable")
    offset = 32
    for _ in range(count):
        command, length = struct.unpack_from("<II", image, offset)
        if length < 8 or offset + length > 32 + size:
            sys.exit("Invalid Mach-O load command")
        if command == 0x1b and length == 24:
            image[offset + 8:offset + 24] = bytes(16)
        offset += length
    if offset != 32 + size:
        sys.exit("Invalid Mach-O load command size")
    return image

with tempfile.TemporaryDirectory() as folder:
    root = pathlib.Path(folder)
    sys.exit(normalized(sys.argv[1], root / "one") != normalized(sys.argv[2], root / "two"))
PY
}
