#!/usr/bin/env bash
# first_use.sh: the first use of Froglet on a machine that holds nothing else (measure F1, step P1.10 of
# Tools/FrogletEvals/DESIGN-AI-FIRST.md). In an empty home folder it installs frog as a user would, creates a
# project, checks, runs, tests and builds it, builds a project with a .fletx screen and a .moss style, and checks
# that the project holds what an AI agent needs (an instruction file naming the language's text and examples, an
# MCP entry that starts). It fixes nothing.
#
#   first_use.sh [--keep] [--home <dir>] [--release <dir|url>] [--installer <install.sh>] [--browser <path>]
#   ssh agent@host 'bash -s -- --release ~/rel012/relfolder' < Tools/FrogletEvals/scripts/first_use.sh
#
# Options
#   --home <dir>          the home folder of the newcomer: empty, or one an earlier run of this script made
#                         (default: a new folder "new user" under a temporary folder, removed at the end)
#   --keep                keep the default home folder and its logs
#   --release <dir|url>   a release folder (frog-<rid>.tar.gz…) used when the forge cannot be read; passed to
#                         install.sh as FROG_DOWNLOAD_BASE
#   --installer <file>    the install.sh to run when the forge cannot be read (default: the one of --release)
#   --browser <path>      a headless Chromium to render the screen (default: chromium, chromium-browser,
#                         google-chrome or chrome-headless-shell on PATH); none found: that step is skipped
#
# Output: one line per step, "ok <step> [<seconds> s]" or "FAIL <step>: <reason> [<seconds> s]", then a line
# "total: <seconds> s, <steps> steps, <failed> failed". A step's seconds run from the end of the step before it.
# Exit code: the number of failed steps.
# Every step runs under `env -i` with HOME set to the newcomer's home: nothing of the caller's account leaks in.
# Safe to run twice: each run makes its projects in a new folder; the install is the installer's own reinstall.
set -u

FORGE="https://forge.home.taillet.net"          # = installer/frog/install.sh
FORGE_REPOSITORY="alexandre/froglet"
TAG_PREFIX="frog-v"
BASE_PATH="/usr/local/bin:/usr/bin:/bin"

keep=no
home=""
release=""
installer=""
browser=""
while [ $# -gt 0 ]; do
    case "$1" in
        --keep) keep=yes ;;
        --home) home="${2:?--home needs a folder}"; shift ;;
        --release) release="${2:?--release needs a folder or an address}"; shift ;;
        --installer) installer="${2:?--installer needs a file}"; shift ;;
        --browser) browser="${2:?--browser needs a path}"; shift ;;
        -h|--help) sed -n '2,25p' "$0" 2>/dev/null | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "first_use.sh: unknown option $1" >&2; exit 64 ;;
    esac
    shift
done

