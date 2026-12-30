"""Build independent local packages from the compiler sources in this checkout."""
import re
import shutil
import sys
from pathlib import Path

here = Path(__file__).resolve().parent
repo = here.parents[1]
src = repo / 'Tools/FletSelfHost'
module = re.compile(r'^import ([A-Za-z0-9_.]+)\.\{', re.M)


def assemble(name, destination):
    destination.mkdir(parents=True, exist_ok=False)
    for filename in ['project.pad', name.split('.')[-1] + '.flet']:
        shutil.copyfile(here / name / filename, destination / filename)
    for license_name in ('LICENSE', 'LICENSE-MIT', 'LICENSE-APACHE', 'LICENSE-MPL'):
        if (repo / license_name).is_file():
            shutil.copyfile(repo / license_name, destination / license_name)
    queue = list(destination.glob('*.flet'))
    while queue:
        path = queue.pop()
        for part in module.findall(path.read_text()):
            rel = Path(*part.split('.')).with_suffix('.flet')
            target = destination / rel
            if target.is_file():
                continue
            target.parent.mkdir(exist_ok=True, parents=True)
            origin = repo / 'Tools/Ccmel/src' if part == 'Host.Numbers' else src
            shutil.copyfile(origin / rel, target)
            queue.append(target)
    print(name, len(list(destination.rglob('*.flet'))), 'modules')


if __name__ == '__main__':
    base = Path(sys.argv[1]).resolve()
    for package in ('lilyframe.moss', 'graphic.dew'):
        assemble(package, base / package)
