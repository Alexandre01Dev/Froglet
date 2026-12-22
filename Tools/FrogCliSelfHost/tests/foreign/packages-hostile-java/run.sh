source "$FROG_REPO_ROOT/Tools/FrogCliSelfHost/tests/foreign/packages.sh"
# Maven withdraws no version, and a jar does not say what it is.
attack java org.example:tiny-words corrupt error
