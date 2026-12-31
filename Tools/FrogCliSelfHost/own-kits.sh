#!/usr/bin/env bash
# own-kits.sh <frog-extension.json>: writes src/Cli/EmbedKitsOwn.flet, the list of LilyFrame's kits this frog knows, from the manifest that
# LilyFrame's bindings/kits/build.sh writes beside the archives. The list alone: a few KB, no library.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"; manifest="${1:?the frog-extension.json of the kits}"
python3 -I - "$manifest" "$here/src/Cli/EmbedKitsOwn.flet" <<'P'
import json, sys
kits = json.load(open(sys.argv[1], encoding="utf-8"))
quoted = lambda s: '"' + s.replace("\\", "\\\\").replace('"', '\\"').replace("$", "\\$") + '"'
head = json.dumps({k: v for k, v in kits.items() if k != "kits"}, ensure_ascii=False)
rows = [json.dumps(kit, ensure_ascii=False) + ("," if n + 1 < len(kits["kits"]) else "") for n, kit in enumerate(kits["kits"])]
lines = [head[:-1] + ', "kits": [', *rows, "]}"]
with open(sys.argv[2], "w", encoding="utf-8", newline="\n") as out:
    out.write("// Written by own-kits.sh from the manifest of LilyFrame's kits (its bindings/kits/build.sh): do not edit.\n")
    out.write("/// The frog-extension.json of LilyFrame's kits, as JSON.\nexport fun ownKits(): String {\n    List<String> lines = [\n")
    out.write(",\n".join("        " + quoted(line) for line in lines) + "\n    ];\n    return lines.join(\"\\n\");\n}\n")
P
