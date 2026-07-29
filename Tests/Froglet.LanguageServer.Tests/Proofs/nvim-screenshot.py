#!/usr/bin/env python3
"""Capture what Neovim actually draws, as a PNG.

There is no display in this environment, so `screencapture` cannot work. This does the next
most faithful thing and nothing less: it runs the **real** Neovim in a pseudo-terminal, reads
the bytes Neovim writes, replays them through a terminal emulator, and paints the resulting
cell grid — text, foreground colour, background colour, bold — into an image.

What you see is therefore Neovim's own output, not a mock-up of it. Colours come from the
escape sequences Neovim emitted; the diagnostics, the completion menu and the highlighting come
from the language server over LSP.

Usage:
    nvim-screenshot.py <output.png> <nvim-args...> --keys <keystrokes> [--wait <seconds>]

Keystrokes are separated by `~~`, and these tokens expand to control characters:
`<CR>`, `<Esc>`, `<C-x>`, `<C-o>`, `<C-n>`, `<C-p>`, `<C-space>`, `<Tab>`, `<C-l>`.
`<Wait>` sends nothing and pauses three seconds.

End a sequence with `<C-l>` when the thing you want to photograph appears *after* a server
round trip. A hover float or a completion menu is created the moment the reply lands, but with
no further input Neovim has no reason to repaint the terminal, so the float exists and the
screen does not show it. `<C-l>` is the redraw that makes it visible — verified by dumping the
floating window's contents while the screen was still blank.
"""

import os
import pty
import select
import signal
import sys
import time

import pyte
from PIL import Image, ImageDraw, ImageFont

COLUMNS, ROWS = 100, 30
CELL_W, CELL_H = 9, 19
PADDING = 14

# A dark palette close to a default terminal theme, so the render reads like a real session.
PALETTE = {
    "black": (40, 42, 54), "red": (255, 85, 85), "green": (80, 250, 123),
    "brown": (241, 250, 140), "blue": (98, 114, 164), "magenta": (255, 121, 198),
    "cyan": (139, 233, 253), "white": (248, 248, 242),
}
DEFAULT_FG = (248, 248, 242)
DEFAULT_BG = (30, 31, 41)


def to_rgb(value, fallback):
    if value in ("default", None):
        return fallback
    if value in PALETTE:
        return PALETTE[value]
    try:
        return tuple(int(value[i:i + 2], 16) for i in (0, 2, 4))
    except (ValueError, TypeError):
        return fallback


def load_font(bold=False):
    candidates = [
        "/System/Library/Fonts/Menlo.ttc",
        "/System/Library/Fonts/Monaco.ttf",
        "/System/Library/Fonts/SFNSMono.ttf",
        "/Library/Fonts/Arial Unicode.ttf",
    ]
    for path in candidates:
        if os.path.exists(path):
            try:
                return ImageFont.truetype(path, 15, index=1 if (bold and path.endswith(".ttc")) else 0)
            except OSError:
                continue
    return ImageFont.load_default()


