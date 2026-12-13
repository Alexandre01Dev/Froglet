"""Froglet libraries from Python (Docs/froglet/python.md).

A package written by ``frog build --python`` imports this runtime: the embedded FletVm runs the library's bytecode,
and every call crosses through ``froglet.embed``. Generated code is the only caller of ``froglet.embed``; programs
use the generated module, ``FrogletError`` and the ``module()`` handle (``reload``, ``watch``).
"""

from __future__ import annotations

__all__ = ["FrogletError", "FrogletModule", "ABI", "__version__"]

__version__ = "0.1.0"

#: The version of Tools/FletVm/Embed.flet's contract this runtime speaks (its ``abiVersion()``).
ABI = 1


class FrogletError(Exception):
    """A failure of Froglet code called from Python: a ``throw``, a runtime error such as an Int overflow
    (``FLET2003``), a ``Result.Err``, or a refusal of the engine (``FLETPY`` codes).

    >>> try:
    ...     scoring.disqualify("Bob")
    ... except FrogletError as error:
    ...     error.code
    'JUMP_FOUL'
    """

    def __init__(self, code: str, message: str) -> None:
        self.code = code or ""
        self.message = message
        super().__init__(f"{code}: {message}" if code else message)


class FrogletModule:
    """The engine that runs one Froglet library: what a generated package's ``module()`` answers."""

    @property
    def name(self) -> str:
        raise NotImplementedError

    @property
    def engine(self) -> str:
        raise NotImplementedError

    @property
    def generation(self) -> int:
        """How many times the code was replaced since the library was loaded."""
        raise NotImplementedError

    def reload(self, bytecode: str) -> None:
        """Replaces the library's code with the ``.fletbc`` at ``bytecode`` now; raises FrogletError and keeps the
        old code when the new one cannot be read or its top level fails."""
        raise NotImplementedError

    def watch(self, bytecode: str) -> None:
        """Reloads the library whenever the ``.fletbc`` at ``bytecode`` is written (a daemon thread)."""
        raise NotImplementedError

    def stop_watching(self) -> None:
        raise NotImplementedError

    def on_reload(self, listener) -> None:
        """Calls ``listener()`` after every reload."""
        raise NotImplementedError
