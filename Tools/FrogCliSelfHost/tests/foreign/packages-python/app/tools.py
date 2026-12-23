"""What this program needs of the package."""
import tiny_words


def greet(name: str, times: int) -> str:
    """A loud greeting."""
    return tiny_words.shout(" ".join(["hello " + name] * tiny_words.twice(times)))
