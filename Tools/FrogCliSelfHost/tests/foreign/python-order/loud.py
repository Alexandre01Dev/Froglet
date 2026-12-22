import sys


def say(k: int) -> None:
    print("python", k)
    print("no end of line,", end=" ")
    print("an error", k, file=sys.stderr)
    sys.stdout.buffer.write(b"bytes\n")
