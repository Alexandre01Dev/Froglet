# awk -f unread.awk <vert> <frag>: the functions, values and variables a merged text declares and never reads.
FNR == 1 { stage++ }
{
    sub(/\/\/.*/, "")
    if ($0 ~ /^layout\(std140\)/) { block = 1; next }
    if (block && $0 ~ /^\}/) block = 0
    # The fields of a struct are part of the block's layout: a stage declares them whether it reads them or not.
    if ($0 ~ /^struct /) struct = 1
    if (struct) { if ($0 ~ /^\}/) struct = 0; next }
    line = $0
    while (match(line, /[A-Za-z_][A-Za-z_0-9]*/)) {
        word = substr(line, RSTART, RLENGTH); line = substr(line, RSTART + RLENGTH)
        seen[stage, word]++; both[word]++
    }
    if (block) { name = $2; sub(/[;[].*/, "", name); values[name] = 1; next }
    if ($0 ~ /^ *(const |in |flat in |uniform )*(highp )?[A-Za-z_0-9]+ [A-Za-z_][A-Za-z_0-9]*( =|;|\()/ && $0 !~ /^ *return / && $0 !~ /^ *out /) {
        name = $0; sub(/( =|;|\().*/, "", name); sub(/.* /, "", name)
        if (name != "main") declared[stage, name] = 1
    }
}
END {
    for (key in declared) { split(key, at, SUBSEP); if (seen[key] < 2) print (at[1] == 1 ? "vertex" : "pixel") ": " at[2] }
    for (name in values) if (both[name] < 3) print "value: " name
}
