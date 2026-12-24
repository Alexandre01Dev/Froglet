"""Lets `import rewards` read rewards.loot."""
import re
import sys
from importlib.machinery import FileFinder, SourceFileLoader, SOURCE_SUFFIXES

RULE = re.compile(r"drop (\w+) at level (\d+) chance (\d+)%")


class Loader(SourceFileLoader):
    def get_code(self, name):
        path = self.get_filename(name)
        lines = self.get_data(path).decode().splitlines()
        source = []
        for number, line in enumerate(lines, 1):
            rule = RULE.fullmatch(line)
            if not rule:
                raise SyntaxError("not a reward", (path, number, 1, line))
            reward, level, chance = rule.groups()
            source.append(f"def {reward}(level, roll): return level >= {level} and 0 <= roll < 100 and roll < {chance}")
        return compile("\n".join(source), path, "exec")


hook = FileFinder.path_hook((Loader, [".loot"]), (SourceFileLoader, SOURCE_SUFFIXES))
sys.path_hooks.insert(0, hook)
sys.path_importer_cache.clear()
