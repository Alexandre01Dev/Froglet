# What the folders packages-* share, read by their run.sh inside registry.py: frog's own folder and the caches of every language's tool are in
# the test's folder, so that nothing of the user's is read or written, and nothing is downloaded.
machine() { # <name>: another machine: empty caches
    export CARGO_HOME="$dir/$1/cargo" PIP_CACHE_DIR="$dir/$1/pip" NUGET_PACKAGES="$dir/$1/nuget" USERPROFILE="$dir/$1/home" DOTNET_CLI_HOME="$dir/$1/dotnet"
}
machine here
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 PIP_CONFIG_FILE=/dev/null
# coursier is taken from the user's own frog, when it is there (`needs`: coursier).
export FROG_COURSIER="${FROG_COURSIER:-$HOME/.frog/maven/io/get-coursier/interface/1.0.31/interface-1.0.31.jar}"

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
said() { # what frog itself says, without what the language's tool says before it, which is in the words of its version
    hashes | grep -E '^(\$ |exit |error: |  |==|---)' | grep -v -E '^ {4}|^  (failed|invalid|unable|\.\.\. |body)'
}

# A registry that means harm, for one language: archives that are not those whose hash it gives, an archive that holds another package, a version that
# was withdrawn, no answer; then, for a project that is locked already, other archives under the same versions.
attack() { # <language> <package> [way...]
    local language=$1 package=$2 way; shift 2
    [ "$#" -gt 0 ] || set -- corrupt other yanked error
    for way in "$@"; do
        echo "== $way"
        at "$way"; machine "$way"; mkdir -p "$dir/$way-project"; cd "$dir/$way-project"
        say add "$language" "$package" | said
        [ -f frog.lock ] && echo "locked: $(grep -oE '"[a-z]+:[^" ]+ [0-9][^"]*"' frog.lock | tr '\n' ' ')" || echo "no project.pad, no frog.lock: $(ls -A | grep -v '^\.frog$')"
    done
    echo "== locked here, then installed on another machine from a registry that gives other archives"
    at good; machine here; mkdir -p "$dir/project"; cd "$dir/project"
    say add "$language" "$package" > /dev/null
    mkdir -p ../clone && cp project.pad frog.lock ../clone && cd ../clone && machine there
    at changed
    say install | said
    echo "== and from the honest one"
    at good
    say install | said
    say install --offline --frozen | said
}
