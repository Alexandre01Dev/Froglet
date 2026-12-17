#!/usr/bin/env bash
# The repository's real applications built for the web by the frog written in Froglet, against the C# frog: each target
# is built by both (`frog build --target web <input> -o <folder>`), and when both build it and the C# frog's build
# writes a page, both pages are opened in headless Chromium (as PageSize.sh opens one: served from 127.0.0.1, every
# other host unreachable) and must show the text chosen from the C# frog's page, after the actions.
#
#   bash Tools/FrogCliSelfHost/tests/WebApps.sh <frog> <C# frog> <work folder>
#
# <frog> is a native frog of this tree (selfcompile.sh's frog-next) or tests/frog-hosted.sh (then one hosted frog builds
# every target, `--batch`). <C# frog> is a built Tools/FrogCli (with MOSS: ~/worktrees/p3-lookup's). <work folder> is
# made if missing: cs/<target> and frog/<target> hold each build, with <target>.log and <target>.code beside.
# One line per target, then "N of M targets build and show what they must", where M counts the targets the C# frog
# builds (a target it does not build either is not a gap of this frog: it is listed, not counted), and the targets that
# still fail with their first error line. WEB_APPS_ONLY=<name>[,<name>] keeps those targets only. Exit 1 when one of
# the M targets fails.
set -u
usage="usage: WebApps.sh <frog> <C# frog> <work folder>"
frog=${1:?$usage}
csfrog=${2:?$usage}
work=${3:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work/cs" "$work/frog"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root

# <name>|<input, from the repository root>|<the page to open, - when the C# frog writes none>|<actions>|<CSS selector>|
# <its text after the actions>. An action is - (none), click:<selector> or input:<selector>=<text> (PageSize.sh's).
TARGETS=(
    "form-variants|Examples/Froglet/fletx/form-variants|app.html|-|.badge|Inbox (3)"
    "shared-store|Examples/Froglet/fletx/shared-store|app.html|-|p|Selected: "
    "notes-shared-store|Site/examples/notes/fletx/shared-store|app.html|-|p|Selected: "
    "state-needs-page|Site/examples/std/ui/state-needs-page|-|-|-|-"
    "sources-folder|Tools/FrogCliSelfHost/tests/webapps/sources-folder/content|page.html|click:#more click:#more|#count|Pressed 2 times"
    "site|Tools/FrogCliSelfHost/tests/webapps/site|index.html|click:#add click:#add|#clicks|Clicks: 2"
    "ribbit-module-web|Examples/modular/ribbit-module/web|app.html|-|main p|42"
    "lilyframe-hello-window|Examples/Extensions/lilyframe/examples/hello-window/ui/app.fletx|-|-|-|-"
    "lilyframe-desktop-app|Examples/Extensions/lilyframe/templates/desktop-app/ui/app.fletx|-|-|-|-"
    "project-window-renamed-copy|$work/copy/ProjectWindow/src|project.html|click:nav>button:nth-of-type(2)|h1|Libraries"
    "registry-ui|Froglet.Registry/Web/Ui|-|-|-|-"
    "registry-home|Froglet.Registry/Web/Ui/home.fletx|-|-|-|-"
    "fgram|Editors/Ribbit.Fgram/fgram.fletx|-|-|-|-"
    "site-shell|Site/shell/site.fletx|-|-|-|-"
    "site-book|Site/content/en/book|-|-|-|-"
    "ribbit|Examples/modular/ribbit|-|-|-|-"
)
if [ -n "${WEB_APPS_ONLY:-}" ]; then
    kept=()
    for target in "${TARGETS[@]}"; do
        case ",$WEB_APPS_ONLY," in *",${target%%|*},"*) kept+=("$target") ;; esac
    done
    TARGETS=("${kept[@]}")
fi

