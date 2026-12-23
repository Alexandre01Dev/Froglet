# A library that is there and holds no class: frog doc says so, and what to look for.
source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
mkdir app && cd app
say add java org.example:tiny-words | grep -E '^(\$|Added|error|exit)'
say doc java:org.example:tiny-words
