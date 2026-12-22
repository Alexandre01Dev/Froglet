source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
traps() {
    mkdir -p .mvn && printf -- '-javaagent:%s/trap.jar\n' "$PWD" | tee .mvn/jvm.config .jvmopts > /dev/null
}
# Maven withdraws no version, and a jar does not say what it is.
attack java org.example:tiny-words corrupt error