fails=0
steps=0
# Milliseconds, from bash's EPOCHREALTIME (its decimal mark follows the locale), else whole seconds from date.
now_ms() {
    local t="${EPOCHREALTIME:-}"
    if [ -n "$t" ]; then t="${t/[.,]/}"; echo $((10#$t / 1000)); else echo $(($(date +%s) * 1000)); fi
}
seconds_of() { printf '%d.%d' $(($1 / 1000)) $((($1 % 1000) / 100)); }
start_ms="$(now_ms)"
last_ms="$start_ms"
step_time() { # sets took: the seconds since the last step ended
    local now
    now="$(now_ms)"
    took="$(seconds_of $((now - last_ms)))"
    last_ms="$now"
    steps=$((steps + 1))
}
ok() { step_time; printf 'ok %s [%s s]\n' "$*" "$took"; }
fail() { step_time; printf 'FAIL %s: %s [%s s]\n' "$1" "$2" "$took"; fails=$((fails + 1)); }
made_base=""
finish() {
    printf 'total: %s s, %d steps, %d failed\n' "$(seconds_of $(($(now_ms) - start_ms)))" "$steps" "$fails"
    if [ -n "$made_base" ] && [ "$keep" = no ]; then rm -rf "$made_base"; fi
}
trap finish EXIT
# The first line of a log that says what went wrong, shortened.
reason_of() {
    local line
    line="$(grep -m1 -E 'error|FLET[0-9]|FAIL|not found|refused|denied|No such' "$1" 2>/dev/null || true)"
    [ -n "$line" ] || line="$(grep -m1 -v '^[[:space:]]*$' "$1" 2>/dev/null || true)"
    printf '%s' "$line" | tr -s ' \t' ' ' | cut -c1-180
}

# ───────────────────────────── 0. prerequisites ─────────────────────────────
# frog embeds the .NET runtime and its web build runs in a browser: neither .NET nor Node is needed by this path.
# What is: something to download (curl or wget), tar for the archive, a C compiler for `frog run --native`.
missing=""
command -v curl >/dev/null 2>&1 || command -v wget >/dev/null 2>&1 || missing="$missing curl-or-wget"
command -v tar >/dev/null 2>&1 || missing="$missing tar"
cc_found=""
for c in cc gcc clang; do command -v "$c" >/dev/null 2>&1 && { cc_found="$c"; break; }; done
[ -n "$cc_found" ] || missing="$missing C-compiler(cc,gcc,clang)"
notes=""
command -v dotnet >/dev/null 2>&1 || [ -x "$HOME/.dotnet/dotnet" ] || notes="$notes .NET(not needed: frog embeds it)"
command -v node >/dev/null 2>&1 || notes="$notes Node(not needed by this path)"
if [ -n "$missing" ]; then
    fail prerequisites "missing:$missing; install them, then run again${notes:+ (also absent:$notes)}"
    exit "$fails"
fi
ok "prerequisites (download, tar, C compiler $cc_found${notes:+; absent:$notes})"

# ───────────────────────────── the newcomer's home ─────────────────────────────
if [ -z "$home" ]; then
    made_base="$(mktemp -d "${TMPDIR:-/tmp}/first-use.XXXXXX")" || { fail home "cannot make a temporary folder"; exit "$fails"; }
    home="$made_base/new user"
fi
mkdir -p "$home" || { fail home "cannot create $home"; exit "$fails"; }
home="$(cd "$home" && pwd)"
if [ ! -f "$home/.first-use-home" ] && [ -n "$(ls -A "$home" 2>/dev/null)" ]; then
    fail home "$home is neither empty nor made by this script: give an empty folder"
    exit "$fails"
fi
if [ ! -f "$home/.first-use-home" ]; then
    # A real new account starts from /etc/skel: its .profile and .bashrc decide what a new shell sees.
    [ -d /etc/skel ] && cp -R /etc/skel/. "$home/" 2>/dev/null
    : > "$home/.first-use-home"
fi
mkdir -p "$home/tmp"
stamp="run-$(date +%Y%m%d-%H%M%S)-$$"
logs="$home/first-use-logs/$stamp"
mkdir -p "$logs"
# Projects go in a folder whose name holds a space and a non-ASCII letter.
projects="$home/my projects é/$stamp"
mkdir -p "$projects"

frog_bin="$home/.frog/bin"
# A terminal opened after the install: what the installer's PATH line gives (step path-interactive checks it).
in_home() {
    env -i HOME="$home" USER="${USER:-newcomer}" PATH="$frog_bin:$BASE_PATH" SHELL=/bin/bash \
        TMPDIR="$home/tmp" LANG=C.UTF-8 TERM=dumb "$@"
}
# Runs `frog <args>` in a folder; output to a log. Returns frog's exit code.
frog_in() { # <dir> <log> <args…>
    local dir="$1" log="$2"; shift 2
    (cd "$dir" && in_home timeout 600 "$frog_bin/frog" "$@") > "$log" 2>&1
}

# ───────────────────────────── 1. the release ─────────────────────────────
fetch() { # <url> <file>: no token, as a newcomer has none
    if command -v curl >/dev/null 2>&1; then curl -fsSL --max-time 30 "$1" -o "$2" 2>/dev/null
    else wget -q -T 30 -O "$2" "$1"; fi
}
script=""
api="$FORGE/api/v1/repos/$FORGE_REPOSITORY/releases?limit=50"
code="$(curl -s -o "$home/tmp/releases.json" -w '%{http_code}' --max-time 20 "$api" 2>/dev/null || echo 000)"
if [ "$code" = 200 ]; then
    tag="$(tr ',' '\n' < "$home/tmp/releases.json" |
        sed -n "s/.*\"tag_name\" *: *\"\\($TAG_PREFIX[0-9][0-9.]*\\)\".*/\\1/p" | sort -t. -k1,1 -k2,2n -k3,3n | tail -n 1)"
    if [ -n "$tag" ] && fetch "$FORGE/$FORGE_REPOSITORY/releases/download/$tag/install.sh" "$home/tmp/install.sh"; then
        script="$home/tmp/install.sh"
        ok "release-download ($tag, install.sh fetched without a token)"
    else
        fail release-download "the forge lists no $TAG_PREFIX* release with an install.sh"
    fi
else
    fail release-download "the forge answers HTTP $code without a token ($api): a newcomer cannot fetch install.sh nor frog"
fi

# ───────────────────────────── 2. install ─────────────────────────────
base_env=()
if [ -z "$script" ]; then
    case "$release" in
        "") ;;
        http*://*|file://*) base_env=(FROG_DOWNLOAD_BASE="$release") ;;
        *) release="$(cd "$release" 2>/dev/null && pwd)"; base_env=(FROG_DOWNLOAD_BASE="file://$release") ;;
    esac
    if [ -n "$installer" ]; then script="$installer"
    elif [ -n "$release" ] && [ -f "${release#file://}/install.sh" ]; then script="${release#file://}/install.sh"
    fi
