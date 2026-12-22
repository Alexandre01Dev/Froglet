"""Uses another file, which uses another."""
import parts.lines


def report(name: str) -> str:
    return parts.lines.line(name)


def broken() -> str:
    import traceback
    try:
        parts.lines.fail()
    except ValueError:
        # Newer versions of Python underline the call.
        return "\n".join(line for line in traceback.format_exc().splitlines() if "^" not in line)
    return ""
