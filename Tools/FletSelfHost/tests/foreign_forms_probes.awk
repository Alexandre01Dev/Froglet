# Writes the probe programs of Tools/FletSelfHost/Diagnostics/data/foreign-forms.tsv (called by foreign_forms.sh).
# For row r (its line number in the table), two folders: <out>/<r>/f holds the foreign form, <out>/<r>/g the Froglet
# form, each in the template of the row's `probe` column (see Tools/FletSelfHost/Diagnostics/data/README.md).
# Prints one manifest line per probe:
#   id <tab> folder <tab> file <tab> line of the form <tab> runs (1: run and compared) <tab> expected output
#
#   awk -F '\t' -v out=<folder> -f foreign_forms_probes.awk foreign-forms.tsv
function unescape(text) {
    gsub(/\\\\/, "\001", text); gsub(/\\n/, "\n", text); gsub(/\\t/, "\t", text); gsub(/\001/, "\\", text)
    return text
}
# The names every .flet probe has (the placeholders of the table). Returns the line after it.
function prelude(file) {
    print "include std.math as math;" > file
    print "var s = \"Hello, World\";" > file
    print "var t = \"World\";" > file
    print "var xs = [3, 1, 2];" > file
    print "var ys = [4, 5];" > file
    print "var ws = [10, 9, 1];" > file
    print "var m = {\"a\": 1, \"b\": 2};" > file
    print "var st = Set<Int>();" > file
    print "st.add(1);" > file
    print "st.add(2);" > file
    print "var n = 7;" > file
    print "var x = 2.5;" > file
    print "var c = true;" > file
    print "var k = \"a\";" > file
    print "var o: String? = null;" > file
    print "var p: String? = \"hi\";" > file
    return 17
}
# One probe: the form in the template named by `mode`. Returns the line of the form's first line.
function write_probe(dir, mode, form,    file, line, after, moss) {
    system("mkdir -p '" dir "'")
    form = unescape(form)
    if (mode == "print" || mode ~ /^stmt/ || mode == "check") {
        file = dir "/main.flet"
        line = prelude(file)
        if (mode == "print") {
            print "print(" form ");" > file
        } else {
            print form > file
            after = mode; sub(/^[a-z]+:?/, "", after)
            if (after != "") print "print(" after ");" > file
        }
        close(file)
        return line
    }
    if (mode == "bare" || mode ~ /^bare:/) {
        # The form alone, at the top of the file (an import, a declaration before any statement).
        file = dir "/main.flet"
        print form > file
        after = mode; sub(/^bare:?/, "", after)
        if (after != "") print "print(" after ");" > file
        close(file)
        return 1
    }
    if (mode ~ /^fletx/) {
        file = dir "/app.fletx"
        print "include std.dom;" > file
        print "include \"app.moss\" as s;" > file
        if (mode == "fletx-top") {
            print form > file
            close(file)
            line = 3
        } else if (mode == "fletx-body") {
            print "export fun App(): Node {" > file
            print "    state count = 0;" > file
            print form > file
            print "    return <p>{count}</p>;" > file
            print "}" > file
            close(file)
            line = 5
        } else {
            print "fun Badge(label: String): Node { return <span>{label}</span>; }" > file
            print "export fun App(): Node {" > file
            print "    state count = 0;" > file
            print "    var items: List<String> = [\"a\", \"b\"];" > file
            print "    var shown: Bool = true;" > file
            print "    var name: String = \"frog\";" > file
            print "    var f = fun(e: Event) { console.log(\"x\"); };" > file
            print "    return " form ";" > file
            print "}" > file
            close(file)
            line = 10
        }
        moss = dir "/app.moss"
        print "style card {\n    padding: 4px\n}" > moss
        close(moss)
        return line
    }
    if (mode == "moss" || mode == "moss-top") {
        file = dir "/main.flet"
        print "include std.ui;" > file
        print "include \"app.moss\" as s;" > file
        print "print(className(s.card));" > file
        close(file)
        moss = dir "/app.moss"
        if (mode == "moss") {
            print "style card {" > moss
            print "    " form > moss
            print "}" > moss
            line = 2
        } else {
            print form > moss
            line = 1
        }
        close(moss)
        return line
    }
    print "unknown probe mode '" mode "' on row " NR > "/dev/stderr"
    return 0
}
function trim(text) {
    sub(/^[ ]+/, "", text); sub(/[ ]+$/, "", text)
    return text
}
function emit(id, dir, mode, form, runs, expect,    line, file) {
    line = write_probe(dir, mode, form)
    file = (mode ~ /^fletx/) ? "app.fletx" : (mode ~ /^moss/ ? "main.flet" : "main.flet")
    print id, dir, file, line, runs, expect
}
BEGIN { OFS = "\t" }
NR == 1 {
    for (i = 1; i <= NF; i++) col[$i] = i
    next
}
/^#/ || NF < 3 { next }
{
    mode = $col["probe"]
    froglet = $col["froglet"]
    runnable = mode !~ /^(fletx|moss|check)/
    emit(NR "/f", out "/" NR "/f", mode, $col["foreign"], 0, "")
    runs = ($col["same"] == "always" || $col["same"] == "mostly") && froglet != "" && runnable ? 1 : 0
    if (froglet != "") emit(NR "/g", out "/" NR "/g", mode, froglet, runs, $col["expect"])
    # agree-when: `shape :: Froglet example => expected output`, items separated by ` || `.
    n = split($col["agree-when"], items, / \|\| /)
    for (i = 1; i <= n; i++) {
        if (split(items[i], half, / :: /) < 2) { print "row " NR ": agree-when item without ' :: '" > "/dev/stderr"; continue }
        if (split(half[2], part, / => /) < 2) { print "row " NR ": agree-when item without ' => '" > "/dev/stderr"; continue }
        emit(NR "/a" i, out "/" NR "/a" i, mode, trim(part[1]), runnable ? 1 : 0, trim(part[2]))
    }
    # intent-when: `shape :: foreign example => Froglet example => expected output`.
    n = split($col["intent-when"], items, / \|\| /)
    for (i = 1; i <= n; i++) {
        if (split(items[i], half, / :: /) < 2) { print "row " NR ": intent-when item without ' :: '" > "/dev/stderr"; continue }
        if (split(half[2], part, / => /) < 3) { print "row " NR ": intent-when item without two ' => '" > "/dev/stderr"; continue }
        emit(NR "/i" i, out "/" NR "/i" i, mode, trim(part[2]), runnable ? 1 : 0, trim(part[3]))
    }
}