def run(nvim_args, keys, wait_seconds):
    """Runs Neovim in a pty and returns the emulated screen."""
    screen = pyte.Screen(COLUMNS, ROWS)
    stream = pyte.ByteStream(screen)

    pid, fd = pty.fork()
    if pid == 0:
        os.environ["TERM"] = "xterm-256color"
        os.environ["COLORTERM"] = "truecolor"
        os.environ["LINES"] = str(ROWS)
        os.environ["COLUMNS"] = str(COLUMNS)
        os.execvp("nvim", ["nvim"] + nvim_args)
        os._exit(1)

    import fcntl
    import struct
    import termios
    fcntl.ioctl(fd, termios.TIOCSWINSZ, struct.pack("HHHH", ROWS, COLUMNS, 0, 0))

    deadline = time.time() + wait_seconds
    sent = False

    try:
        while time.time() < deadline:
            ready, _, _ = select.select([fd], [], [], 0.2)
            if ready:
                try:
                    data = os.read(fd, 65536)
                except OSError:
                    break
                if not data:
                    break
                stream.feed(data)

            # Keys go in once the server has had time to attach and publish.
            if not sent and time.time() > deadline - wait_seconds + max(3.0, wait_seconds * 0.55):
                for chunk in keys:
                    # `<Wait>` sends nothing and simply lets the server answer. It matters
                    # before a flush key: Ctrl-L repaints whatever exists *at that instant*, so
                    # firing it too early photographs the screen before the reply landed.
                    if chunk == "<Wait>":
                        settle = time.time() + 3.0
                        while time.time() < settle:
                            if select.select([fd], [], [], 0.2)[0]:
                                try:
                                    pending = os.read(fd, 65536)
                                except OSError:
                                    break
                                if not pending:
                                    break
                                stream.feed(pending)
                        continue

                    os.write(fd, chunk.encode())
                    # Long enough for Neovim to act on the key and for a round trip to the
                    # server: a completion menu or a hover float only exists after one.
                    time.sleep(1.2)
                    while select.select([fd], [], [], 0.4)[0]:
                        try:
                            more = os.read(fd, 65536)
                        except OSError:
                            break
                        if not more:
                            break
                        stream.feed(more)
                sent = True
    finally:
        try:
            os.kill(pid, signal.SIGKILL)
            os.waitpid(pid, 0)
        except (ProcessLookupError, ChildProcessError):
            pass
        os.close(fd)

    return screen


def paint(screen, path):
    width = COLUMNS * CELL_W + PADDING * 2
    height = ROWS * CELL_H + PADDING * 2
    image = Image.new("RGB", (width, height), DEFAULT_BG)
    draw = ImageDraw.Draw(image)
    regular, bold = load_font(False), load_font(True)

    for row in range(ROWS):
        for column in range(COLUMNS):
            cell = screen.buffer[row][column]
            x = PADDING + column * CELL_W
            y = PADDING + row * CELL_H

            fg = to_rgb(cell.fg, DEFAULT_FG)
            bg = to_rgb(cell.bg, DEFAULT_BG)
            if cell.reverse:
                fg, bg = bg, fg

            if bg != DEFAULT_BG:
                draw.rectangle([x, y, x + CELL_W, y + CELL_H], fill=bg)

            if cell.data and cell.data != " ":
                draw.text((x, y + 1), cell.data, font=bold if cell.bold else regular, fill=fg)

    image.save(path)
    return width, height


# Separated by `~~` rather than by NUL: a NUL cannot survive shell command substitution, which
# silently swallowed every keystroke the first time this was used.
KEY_TOKENS = {
    "<CR>": "\r",
    "<Esc>": "\x1b",
    "<Tab>": "\t",
    "<C-x>": "\x18",
    "<C-o>": "\x0f",
    "<C-n>": "\x0e",
    "<C-p>": "\x10",
    "<C-space>": "\x00",
    "<C-l>": "\x0c",
}


def expand(chunk):
    for token, replacement in KEY_TOKENS.items():
        chunk = chunk.replace(token, replacement)
    return chunk


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return 2

    output = sys.argv[1]
    rest = sys.argv[2:]

    keys, wait_seconds = [], 22.0
    if "--keys" in rest:
        index = rest.index("--keys")
        keys = [expand(chunk) for chunk in rest[index + 1].split("~~")]
        rest = rest[:index] + rest[index + 2:]
    if "--wait" in rest:
        index = rest.index("--wait")
        wait_seconds = float(rest[index + 1])
        rest = rest[:index] + rest[index + 2:]

    screen = run(rest, keys, wait_seconds)
    width, height = paint(screen, output)
    print(f"{output} — {width}x{height}")

    # The text is printed too: a screenshot nobody can grep is hard to review.
    for line in screen.display:
        if line.strip():
            print("  |" + line.rstrip())

    return 0


if __name__ == "__main__":
    sys.exit(main())
