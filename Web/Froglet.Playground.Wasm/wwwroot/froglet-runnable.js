// Runnable examples on a page (frogpkg's package pages and docs; usable by any docs site): every element marked
// data-froglet-run (with data-package and data-version) holds a <pre><code> example and a hidden .run-bar with a
// [data-run] button. This script reveals the bar; nothing else loads until the reader clicks Run. The click
// replaces the block with a sandboxed frame (runnable.html, no allow-same-origin: an opaque origin) and sends it
// the code. The frame runs it with the package plugged in; this page only ever reads a height back from it.
//
//   <script type="module" src="/run/froglet-runnable.js"></script>

const BASE = new URL(".", import.meta.url);
const MIN_HEIGHT = 160;
const MAX_HEIGHT = 1400;

function start(block) {
    const code = block.querySelector("pre code")?.textContent ?? "";
    const frame = document.createElement("iframe");
    frame.className = "runnable-frame";
    frame.setAttribute("sandbox", "allow-scripts");
    frame.setAttribute("referrerpolicy", "no-referrer");
    frame.setAttribute("allow", "");
    frame.title = `Runnable example of ${block.dataset.package} ${block.dataset.version}`;
    const url = new URL("runnable.html", BASE);
    url.hash = new URLSearchParams({ package: block.dataset.package ?? "", version: block.dataset.version ?? "" }).toString();
    frame.src = url.href;
    frame.style.height = `${MIN_HEIGHT}px`;

    function onMessage(event) {
        if (event.source !== frame.contentWindow) return;
        const data = event.data;
        if (!data || typeof data !== "object") return;
        if (data.type === "froglet-runnable-ready")
            frame.contentWindow.postMessage({ type: "froglet-runnable-source", source: code, autorun: true }, "*");
        else if (data.type === "froglet-runnable-height" && Number.isFinite(data.height))
            frame.style.height = `${Math.min(MAX_HEIGHT, Math.max(MIN_HEIGHT, Math.round(data.height)))}px`;
    }
    window.addEventListener("message", onMessage);
    block.replaceChildren(frame);
    frame.focus();
}

for (const block of document.querySelectorAll("[data-froglet-run]")) {
    const bar = block.querySelector(".run-bar");
    const button = block.querySelector("[data-run]");
    if (!bar || !button || !block.dataset.package || !block.dataset.version) continue;
    bar.hidden = false;
    button.addEventListener("click", () => start(block), { once: true });
}
