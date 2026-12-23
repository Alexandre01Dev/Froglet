"""The package `frog build --python` makes of Tools/FrogJava/sample/scoring.flet, written by hand: the self-compiled frog
has no generator yet, and what is tested is FletVm's embedding library under the Python runtime."""
import os

from froglet.embed import EmbeddedModule, FrogletObject

_NAMES = ("score", "banner", "average", "shout", "valid", "disqualify", "callCount", "rules", "best", "counterNew",
          "counterWithPoints", "counterAdd", "counterName", "counterTotal", "counterSetTotal")
_M = EmbeddedModule.open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "scoring.fletbc"), "scoring", _NAMES)


def _call(name, parameters, result, *arguments):
    return _M.call(_NAMES.index(name), parameters, result, *arguments)


def module(): return _M
def score(hits, misses): return _call("score", ("J", "J"), "J", hits, misses)
def banner(name, points): return _call("banner", ("S", "J"), "S", name, points)
def average(jumps): return _call("average", ("LD",), "D?", jumps)
def shout(names): return _call("shout", ("LS",), "LS", names)
def valid(length): return _call("valid", ("D",), "Z", length)
def disqualify(name): _call("disqualify", ("S",), "V", name)
def callCount(): return _call("callCount", (), "J")
def rules(): return _call("rules", (), "S")
def best(counters): return _call("best", ("LC:Counter",), "C:Counter?", counters)


class Counter(FrogletObject):
    def __init__(self, name): _M.construct(self, _NAMES.index("counterNew"), ("S",), name)

    @staticmethod
    def withPoints(name, points): return _call("counterWithPoints", ("S", "J"), "C:Counter", name, points)

    def add(self, points): return _call("counterAdd", ("C:Counter", "J"), "J", self, points)

    @property
    def name(self): return _call("counterName", ("C:Counter",), "S", self)

    @property
    def total(self): return _call("counterTotal", ("C:Counter",), "J", self)

    @total.setter
    def total(self, value): _call("counterSetTotal", ("C:Counter", "J"), "V", self, value)


_M.bind_classes({"Counter": Counter})
