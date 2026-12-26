#!/usr/bin/env bash
# bash Tools/FrogCliSelfHost/tests/ScreenCss.sh <native frog> <empty folder> <Chrome or Chromium>
set -eu
root=$(cd "$(dirname "$0")/../../.." && pwd)
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
mkdir -p "$2/home"
work=$(cd "$2" && pwd)
chrome=$3
export HOME="$work/home" TMPDIR="$work/home" USERPROFILE="$work/home" CFFIXED_USER_HOME="$work/home" FROG_REPO_ROOT="$root"
cd "$work"
cp "$root/Examples/Froglet/include_css/"{good.fletx,app.css} .
cat > toggle.fletx <<'FLET'
include std.dom;
include "app.css" as css;
include "app.css" as other;
export fun App(): Node {
    state active = true;
    return <div class={other.card}>
        <span data-id="keep" class={if (active) css.badge(strong: true, tone: BadgeTone.green) else css.badge()}
              onClick={fun(e: Event) { active = !active; }}>Ready</span>
    </div>;
}
FLET
for page in good toggle; do
    "$frog" build --target web "$page.fletx" -o "$page"
    cmp app.css "$page/$page.css"
    cp "$page/$page.html" "$page/probe.html"
    cat >> "$page/probe.html" <<'HTML'
<script>
window.onload = async () => {
    const badge = document.querySelector('.card > span');
    const applied = () => badge.className === 'badge strong' && badge.dataset.tone === 'green' &&
        getComputedStyle(badge).color === 'rgb(0, 128, 0)' && getComputedStyle(badge).fontWeight === '700';
    if (document.styleSheets.length !== 1 || badge.textContent !== 'Ready' || !applied()) return;
    if (badge.hasAttribute('data-id')) {
        badge.click();
        await new Promise(done => setTimeout(done, 50));
        if (badge.className !== 'badge' || badge.hasAttribute('data-tone') || badge.dataset.id !== 'keep') return;
        badge.click();
        await new Promise(done => setTimeout(done, 50));
        if (!applied()) return;
    }
    document.title = 'PASS';
};
</script>
HTML
    "$chrome" --headless --disable-background-networking --disable-component-update --no-first-run --disable-gpu \
        --user-data-dir="$work/profile" --allow-file-access-from-files --virtual-time-budget=1000 \
        --dump-dom "file://$work/$page/probe.html" > "$page/dom.html" 2> "$page/chrome.log" || {
        # Some headless macOS builds time out on shutdown after writing the complete DOM.
        grep -q '^Teardown watchdog expired;' "$page/chrome.log" || { cat "$page/chrome.log" >&2; exit 1; }
        echo "Warning: Chrome timed out during shutdown; checking its DOM dump." >&2
    }
    grep -q '<title>PASS</title>' "$page/dom.html"
    echo "PASS: $page applies the included CSS and its choices"
done
