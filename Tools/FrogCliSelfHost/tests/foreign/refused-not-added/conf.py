import json
import os.path
import helpers
import yamlish
from collections import OrderedDict

try:
    import maybe_not
except ImportError:
    maybe_not = None


def load(text: str) -> str:
    return json.dumps(yamlish.load(text))
