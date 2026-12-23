import typing as t
from ast import Set
from collections import abc
from typing import List as Several
from xml.dom.minidom import Text


def node(data: str) -> Text:
    made = Text()
    made.data = data
    return made


def data(node: Text) -> str:
    return node.data


def empty() -> Set:
    return Set(elts=[])


def listed(values: Several[int]) -> t.List[t.Text]:
    both: abc.Iterable[int] = values
    return [str(value) for value in both]
