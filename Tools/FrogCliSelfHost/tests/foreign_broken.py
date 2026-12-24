# Broken files of other languages for ForeignBroken.sh: real ones with characters lost, doubled or thrown in, as in an editor.
#   foreign_broken.py <seed> <folder> <how many> <file>...: writes them, and their names in <folder>/names
import os
import random
import sys

random.seed(int(sys.argv[1]))
out = sys.argv[2]
os.makedirs(out, exist_ok=True)
BITS = ['(', ')', '{', '}', '[', ']', '<', '>', '"', "'", '/*', '*/', '//', '#if 1\n', '#endif\n', '#define A A(A)\n', '#define f(x) f(f(x))\n f(1)',
        '#include "x.h"\n', '#include <\0>\n', '\\\n', '\\', ';', ',', '*', '&', '::', '->', '=', '!', '#[cfg(', 'r#"', "b'", '\0', 'é', '\U0001f438',
        'struct ', 'enum ', 'typedef ', 'impl ', 'fn ', 'pub ', 'where ', 'dyn ', '= 1 << 1 << ', '0x', '1e', '...', '__attribute__((', 'const ',
        'def ', 'class ', 'lambda ', '"""', ':', '    ', '\t', '@', 'async ', 'import ', 'public ', 'static ', 'record ', '<T extends ', '=> ', '?', '#region\n', '$"{']
names = []
for number in range(int(sys.argv[3])):
    path = random.choice(sys.argv[4:])
    with open(path, encoding='utf-8', errors='replace', newline='') as file:
        text = file.read()
    if len(text) > 60000:
        start = random.randrange(len(text) - 50000)
        text = text[start:start + 50000]
    for _ in range(random.choice([1, 1, 2, 5, 30])):
        at, chance = random.randrange(len(text) + 1), random.random()
        if chance < .35:
            text = text[:at] + random.choice(BITS) + text[at:]
        elif chance < .6:
            text = text[:at] + text[at + random.randrange(1, 40):]
        elif chance < .7:
            text = text[:at]
        elif chance < .85:
            start = random.randrange(len(text) + 1)
            text = text[:at] + text[start:start + random.randrange(1, 200)] + text[at:]
        else:
            text = text[:at] + random.choice(BITS) * random.choice([3, 50, 2000]) + text[at:]
    # Each in its folder: frog looks beside a header for the files that define what it declares.
    os.makedirs(f'{out}/{number}', exist_ok=True)
    name = f'{out}/{number}/{os.path.basename(path)}'
    with open(name, 'w', encoding='utf-8', errors='replace', newline='') as file:
        file.write(text or ' ')
    names.append(name)
with open(out + '/names', 'w') as file:
    file.write('\n'.join(names))
