"""A file in a folder that is no package, named by its path."""
import part


def twice(text: str) -> str:
    return part.joined(text, text)
