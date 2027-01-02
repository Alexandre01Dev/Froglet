#!/usr/bin/env bash
# Live tokens from the command line (`--moss-tokens live`, FROGLET_MOSS_TOKENS=live; Moss/MossLive.flet): the page of the
# example Examples/Froglet/moss-tokens reads its tokens and names the classes of its sheet, what stays as built is said, a
# build without the option is the build before it, neither gives the other's kept result, and two sheets that give one name
# two values keep both. What each kind of value becomes is Tools/FletSelfHost/tests/moss_live.sh.
#
#   bash Tools/FrogCliSelfHost/tests/MossTokens.sh <native frog> <work folder>
#
# <native frog>: a frog built from this tree (selfcompile.sh's frog-next). One `FAIL` line per failing check, then
# `N of M checks passed`; exit 0 when all do.
set -u
usage="usage: MossTokens.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
root=$(cd "$(dirname "$0")/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home" "$work/p/one" "$work/p/two"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home
unset FROGLET_MOSS_TOKENS FROG_FORMAT
example=$work/example
p=$work/p
mkdir -p "$example"
cp "$root/Examples/Froglet/moss-tokens/"*.flet* "$root/Examples/Froglet/moss-tokens/panel.moss" "$example/"
cp -R "$root/Packages/optional/lilyframe.moss" "$work/provider"
for folder in "$example" "$p"; do
    printf 'project looks {\n    include std\n    dependencies {\n        lilyframe.moss { path = "../provider" }\n    }\n}\n' > "$folder/project.pad"
    (cd "$folder" && "$frog" install --offline) || exit 1
done
passed=0; total=0
check() { # check <name> <expected> <got>
    total=$((total + 1))
    if [ "$2" = "$3" ]; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1"; diff <(echo "$2") <(echo "$3") | head -12; fi
}
build() { # build <folder> <arguments...>: what frog says, its exit code last
    local out=$1; shift
    timeout 300 "$frog" build "$@" -o "$work/$out" 2>&1; echo "exit $?"
}
classes() { grep -o 'lf-[0-9a-f]\{12\}' "$@" | sed 's/.*://' | sort -u; }

said=$(build live --target web --moss-tokens live "$example/main.flet")
check the-page-is-built "exit 0" "$(tail -1 <<< "$said")"
check what-stays-as-built-is-said \
    "warning FLET1354: This keeps the value \`space\` has now: LilyFrame reads no calc() in \`radius\`. Setting \`--lf-space\` does not change it." \
    "$(grep FLET1354 <<< "$said")"
check at-its-place "panel.moss:$(grep -n 'radius:' "$example/panel.moss" | cut -d: -f1):5" "$(grep -o 'panel.moss:[0-9]*:[0-9]*' <<< "$said" | head -1)"
check quietly-nothing-is-said "exit 0" "$(build quiet --target web --quiet --moss-tokens live "$example/main.flet")"

css=$work/live/panel.css
check the-root "\
:root{--lf-accent:#e5484d;--lf-edge:1px solid var(--lf-line);--lf-fast:120ms;--lf-ink:var(--lf-ink--light,#1b2130);--lf-line:var(--lf-line--light,#d0d4dc);--lf-space:8px;}
:where(:root)[data-theme=dark]{--lf-ink:var(--lf-ink--dark,#e6e9ef);--lf-line:var(--lf-line--dark,#3a4150);}" \
    "$(tr '}' '\n' < "$css" | grep '^:root{\|^:where(:root)\[data-theme=dark\]{' | sed 's/$/}/')"
check the-rules "\
background:var(--lf-accent);
border-radius:12px;
border:var(--lf-edge);
color:#ffffff;
color:var(--lf-ink);
display:flex;
gap:var(--lf-space);
padding:var(--lf-space) calc(var(--lf-space) * 2);
padding:var(--lf-space);
transition:background var(--lf-fast);" \
    "$(tr '}' '\n' < "$css" | grep -o '^\(@layer lf-base{\)*\.lf-[0-9a-f]*{.*' | sed 's/.*{//' | LC_ALL=C sort)"
check the-elements-have-those-classes "" "$(comm -23 <(classes "$css") <(classes "$work"/live/*.js "$work"/live/*.html))"

build fixed --target web "$example/main.flet" > "$work/fixed.log"
check without-it-no-rule-reads-a-token "0" "$(grep -c 'var(--lf-' "$work/fixed/panel.css")"
check and-its-elements-have-the-classes-of-that-sheet "" "$(comm -23 <(classes "$work/fixed/panel.css") <(classes "$work"/fixed/*.js "$work"/fixed/*.html))"
build named --target web --moss-tokens fixed "$example/main.flet" > "$work/named.log"
check fixed-is-the-default "" "$(diff -r "$work/fixed" "$work/named")"
FROGLET_MOSS_TOKENS=live build variable --target web "$example/main.flet" > "$work/variable.log"
check the-variable-is-the-option "" "$(diff -r "$work/live" "$work/variable")"
FROGLET_MOSS_TOKENS=live build over --target web --moss-tokens=fixed "$example/main.flet" > "$work/over.log"
check the-option-is-over-the-variable "" "$(diff -r "$work/fixed" "$work/over")"
check another-word-is-refused "\
frog: --moss-tokens 'on': live (the page's rules read the tokens) or fixed (their values, the default).
exit 2" "$(build refused --target web --moss-tokens on "$example/main.flet")"

# The bytecode, and the sheets beside it (what `frog embed` puts in a page): the kept build of one is not the other's.
for round in 1 2; do
    for tokens in live fixed; do
        build "$tokens.fletbc" --bytecode --quiet --moss-tokens $tokens "$example/main.flet" > "$work/$tokens$round.log"
        cp "$work/$tokens.fletbc" "$work/$tokens$round.kept"
        check "bytecode-$tokens-$round" "$(classes "$work/$tokens.templates.html")" "$(LC_ALL=C grep -a -o 'lf-[0-9a-f]\{12\}' "$work/$tokens.fletbc" | sort -u)"
    done
done
check the-sheets-beside-it-read-the-tokens-or-not "1 0" "$(for tokens in live fixed; do grep -c 'background:var(--lf-accent)' "$work/$tokens.templates.html"; done | paste -s -d ' ' -)"
check the-second-builds-are-the-first "" "$(cmp "$work/live1.kept" "$work/live2.kept" 2>&1; cmp "$work/fixed1.kept" "$work/fixed2.kept" 2>&1)"

# A page built as a C library writes its page and its sheet beside its source.
cp "$example/panel.fletx" "$example/panel.moss" "$p/"
for tokens in live fixed; do
    build "lib-$tokens" --lib --shared --quiet --moss-tokens $tokens "$p/panel.fletx" > "$work/lib-$tokens.log"
    cat "$p/panel.css"
done | grep -o 'background:[^;]*' > "$work/lib.got"
check the-page-of-a-library "background:var(--lf-accent) background:#e5484d" "$(paste -s -d ' ' "$work/lib.got")"

# Two sheets of a page name a token alike. With one value they share its property; with two, the sheet included last has it.

printf 'tokens {\n    ink: #111111\n    gap: 4px\n}\n\nstyle card {\n    color: ink\n    gap: gap\n}\n' > "$p/one/look.moss"
printf 'tokens {\n    ink: #222222\n    gap: 4px\n}\n\nstyle card {\n    color: ink\n    padding: gap\n}\n' > "$p/two/look.moss"
printf 'include std.dom;\ninclude std.ui;\ninclude "one/look.moss" as one;\ninclude "two/look.moss" as two;\nprint(className(one.card()));\nprint(className(two.card()));\n' > "$p/looks.flet"
build looks --target web --moss-tokens live "$p/looks.flet" > "$work/looks.log"
check two-sheets-with-one-name-for-two-values "\
:root{--lf-gap:4px;--lf-ink--in-look:#111111;}
color:var(--lf-ink--in-look);
gap:var(--lf-gap);
:root{--lf-gap:4px;--lf-ink:#222222;}
color:var(--lf-ink);
padding:var(--lf-gap);" \
    "$(for sheet in look look-2; do tr '}' '\n' < "$work/looks/$sheet.css" | grep '^:root{\|^\(@layer lf-base{\)*\.lf-[0-9a-f]*{' | sed 's/^:root.*/&}/; s/.*\.lf-[0-9a-f]*{//' | LC_ALL=C sort; done)"

printf 'include std.dom;\ninclude "wrong.moss" as s;\nexport fun App(): Node {\n    return <p class={s.card}>Tea</p>;\n}\n' > "$p/wrong.fletx"
printf 'tokens {\n    gap: 4px\n}\n\nstyle card {\n    color: gap\n}\n' > "$p/wrong.moss"
for tokens in live fixed; do build wrong --target web --moss-tokens $tokens "$p/wrong.fletx" > "$work/wrong.$tokens"; done
check a-wrong-value-is-refused-alike "$(cat "$work/wrong.fixed")" "$(cat "$work/wrong.live")"
check with-its-code "1" "$(grep -c 'error LF1102' "$work/wrong.live")"
check the-code-is-explained "FLET1354: A place of a .moss file keeps the value a token has when the page is built" "$("$frog" explain FLET1354 2>&1 | grep -o 'FLET1354: A place[^(]*built' | head -1)"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
