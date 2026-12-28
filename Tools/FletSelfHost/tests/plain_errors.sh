# plain_errors.sh, sourced: plain_errors <file> rewrites a program's captured output so that an uncaught error is its one
# line, `FLET2016: <message>`, as every backend says it. A native program shows more: `error ` before the code, the place in
# the source (`  --> main.flet:2:5` and the lines under it), then `error: Runtime error`. Nothing else is taken away.
plain_errors() {
    awk '
        framed && /^error: Runtime error$/ { framed = 0; next }
        framed && /^ *([0-9]+ )?\|/ { next }
        framed && /^ *--> [^ ]+:[0-9]+:[0-9]+$/ { next }
        { framed = 0 }
        /^error FLET[0-9]+: / { framed = 1; sub(/^error /, "") }
        { print }
    ' "$1" > "$1.plain" && mv "$1.plain" "$1"
}
