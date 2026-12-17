#!/usr/bin/env bash
# Writes Tools/FletSelfHost/Diagnostics/ForeignFormsData.flet: the rows of Diagnostics/data/foreign-forms.tsv (the core
# table) and of every Bundled/<package>/foreign-forms.tsv (the tables of the libraries that ship with Froglet), as
# Froglet strings that Diagnostics/FixTable.flet reads into repair rules. Each row is kept as it is in its file, a tab
# between cells; a bundled row is preceded by its package's name and a tab.
#
#   bash Tools/FletSelfHost/Diagnostics/data/generate.sh            # writes the file
#   bash Tools/FletSelfHost/Diagnostics/data/generate.sh --check    # exit 1 when the file is not what this script writes
set -eu
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../../.." && pwd)
target=$root/Tools/FletSelfHost/Diagnostics/ForeignFormsData.flet
out=$(mktemp)
# One Froglet string per line of input: backslash, quote, dollar and tab escaped, a Windows line end dropped.
quote() {
    sed -e 's/\r$//' -e 's/\\/\\\\/g' -e 's/"/\\"/g' -e 's/\$/\\$/g' -e 's/\t/\\t/g'
}
# chunk <function prefix>: the quoted lines on stdin as functions of 120 adds each, then one function joining them.
chunk() {
    awk -v prefix="$1" '
        NR % 120 == 1 { if (NR > 1) print "}"; n = int(NR / 120); chunks = n; print "fun " prefix "Part" n "(out: List<String>) {" }
        { print "    out.add(\"" $0 "\");" }
        END {
            if (NR > 0) print "}"
            print ""
            print "export fun " prefix "Lines(): List<String> {"
            print "    List<String> out = [];"
            if (NR > 0) for (i = 0; i <= chunks; i++) print "    " prefix "Part" i "(out);"
            print "    return out;"
            print "}"
        }'
}
{
    echo '// The tables of foreign forms, generated from Tools/FletSelfHost/Diagnostics/data/foreign-forms.tsv and'
    echo '// Bundled/<package>/foreign-forms.tsv by Tools/FletSelfHost/Diagnostics/data/generate.sh: do not edit.'
    echo '// Diagnostics/FixTable.flet reads them (parseFormTable).'
    echo ''
    quote < "$here/foreign-forms.tsv" | chunk coreForms
    echo ''
    for table in "$root"/Bundled/*/foreign-forms.tsv; do
        [ -f "$table" ] || continue
        dir=$(dirname "$table")
        name=$(basename "$dir")
        # What the package declares, which its rows may reach: its types, its functions, its module names.
        sources=$(find "$dir" -name "*.flet" -o -name "*.fleti" | sort)
        types=$( [ -z "$sources" ] || grep -hoE "^ *(export +)?(native +)?(type|class|record|struct|enum|interface) +[A-Za-z_][A-Za-z0-9_]*" $sources | awk "{print \$NF}" | sort -u | tr "\n" " ")
        names=$( [ -z "$sources" ] || grep -hoE "^(export +)?(native +)?fun +[A-Za-z_][A-Za-z0-9_]*" $sources | awk "{print \$NF}" | sort -u | tr "\n" " ")
        modules=$(grep -E "^ *(modules|aliases) " "$dir/project.pad" | sed -E "s/^ *(modules|aliases) +//" | tr ", " "  " | tr -s " " | tr "\n" " ")
        printf "%s\t#types\t%s\n%s\t#names\t%s\n%s\t#modules\t%s %s\n" "$name" "$types" "$name" "$names" "$name" "$name" "$modules"
        sed -e "s/^/$name\t/" "$table"
    done | quote | chunk bundledForms
} > "$out"
if [ "${1:-}" = "--check" ]; then
    if cmp -s "$out" "$target"; then rm -f "$out"; exit 0; fi
    rm -f "$out"
    echo "generate.sh: $target is not up to date: run bash Tools/FletSelfHost/Diagnostics/data/generate.sh" >&2
    exit 1
fi
mv "$out" "$target"
echo "wrote $target"
