"""A package whose names come from its files."""
from . import colors
from ._core import Petal, bloom as open_up
from .colors import *

__all__ = ["Petal", "open_up", "RED", "mix"]