field() { printf '%s' "$1" | cut -d'|' -f"$2"; }
absolute() { case "$1" in /*) printf '%s' "$1" ;; *) printf '%s' "$root/$1" ;; esac; }

# The project window as the C# frog builds it today needs one change of its own: std.dom has had a global `location`
# since 2026-12-10, and the window's store a field `location` since 12-07, so both compilers refuse it as it is
# (FLET1308). The target is a copy, made here from the tracked files, with that field renamed; the application itself
# is not changed (HANDOVER-real-apps-web.md says what the author has to decide).
rm -rf "$work/copy"
mkdir -p "$work/copy"
cp -R "$root/Tools/ProjectWindow" "$work/copy/ProjectWindow"
sed -i 's/\blocation\b/locationText/g' "$work/copy/ProjectWindow/src/app/store.fletx" \
    "$work/copy/ProjectWindow/src/views/browser.fletx"
sed -i 's/\bsetLocation\b/setLocationText/g' "$work/copy/ProjectWindow/src/app/store.fletx" \
    "$work/copy/ProjectWindow/src/views/"*.fletx
first_error() {
    local line
    line=$(grep -m1 -E '(^| )(error|Error|exception|FLET[A-Z]*[0-9]+)' "$1" 2>/dev/null | cut -c1-200)
    [ -z "$line" ] && line=$(head -1 "$1" 2>/dev/null | cut -c1-200)
    printf '%s' "${line:-no output}"
}

# The C# frog's builds, each from the target's folder.
for target in "${TARGETS[@]}"; do
    name=$(field "$target" 1)
    input=$(absolute "$(field "$target" 2)")
    dir=$input; [ -f "$dir" ] && dir=$(dirname "$dir")
    rm -rf "$work/cs/$name"
    (cd "$dir" && timeout 300 "$csfrog" build --target web "$input" -o "$work/cs/$name") > "$work/cs/$name.log" 2>&1
    echo $? > "$work/cs/$name.code"
done

# The frog's builds: one hosted frog for all of them, or the native frog once per target.
if [ "$(basename "$frog")" = "frog-hosted.sh" ]; then
    : > "$work/batch.txt"
    for target in "${TARGETS[@]}"; do
        name=$(field "$target" 1)
        rm -rf "$work/frog/$name"
        printf 'build\t--target\tweb\t%s\t-o\t%s\n' "$(absolute "$(field "$target" 2)")" "$work/frog/$name" >> "$work/batch.txt"
    done
    bash "$frog" --batch "$work/batch.txt" > "$work/batch.log" 2>&1
    grep -q "^frog-hosted-batch-done$" "$work/batch.log" || echo "FAIL  the hosted frog did not finish its batch"
    i=0
    for target in "${TARGETS[@]}"; do
        name=$(field "$target" 1)
        awk -v i="$i" '$0 == "frog-hosted-run " i {on=1; next} on && $0 ~ "^frog-hosted-exit " i " " {exit} on' \
            "$work/batch.log" > "$work/frog/$name.log"
        sed -n "s/^frog-hosted-exit $i \\(-\\{0,1\\}[0-9]*\\)\$/\\1/p" "$work/batch.log" > "$work/frog/$name.code"
        i=$((i + 1))
    done
else
    for target in "${TARGETS[@]}"; do
        name=$(field "$target" 1)
        input=$(absolute "$(field "$target" 2)")
        dir=$input; [ -f "$dir" ] && dir=$(dirname "$dir")
        rm -rf "$work/frog/$name"
        (cd "$dir" && timeout 600 "$frog" build --target web "$input" -o "$work/frog/$name") > "$work/frog/$name.log" 2>&1
        echo $? > "$work/frog/$name.code"
    done
fi

# The browser, as PageSize.sh finds it, and its open.py, taken from PageSize.sh so that both open a page alike.
browser="${CAPTURE_BROWSER:-}"
if [ -z "$browser" ]; then
    for candidate in "$HOME"/.cache/ms-playwright/chromium_headless_shell-*/chrome-headless-shell-linux64/chrome-headless-shell \
                     "$HOME"/.cache/ms-playwright/chromium-*/chrome-linux64/chrome \
                     /home/"$(id -un)"/.cache/ms-playwright/chromium_headless_shell-*/chrome-headless-shell-linux64/chrome-headless-shell; do
        if [ -x "$candidate" ]; then browser="$candidate"; break; fi
    done
fi
libs="${CAPTURE_BROWSER_LIBS:-}"
for candidate in "$HOME/opt/chromium-libs/usr/lib/$(uname -m)-linux-gnu" "/home/$(id -un)/opt/chromium-libs/usr/lib/$(uname -m)-linux-gnu"; do
    if [ -z "$libs" ] && [ -d "$candidate" ]; then libs="$candidate"; fi
done
sed -n "/^    cat > \"\$work\/open.py\" <<'PYTHON'\$/,/^PYTHON\$/p" "$here/PageSize.sh" | sed '1d;$d' > "$work/open.py"

# open <folder> <target>: prints "shows" or why not.
open_page() {
    local folder=$1 target=$2 got
    local actions=()
    read -r -a actions <<< "$(field "$target" 4)"
    [ "${actions[0]:-}" = "-" ] && actions=()
    LD_LIBRARY_PATH="${libs}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" timeout 120 python3 "$work/open.py" "$browser" \
        "$folder" "$(field "$target" 3)" "$(field "$target" 5)" "${actions[@]}" > "$folder.browser" 2>&1
    got=$(sed -n 's/^text: //p' "$folder.browser" | head -1)
    if [ "$got" = "$(field "$target" 6)" ] && ! grep -q -E '^(exception|outside|failed): ' "$folder.browser"; then
        echo "shows"
    else
        echo "reads \"$got\"$(grep -m1 -E '^(exception|outside|failed): ' "$folder.browser" | sed 's/^/, /')"
    fi
}

counted=0
passed=0
failing=()
notcs=()
for target in "${TARGETS[@]}"; do
    name=$(field "$target" 1)
    page=$(field "$target" 3)
    cscode=$(cat "$work/cs/$name.code")
    code=$(cat "$work/frog/$name.code" 2>/dev/null)
    if [ "$cscode" != "0" ]; then
        cs="C# frog: no ($(first_error "$work/cs/$name.log"))"
    else
        cs="C# frog: built"
    fi
    if [ "$code" = "0" ]; then mine="frog: built"; else mine="frog: no (exit ${code:-none})"; fi
    shown="-"
    ok=0
    if [ "$cscode" = "0" ] && [ "$code" = "0" ]; then
        if [ "$page" = "-" ]; then
            shown="no page to open (the C# frog writes none)"
            ok=1
        elif [ -z "$browser" ] || ! command -v python3 > /dev/null 2>&1; then
            shown="not opened: no headless Chromium or no python3"
        elif [ ! -f "$work/frog/$name/$page" ]; then
            shown="frog wrote no $page"
        else
            want="$(field "$target" 5) \"$(field "$target" 6)\" after $(field "$target" 4)"
            csshown=$(open_page "$work/cs/$name" "$target")
            frogshown=$(open_page "$work/frog/$name" "$target")
            shown="page: C# $csshown, frog $frogshown ($want)"
            [ "$frogshown" = "shows" ] && [ "$csshown" = "shows" ] && ok=1
        fi
    fi
    if [ "$cscode" = "0" ]; then
        counted=$((counted + 1))
        if [ "$ok" = "1" ]; then
            passed=$((passed + 1))
            echo "pass  $name: $cs; $mine; $shown"
        else
            echo "FAIL  $name: $cs; $mine; $shown"
            if [ "$code" != "0" ]; then
                failing+=("$name: $(first_error "$work/frog/$name.log")")
            else
                failing+=("$name: $shown")
            fi
        fi
    else
        echo "skip  $name: $cs; $mine"
        notcs+=("$name")
    fi
done
echo "$passed of $counted targets build and show what they must"
if [ "${#notcs[@]}" -gt 0 ]; then echo "not built by the C# frog either (not counted): ${notcs[*]}"; fi
for line in "${failing[@]}"; do echo "  still failing: $line"; done
[ "$passed" = "$counted" ]
