#!/usr/bin/env bash
# The repository's real applications built for the web by the native frog (`frog build --target web <input> -o <folder>`): each must
# build, and each that writes a page is opened in headless Chromium (as PageSize.sh opens one: served from 127.0.0.1, every other host
# unreachable), where it must show the text of the table below, after the actions. The texts were chosen from the C# frog's pages.
#
#   bash Tools/FrogCliSelfHost/tests/WebApps.sh <native frog> <work folder>
#
# <work folder> is made if missing: frog/<target> holds each build, with <target>.log and <target>.code beside. One line per target, then
# "N of M targets build and show what they must" and those that fail with their first error line. CAPTURE_BROWSER names the browser; with
# none, a page is not opened, and that is a failure. WEB_APPS_ONLY=<name>[,<name>] keeps those targets only. Exit 1 when one fails.
set -u
usage="usage: WebApps.sh <native frog> <work folder>"
frog=$(cd "$(dirname "${1:?$usage}")" && pwd)/$(basename "$1")
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work/frog"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root

# <name>|<input, from the repository root>|<the page to open, - when it is only built, ribbit when it is
# not: it needs the package frogengine.ribbit, which is not in this repository>|<actions>|<CSS selector>|
# <its text after the actions>. An action is - (none), click:<selector> or input:<selector>=<text> (PageSize.sh's).
TARGETS=(
    "form-variants|Examples/Froglet/fletx/form-variants|app.html|-|.badge|Inbox (3)"
    "shared-store|Examples/Froglet/fletx/shared-store|app.html|-|p|Selected: "
    "notes-shared-store|Site/examples/notes/fletx/shared-store|app.html|-|p|Selected: "
    "state-needs-page|Site/examples/std/ui/state-needs-page|-|-|-|-"
    "sources-folder|Tools/FrogCliSelfHost/tests/webapps/sources-folder/content|page.html|click:#more click:#more|#count|Pressed 2 times"
    "site|Tools/FrogCliSelfHost/tests/webapps/site|index.html|click:#add click:#add|#clicks|Clicks: 2"
    "ribbit-module-web|Examples/modular/ribbit-module/web|app.html|-|main p|42"
    "lilyframe-hello-window|$work/copy/hello-window/ui/app.fletx|app.html|-|h1|Hello from Ada"
    "lilyframe-desktop-app|$work/copy/desktop-app/ui/app.fletx|app.html|-|h1|Hello from Ada"
    "project-window-renamed-copy|$work/copy/ProjectWindow/src|project.html|click:nav>button:nth-of-type(2)|h1|Libraries"
    "registry-ui|Froglet.Registry/Web/Ui|-|-|-|-"
    "registry-home|Froglet.Registry/Web/Ui/home.fletx|-|-|-|-"
    "fgram|Editors/Ribbit.Fgram/fgram.fletx|ribbit|-|-|-"
    "site-shell|Site/shell/site.fletx|ribbit|-|-|-"
    "site-book|Site/content/en/book|ribbit|-|-|-"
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

# Two templates, with their name and their title filled as `frog new` fills them.
rm -rf "$work/copy"
mkdir -p "$work/copy"
cp -R "$root/Examples/Extensions/lilyframe/examples/hello-window" "$root/Examples/Extensions/lilyframe/templates/desktop-app" "$work/copy/"
find "$work/copy" -type f -exec perl -pi -e 's/\{\{name\}\}/Ada/g; s/\{\{answer\.title\}\}/Hello from Ada/g' {} +
# The project window needs one change of its own: std.dom has had a global `location` since 2026-12-10, and the window's store a field
# `location` since 12-07, so the compiler refuses it as it is (FLET1308). The target is a copy, made here from the tracked files, with
# that field renamed; the application itself is not changed (HANDOVER-real-apps-web.md says what the author has to decide).
cp -R "$root/Tools/ProjectWindow" "$work/copy/ProjectWindow"
perl -pi -e 's/\blocation\b/locationText/g' "$work/copy/ProjectWindow/src/app/store.fletx" "$work/copy/ProjectWindow/src/views/browser.fletx"
perl -pi -e 's/\bsetLocation\b/setLocationText/g' "$work/copy/ProjectWindow/src/app/store.fletx" "$work/copy/ProjectWindow/src/views/"*.fletx
first_error() {
    local line
    line=$(grep -m1 -E '(^| )(error|Error|exception|FLET[A-Z]*[0-9]+)' "$1" 2>/dev/null | cut -c1-200)
    [ -z "$line" ] && line=$(head -1 "$1" 2>/dev/null | cut -c1-200)
    printf '%s' "${line:-no output}"
}

for target in "${TARGETS[@]}"; do
    [ "$(field "$target" 3)" = ribbit ] && continue
    name=$(field "$target" 1)
    input=$(absolute "$(field "$target" 2)")
    dir=$input; [ -f "$dir" ] && dir=$(dirname "$dir")
    rm -rf "$work/frog/$name"
    (cd "$dir" && timeout 600 "$frog" build --target web "$input" -o "$work/frog/$name") > "$work/frog/$name.log" 2>&1
    echo $? > "$work/frog/$name.code"
done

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
        "$folder" "$(field "$target" 3)" "$(field "$target" 5)" ${actions[@]+"${actions[@]}"} > "$folder.browser" 2>&1
    got=$(sed -n 's/^text: //p' "$folder.browser" | head -1)
    if [ "$got" = "$(field "$target" 6)" ] && ! grep -q -E '^(exception|outside|failed): ' "$folder.browser"; then
        echo "shows"
    else
        echo "reads \"$got\"$(grep -m1 -E '^(exception|outside|failed): ' "$folder.browser" | sed 's/^/, /')"
    fi
}

passed=0
skipped=0
failing=()
for target in "${TARGETS[@]}"; do
    name=$(field "$target" 1)
    page=$(field "$target" 3)
    if [ "$page" = ribbit ]; then
        skipped=$((skipped + 1))
        echo "skip  $name: needs frogengine.ribbit"
        continue
    fi
    code=$(cat "$work/frog/$name.code")
    ok=0
    if [ "$code" != "0" ]; then
        shown="not built (exit $code): $(first_error "$work/frog/$name.log")"
    elif [ "$page" = "-" ]; then
        shown="built"
        ok=1
    elif [ -z "$browser" ]; then
        shown="built, not opened: no headless Chromium"
    elif [ ! -f "$work/frog/$name/$page" ]; then
        shown="built, and wrote no $page"
    else
        got=$(open_page "$work/frog/$name" "$target")
        shown="built; its page $got ($(field "$target" 5) \"$(field "$target" 6)\" after $(field "$target" 4))"
        [ "$got" = "shows" ] && ok=1
    fi
    if [ "$ok" = "1" ]; then
        passed=$((passed + 1))
        echo "pass  $name: $shown"
    else
        echo "FAIL  $name: $shown"
        failing+=("$name")
    fi
done
counted=$((${#TARGETS[@]} - skipped))
echo "$passed of $counted targets build and show what they must ($skipped not tried: they need frogengine.ribbit)"
if [ "${#failing[@]}" -gt 0 ]; then echo "still failing: ${failing[*]}"; fi
[ "$passed" = "$counted" ]
