"""Runs the calls of a test with the native frog, one process a call.

python3 native_calls.py <frog> <calls file> [<standard input of the call named mcp>]

A line of the file is a call: <name>|"argument", "argument"... (texts as JSON writes them). For each: a line `=== <name>`, what
the call says on its two outputs, and a line `exit <code>`. The folder and the variables are the caller's. (Until 1 January 2027
the frog of the tree ran inside the C# frog for these tests, which took minutes; they now try the frog that is shipped.)"""
import json
import subprocess
import sys


def main():
    frog, calls = sys.argv[1:3]
    given = open(sys.argv[3], 'rb').read() if len(sys.argv) > 3 else b''
    out = sys.stdout.buffer
    for line in open(calls, encoding='utf-8'):
        name, _, arguments = line.rstrip('\n').partition('|')
        if not name:
            continue
        out.write(f'=== {name}\n'.encode())
        out.flush()
        try:
            done = subprocess.run([frog, *json.loads(f'[{arguments}]')], input=given if name == 'mcp' else b'',
                                  stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=300)
            said, code = done.stdout, done.returncode
        except subprocess.TimeoutExpired as late:
            said, code = late.stdout or b'', 'none: stopped after 300 s'
        out.write(said + (b'' if said.endswith(b'\n') or not said else b'\n') + f'exit {code}\n'.encode())
    out.flush()


main()
