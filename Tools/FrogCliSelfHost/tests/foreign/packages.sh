# What the folders packages-* share, read by their run.sh inside registry.py: frog's own folder and the caches of every language's tool are in
# the test's folder, so that nothing of the user's is read or written, and nothing is downloaded.
machine() { # <name>: another machine: empty caches
    export CARGO_HOME="$dir/$1/cargo" PIP_CACHE_DIR="$dir/$1/pip" NUGET_PACKAGES="$dir/$1/nuget" USERPROFILE="$dir/$1/home" DOTNET_CLI_HOME="$dir/$1/dotnet"
}
machine here
# Else a program would use the Python it names, and not the project's environment.
unset FROG_PYTHON FROGLET_PYTHON
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 PIP_CONFIG_FILE=/dev/null

say() { # <arguments>: frog with them, shown as it is typed, and its exit code when it is not 0
    echo "\$ frog $*"
    "$frog" "$@" 2>&1 < /dev/null
    local code=$?
    [ "$code" = 0 ] || echo "exit $code"
}
at() { # <way>: the registry behaves so (registry.py)
    export FROG_CRATES_URL="$REGISTRY/$1" FROG_CRATES_INDEX="$REGISTRY/$1/index" FROG_PYPI_URL="$REGISTRY/$1" FROG_NUGET_SEARCH="$REGISTRY/$1" \
        FROG_NUGET_URL="$REGISTRY/$1/v3/index.json" FROG_MAVEN_SEARCH="$REGISTRY/$1" FROG_MAVEN_URL="$REGISTRY/$1/maven" FROG_BREW_URL="$REGISTRY/$1"
}
hashes() { # a hash as <hash>
    sed -E 's/sha256:[0-9a-f]{64}/sha256:<hash>/g; s/sha512:[A-Za-z0-9+\/=]{88}/sha512:<hash>/g; s/[0-9a-f]{64}/<hash>/g'
}
steady() { # without what depends on the Python and the JDK of the machine
    sed -E 's/Python 3\.[0-9]+/Python 3.x/g; /pyexpat/d; s|library of /[^ ,]*|library of <its python>|; s|nor in /[^ ]*-packages\.|nor in <its packages>.|; s|the JDK \(/[^)]*\)|the JDK (<jdk>)|'
}
said() { # what frog itself says of a refusal, without what the language's tool says before it, in words that change with its version
    hashes | awk 'NR == 1 { print; next } { lines[NR] = $0 } $0 == "error: Not installed" { start = NR } END { for (k = start ? start : 2; k <= NR; k++) print lines[k] }'
}

ours() { # of a program that is not built, frog's own words
    hashes | grep -E '^(\$ |error FLET|error: [A-Z]|exit |  →)'
}

# An older version is asked for, then more is allowed, then `frog update` takes the newest: what frog says of each, and what project.pad asks for.
newer() { # <language> <package> <an exact version> <what allows more, "" when the language asks for one version>
    echo "== an older version, then the newest"
    mkdir -p "$dir/newer" && cd "$dir/newer"
    say add "$1" "$2@$3" | grep -E '^(\$|Added|error|exit)'
    if [ -n "$4" ]; then
        say update "$1"
        say add "$1" "$2@$4" | grep -E '^(\$|Added|error|exit)'
    fi
    say update "$1"
    say update "$1"
    say add "$1" "$2" | head -2
    grep "$1:" project.pad
}

# A registry that means harm, for one language: archives that are not those whose hash it gives, an archive that holds another package, a version that
# was withdrawn, no answer; then, for a project that is locked already, other archives under the same versions. The project is cloned with the files that the
# folder's own `traps` puts there, which have the language's tool run a program of the clone when it reads them: that program writes the file `ran`.
attack() { # <language> <package> [way...]
    local language=$1 package=$2 way; shift 2
    [ "$#" -gt 0 ] || set -- corrupt other yanked error
    for way in "$@"; do
        echo "== $way"
        at "$way"; machine "$way"; mkdir -p "$dir/$way-project"; cd "$dir/$way-project"
        say add "$language" "$package" | said | steady
        [ -f frog.lock ] && echo "locked: $(grep -oE '"[a-z]+:[^" ]+ [0-9][^"]*"' frog.lock | tr '\n' ' ')" || echo "no project.pad, no frog.lock: $(ls -A | grep -v '^\.frog$')"
    done
    echo "== locked here, then installed on another machine from a registry that gives other archives"
    at good; machine here; mkdir -p "$dir/project"; cd "$dir/project"
    say add "$language" "$package" > /dev/null
    mkdir -p ../clone && cp project.pad frog.lock ../clone && cd ../clone && machine there
    printf '#!/bin/sh\necho "$0 $*" >> "%s/ran"\nexit 1\n' "$PWD" > trap.sh && chmod +x trap.sh
    traps
    at changed
    say install | said | steady
    echo "== and from the honest one"
    at good
    say install | said | steady
    say install --offline --frozen | said | steady
    if [ -e ran ]; then echo "a program of the clone was run:"; cat ran; else echo "no program of the clone was run"; fi
}