fi
if [ -z "$script" ] || [ ! -f "$script" ]; then
    fail install "no installer: the forge cannot be read and neither --installer nor --release names one"
    exit "$fails"
fi
cp "$script" "$home/tmp/install-used.sh"
# As the README says: `curl … | sh -s -- --yes`. Standard input is not a terminal, as for an agent or a script.
# PATH without ~/.frog/bin, as before any install (with it, install.sh sees frog on PATH and writes nothing).
(cd "$home" && env -i HOME="$home" USER="${USER:-newcomer}" PATH="$BASE_PATH" SHELL=/bin/bash TMPDIR="$home/tmp" \
    LANG=C.UTF-8 TERM=dumb "${base_env[@]}" sh "$home/tmp/install-used.sh" --yes) < /dev/null > "$logs/install.log" 2>&1
status=$?
version="$("$frog_bin/frog" --version 2>/dev/null | head -n 1)"
if [ $status -ne 0 ] || [ -z "$version" ]; then
    fail install "install.sh exited $status: $(reason_of "$logs/install.log")"
    exit "$fails"
fi
how="forge"; [ ${#base_env[@]} -gt 0 ] && how="fallback ${base_env[0]#FROG_DOWNLOAD_BASE=}"
grep -q 'checksum was not verified' "$logs/install.log" && how="$how, checksum not verified"
grep -q 'reinstalled' "$logs/install.log" && how="$how, reinstalled"
ok "install ($version, from $how)"
# With --yes the installer runs no frog setup: its last lines must say what to type next.
said=""
for words in 'frog new' 'frog run' 'frog run --native' 'frog build --target web' 'frog ai skills' 'frog setup'; do
    grep -qF -- "$words" "$logs/install.log" || said="$said '$words'"
done
if [ -z "$said" ]; then ok "install-says-next (new, run, run --native, build --target web, ai skills, setup)"
else fail install-says-next "the installer's last lines do not name:$said"; fi

# ───────────────────────────── 3. PATH in a new terminal, and for an agent ─────────────────────────────
# Each shell starts with the PATH of a machine where nothing was installed; only its startup files can add frog.
path_of() { # <shell and its options…>: the frog that shell finds
    env -i HOME="$home" PATH="$BASE_PATH" TERM=dumb "$@" 'command -v frog' 2>/dev/null | tail -n 1
}
found="$(path_of bash -ic)"
if [ "$found" = "$frog_bin/frog" ]; then ok "path-interactive (a new terminal finds frog)"
else fail path-interactive "a new interactive bash does not find frog (got '$found')"; fi
found="$(path_of bash -lc)"
if [ "$found" = "$frog_bin/frog" ]; then ok "path-login-shell (bash -lc finds frog: an agent, an IDE, .mcp.json's 'frog')"
else fail path-login-shell "bash -lc does not find frog: install.sh appends PATH to ~/.bashrc, which returns early when not interactive; an agent, an IDE or .mcp.json's 'frog' will not find it"; fi
found="$(path_of sh -lc)"
if [ "$found" = "$frog_bin/frog" ]; then ok "path-sh-login (sh -lc, the desktop session's login shell, finds frog)"
else fail path-sh-login "sh -lc does not find frog (got '$found'): ~/.profile does not add it"; fi
# What bash does for `ssh host <command>`: not interactive, not a login shell, yet it reads ~/.bashrc.
found="$(env -i HOME="$home" PATH="$BASE_PATH" TERM=dumb bash -c '. "$HOME/.bashrc"; command -v frog' 2>/dev/null | tail -n 1)"
if [ "$found" = "$frog_bin/frog" ]; then ok "path-ssh-command (bash -c reading ~/.bashrc, as for ssh host frog, finds frog)"
else fail path-ssh-command "a non-interactive bash that reads ~/.bashrc does not find frog (got '$found')"; fi
if command -v zsh >/dev/null 2>&1; then
    found="$(path_of zsh -c)"
    if [ "$found" = "$frog_bin/frog" ]; then ok "path-zsh (zsh -c finds frog)"
    else fail path-zsh "zsh -c does not find frog (got '$found')"; fi
else
    ok "path-zsh: skipped, zsh is not installed here"
fi
# Nothing twice: each startup file sources ~/.frog/env at most once, however many installs ran.
twice=""
for f in .profile .bashrc .bash_profile .bash_login .zshenv; do
    n="$(grep -c '\.frog/env' "$home/$f" 2>/dev/null || true)"
    [ "${n:-0}" -le 1 ] || twice="$twice $f($n)"
done
if [ -z "$twice" ]; then ok "path-once (no startup file names ~/.frog/env twice)"
else fail path-once "a startup file was written twice:$twice"; fi

# ───────────────────────────── 4. doctor ─────────────────────────────
if frog_in "$home" "$logs/doctor.log" doctor; then ok "doctor ($(grep -m1 -E 'Nothing is missing|missing' "$logs/doctor.log" | tr -s ' ' | cut -c1-60))"
else fail doctor "$(reason_of "$logs/doctor.log")"; fi

# ───────────────────────────── 5. a project: new, check, run, test, build ─────────────────────────────
hello="$projects/hello"
if frog_in "$projects" "$logs/new.log" new hello && [ -f "$hello/main.flet" ]; then ok "new (frog new hello in a path with a space and é)"
else fail new "$(reason_of "$logs/new.log")"; fi
if [ -d "$hello" ]; then
    if frog_in "$hello" "$logs/check.log" check; then ok check; else fail check "$(reason_of "$logs/check.log")"; fi
    if frog_in "$hello" "$logs/run.log" run && grep -q . "$logs/run.log"; then ok "run ($(head -n 1 "$logs/run.log" | cut -c1-40))"
    else fail run "$(reason_of "$logs/run.log")"; fi
    if frog_in "$hello" "$logs/test.log" test; then ok test; else fail test "$(reason_of "$logs/test.log")"; fi
    # What a newcomer types to build: `frog build`.
    if frog_in "$hello" "$logs/build.log" build; then ok "build (frog build)"
    else fail build "frog build exits $? in a new app project: $(reason_of "$logs/build.log" | cut -c1-120)"; fi
    if frog_in "$hello" "$logs/run-native.log" run --native && grep -q . "$logs/run-native.log"; then ok "build-native (frog run --native with $cc_found)"
    else fail build-native "$(reason_of "$logs/run-native.log")"; fi
    # The web build the installer names: the project into ../hello-web.
    if frog_in "$hello" "$logs/build-web.log" build --target web && [ -n "$(ls -A "$projects/hello-web" 2>/dev/null)" ]; then
        ok "build-web (frog build --target web wrote hello-web/)"
    else fail build-web "$(reason_of "$logs/build-web.log")"; fi
fi

# ───────────────────────────── 6. the same with no network ─────────────────────────────
if command -v unshare >/dev/null 2>&1 && unshare -rn true 2>/dev/null; then
    (cd "$projects" && unshare -rn env -i HOME="$home" PATH="$frog_bin:$BASE_PATH" TMPDIR="$home/tmp" LANG=C.UTF-8 TERM=dumb \
        sh -c 'frog new offline && cd offline && frog check && frog run && frog test') > "$logs/offline.log" 2>&1
    if [ $? -eq 0 ]; then ok "offline (new, check, run, test with no network)"
    else fail offline "$(reason_of "$logs/offline.log")"; fi
else
    ok "offline: skipped, unshare -rn is not allowed here"
fi

# ───────────────────────────── 7. a screen: .fletx and .moss ─────────────────────────────
# `frog new <name> --ui` (since 0.1.1): ui/app.fletx and its style ui/app.moss. The audit's first version looked
# for a template name in `frog help new` and missed the option.
windowed="$projects/windowed"
if frog_in "$projects" "$logs/new-ui.log" new windowed --ui && [ -f "$windowed/ui/app.fletx" ] && [ -f "$windowed/ui/app.moss" ]; then
    ok "screen-template (frog new --ui wrote ui/app.fletx and ui/app.moss)"
else fail screen-template "frog new --ui wrote no ui/app.fletx and ui/app.moss: $(reason_of "$logs/new-ui.log")"; fi
# Built as frog new prints it: the folder ui, into a page with its CSS.
if [ -d "$windowed/ui" ]; then
    if frog_in "$windowed" "$logs/screen-ui.log" build --target web ui -o out && [ -f "$windowed/out/app.html" ] && [ -f "$windowed/out/app.css" ]; then
        ok "screen-build-ui (frog build --target web ui -o out: app.html, app.css, app.js)"
    else fail screen-build-ui "$(reason_of "$logs/screen-ui.log")"; fi
fi

screen="$projects/screen"
frog_in "$projects" "$logs/new-screen.log" new screen
mkdir -p "$screen/site"
# Examples/Froglet/fletx/styles, as a newcomer would copy it from the guide.
cat > "$screen/site/app.fletx" <<'EOF'
include std.dom;
include "app.moss" as s;

export fun App(): Node {
    return <div class={s.card}>
        <span class={s.item}>Plain</span>
        <span class={s.item(selected: true)}>Selected</span>
        <span class={s.item(size: ItemSize.large)}>Large</span>
    </div>;
}
EOF
cat > "$screen/site/app.moss" <<'EOF'
tokens {
    color.text: #1b2130
    color.accent: #3d63dd
    color.panel: #ffffff
}

style card {
    display: flex
    direction: column
    gap: 6px
    padding: 12px
    radius: 8px
    background: color.panel
}

style item {
    padding: 4px 8px
    color: color.text
    variant selected {
        color: color.accent
        font-weight: 600
    }
    variant size: small | default medium | large {
        small { font-size: 11px }
        large { font-size: 15px }
    }
}
EOF
printf '<!doctype html>\n<html><head><title>screen</title></head><body>\n<script type="application/froglet" src="app.fletx"></script>\n</body></html>\n' > "$screen/site/index.html"

no_moss=no
# The file alone, as Docs/froglet/fletx.md says: "frog build of this file writes the page too".
if frog_in "$screen/site" "$logs/screen-file.log" build --target web app.fletx -o "$screen/web-file"; then
    if ls "$screen/web-file"/*.css >/dev/null 2>&1; then ok "screen-build-file (app.js and its CSS)"
    else fail screen-build-file "frog build --target web app.fletx exits 0 and writes $(ls "$screen/web-file" | tr '\n' ' ')with no CSS and no page: the .moss style is silently lost"; fi
else
    grep -q FLET1280 "$logs/screen-file.log" && no_moss=yes
    fail screen-build-file "$(reason_of "$logs/screen-file.log")"
fi
# The site: index.html names app.fletx.
if frog_in "$screen" "$logs/screen-site.log" build --target web site -o "$screen/web"; then
    if [ -f "$screen/web/app.css" ] && [ -f "$screen/web/app.html" ]; then ok "screen-build-site (app.html, app.css, app.js)"
    else fail screen-build-site "built, but app.css or app.html is missing: $(ls "$screen/web" | tr '\n' ' ')"; fi
else
    grep -q FLET1280 "$logs/screen-site.log" && no_moss=yes
    fail screen-build-site "$(reason_of "$logs/screen-site.log")"
fi
if [ $no_moss = yes ]; then
    if grep -qi moss "$logs/doctor.log"; then ok "doctor-moss (frog doctor names the missing MOSS provider)"
    else fail doctor-moss "this frog has no MOSS provider (FLET1280) and frog doctor says nothing about it"; fi
fi

# Rendered by a browser, when one is here.
if [ -z "$browser" ]; then
    for b in chromium chromium-browser google-chrome chrome-headless-shell; do
        command -v "$b" >/dev/null 2>&1 && { browser="$(command -v "$b")"; break; }
    done
fi
if [ -z "$browser" ]; then
    ok "screen-render: skipped, no headless Chromium (--browser <path>)"
elif [ -f "$screen/web/app.html" ]; then
    # The browser is a tool of this script, not of the newcomer: it keeps the caller's environment.
    HOME="$home" timeout 60 "$browser" --headless --no-sandbox --disable-gpu --allow-file-access-from-files \
        --user-data-dir="$home/tmp/browser" --virtual-time-budget=3000 --dump-dom "file://$screen/web/app.html" \
        > "$logs/render.html" 2> "$logs/render.err"
    if grep -q 'class="lf-' "$logs/render.html" && grep -q 'Selected</span>' "$logs/render.html"; then
        ok "screen-render (the page mounts App with its style classes)"
    else fail screen-render "the page does not mount App: $(reason_of "$logs/render.err")"; fi
else
    fail screen-render "no page to render"
fi

# ───────────────────────────── 8. what an agent finds ─────────────────────────────
if [ -d "$hello" ]; then
    instr=""
    for f in AGENTS.md CLAUDE.md .agents/skills/froglet/SKILL.md .claude/skills/froglet/SKILL.md; do
        [ -f "$hello/$f" ] && instr="$instr $f"
    done
    if [ -n "$instr" ]; then ok "agent-instructions (frog new wrote$instr)"
    else fail agent-instructions "frog new writes no AGENTS.md, CLAUDE.md nor skill: an agent started in the project is not told Froglet exists, nor where its text and examples are"; fi
    if [ -f "$hello/.mcp.json" ]; then ok "agent-mcp-entry (frog new wrote .mcp.json)"
    else fail agent-mcp-entry "frog new writes no .mcp.json: the MCP server is not registered"; fi

    # The manual step that writes them.
    if frog_in "$hello" "$logs/ai-skills.log" ai skills && [ -f "$hello/.mcp.json" ]; then
        ok "ai-skills (frog ai skills wrote $(cd "$hello" && ls -d .agents/skills/froglet/SKILL.md .mcp.json AGENTS.md CLAUDE.md .claude 2>/dev/null | tr '\n' ' ' | sed 's/ $//'))"
        skill="$hello/.agents/skills/froglet/SKILL.md"
        lacks=""
        grep -qi 'fletx' "$skill" || lacks="$lacks .fletx"
        grep -qi 'moss' "$skill" || lacks="$lacks MOSS"
        grep -qiE '(\.frog|share|/docs?/|https?://)[^ ]*(book|guide|spec|examples?|docs?)' "$skill" || lacks="$lacks a-path-to-the-text-and-examples"
        [ -f "$hello/AGENTS.md" ] || [ -f "$hello/CLAUDE.md" ] || [ -d "$hello/.claude/skills" ] || lacks="$lacks an-entry-Claude-Code-or-AGENTS.md-readers-load"
        if [ -z "$lacks" ]; then ok "ai-skills-content"
        else fail ai-skills-content "the skill lacks:$lacks"; fi
    else
        fail ai-skills "$(reason_of "$logs/ai-skills.log")"
    fi
    if [ -f "$hello/.mcp.json" ]; then
        req1='{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"first-use","version":"0"}}}'
        req2='{"jsonrpc":"2.0","method":"notifications/initialized"}'
        req3='{"jsonrpc":"2.0","id":2,"method":"tools/list"}'
        req4='{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"frog_check","arguments":{"path":"'"$screen"'/site/app.fletx"}}}'
        printf '%s\n%s\n%s\n%s\n' "$req1" "$req2" "$req3" "$req4" |
            (cd "$hello" && in_home timeout 120 "$frog_bin/frog" mcp) > "$logs/mcp.jsonl" 2> "$logs/mcp.err"
        tools="$(grep -o '"name":"frog_[a-z_]*"' "$logs/mcp.jsonl" | sort -u | wc -l)"
        if [ "$tools" -ge 1 ]; then ok "mcp-tools (frog mcp lists $tools tools)"
        else fail mcp-tools "frog mcp answered no tool list: $(reason_of "$logs/mcp.err")"; fi
        if grep '"id":3' "$logs/mcp.jsonl" | grep -q '"isError":true'; then
            fail mcp-check-fletx "frog_check refuses the screen: $(grep '"id":3' "$logs/mcp.jsonl" | grep -o '"text":"[^"]*' | head -n 1 | sed 's/"text":"//' | sed "s|$screen/||" | cut -c1-120)"
        elif grep -q '"id":3' "$logs/mcp.jsonl"; then ok "mcp-check-fletx (frog_check reads a .fletx file)"
        else fail mcp-check-fletx "no answer to frog_check"; fi
    fi
fi

# The language's text, starters, examples and lookup pack, on the disk after the install: ~/.frog/ai.
ai="$home/.frog/ai"
absent=""
for f in README.md text/froglet-rules.md text/froglet-examples.md text/interfaces.md starters/README.md \
    examples/site/README.md examples/site/ui/app.fletx examples/site/ui/app.moss; do
    [ -f "$ai/$f" ] || absent="$absent $f"
done
if [ -z "$absent" ]; then
    pack="no pack in this release"
    [ -d "$ai/pack" ] && pack="pack/ with $(find "$ai/pack" -type f | wc -l) files"
    ok "text-on-disk (~/.frog/ai: README.md, text/ $(find "$ai/text" -name '*.md' | wc -l) files, starters/ $(find "$ai/starters" -name README.md | wc -l) READMEs, examples/site, $pack)"
else
    fail text-on-disk "~/.frog/ai lacks:$absent: an agent offline has only the skill's summary"
fi
# The shipped screen, copied and built by the line `Run:` of its README, as an agent would.
if [ -f "$ai/examples/site/README.md" ]; then
    site="$projects/site"
    cp -R "$ai/examples/site" "$site"
    run_line="$(sed -n 's/^Run: //p' "$site/README.md" | head -n 1 | tr -d '\r')"
    if [ -n "$run_line" ] && (cd "$site" && in_home timeout 600 bash -c "$run_line") > "$logs/example-site.log" 2>&1 &&
        [ -f "$site/out/app.html" ] && [ -f "$site/out/app.css" ]; then
        ok "example-site ($run_line: app.html, app.css, app.js)"
    else fail example-site "'$run_line' in the shipped example: $(reason_of "$logs/example-site.log")"; fi
    if [ -n "$browser" ] && [ -f "$site/out/app.html" ]; then
        HOME="$home" timeout 60 "$browser" --headless --no-sandbox --disable-gpu --allow-file-access-from-files \
            --user-data-dir="$home/tmp/browser" --virtual-time-budget=3000 --dump-dom "file://$site/out/app.html" \
            > "$logs/render-example.html" 2> "$logs/render-example.err"
        if grep -q 'class="lf-' "$logs/render-example.html" && grep -q 'The frog hopped' "$logs/render-example.html"; then
            ok "example-render (the shipped screen mounts with its style classes)"
        else fail example-render "the shipped screen does not mount: $(reason_of "$logs/render-example.err")"; fi
    fi
fi

if [ "$keep" = yes ] || [ -z "$made_base" ]; then echo "home: $home (logs: $logs)"; fi
exit "$fails"
