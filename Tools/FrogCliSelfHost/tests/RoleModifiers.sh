#!/usr/bin/env bash
# RoleModifiers.sh <frog> <scratch directory>
set -euo pipefail
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
work=$(mktemp -d "$2/role-words.XXXXXX")
cd "$work"
refused() {
    if "$frog" check --no-fix --role page main.flet >problem 2>&1 || ! grep -Fq "$1" problem; then
        cat problem >&2
        echo "Expected refusal containing $1" >&2
        exit 1
    fi
}
mkdir words
cat > words/froglet-package.json <<'JSON'
{
  "schemaVersion": 1, "id": "words", "version": "0.1.0", "froglet": {"minimumVersion":"0.1"},
  "features": [{"name": "words.job", "permissions": ["declarative"], "syntaxes": [{
    "id": "privatejob", "category": "modifier", "contexts": ["topLevel"],
    "pattern": [{"kind": "keyword", "text": "background"}],
    "lowering": {"role":"worker"}
  }]}]
}
JSON
cat > project.pad <<'PAD'
project {
    include std
    extensions = ["words"]
    features { words.job = [] }
    role page
    role worker
}
PAD
cat > main.flet <<'FLET'
use words.job;
background class Work { fun x(): String { return "worker" } }
export background fun label(): String { return Work().x() }
@role(page)
export fun label(): String { return "page" }
var background = 3;
print(label(), background)
FLET
for target in page worker; do
    "$frog" run --role "$target" main.flet >actual
    grep -Fx "$target 3" actual
done
echo 'background fun privateJob() {}' >main.flet
refused FLET1709
echo 'use words.job;
fun example() { background fun privateJob() {} }' >main.flet
refused FLET4126
echo 'use words.job;
background fun privateJob() {}
privateJob()' > main.flet
refused "privateJob"
sed 's/role worker/role job/' project.pad >tmp && mv tmp project.pad
echo 'use words.job;
background fun privateJob() {}' >main.flet
refused FLET4101
sed 's/\["words"\]/["package:words"]/' project.pad >tmp && mv tmp project.pad
refused FLET1706
echo "ok   project-defined role modifier, export, inactive feature, scope, missing role and direct dependency"
