# Sourced by the scripts of this folder that compare two builds of one program.
# same_program <a> <b>: one program. A Mac's linker writes the objects' paths and dates in it, and an identifier made of
# them (16 bytes): there they are taken out, and nothing else may differ.
same_program() {
    cmp -s "$1" "$2" && return 0
    [ "$(uname)" = Darwin ] && [ -f "$1" ] && [ -f "$2" ] || return 1
    local bare one two
    bare=$(mktemp -d "${TMPDIR:-/tmp}/same.XXXXXX")
    cp "$1" "$bare/one"; cp "$2" "$bare/two"
    for one in "$bare/one" "$bare/two"; do codesign --remove-signature "$one" 2> /dev/null; strip -S "$one" 2> /dev/null; codesign --remove-signature "$one" 2> /dev/null; done
    two=$(cmp -l "$bare/one" "$bare/two" 2>&1 | wc -l)
    [ "$(wc -c < "$bare/one")" = "$(wc -c < "$bare/two")" ] && [ "$two" -le 16 ]
    one=$?
    rm -rf "$bare"
    return $one
}
