"""Code without annotations, and objects Froglet does not know."""
import datetime
from collections import Counter


def day(year, month, day):
    return datetime.date(year, month, day)


def count(words):
    return Counter(words)
