// frogpkg: progressive enhancement only. Every page works without it. No HTML strings, no data turned into markup:
// elements are created and filled with textContent. Copy buttons, the theme toggle, the "/" and Ctrl+K shortcut.
(function () {
  "use strict";

  function copy(text, button) {
    function done() {
      button.setAttribute("data-copied", "");
      var label = button.getAttribute("aria-label");
      button.setAttribute("aria-label", "Copied");
      setTimeout(function () { button.removeAttribute("data-copied"); if (label) button.setAttribute("aria-label", label); }, 1500);
    }
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).then(done, function () {});
    }
  }

  document.addEventListener("click", function (event) {
    var target = event.target instanceof Element ? event.target.closest("[data-copy]") : null;
    if (target) {
      event.preventDefault();
      copy(target.getAttribute("data-copy") || "", target);
      return;
    }
    var toggle = event.target instanceof Element ? event.target.closest("[data-theme-toggle]") : null;
    if (toggle) {
      var root = document.documentElement;
      var dark = root.getAttribute("data-theme") === "dark" ||
        (!root.hasAttribute("data-theme") && window.matchMedia("(prefers-color-scheme: dark)").matches);
      var next = dark ? "light" : "dark";
      root.setAttribute("data-theme", next);
      try { localStorage.setItem("frogpkg-theme", next); } catch (e) { /* not kept: fine */ }
    }
  });

  // A copy button on every code block of the README and the docs.
  var icon = document.getElementById("icon-copy-template");
  document.querySelectorAll(".prose pre, .doc-content pre").forEach(function (pre) {
    var code = pre.querySelector("code") || pre;
    var button = document.createElement("button");
    button.type = "button";
    button.className = "btn btn-icon copy-code";
    button.setAttribute("aria-label", "Copy the code");
    if (icon && icon.content) button.appendChild(icon.content.cloneNode(true));
    else button.textContent = "Copy";
    button.addEventListener("click", function (event) {
      event.stopPropagation();
      copy(code.textContent || "", button);
    });
    pre.appendChild(button);
  });

  // Runnable examples: the page names the playground in <meta name="froglet-run"> and nothing of it is fetched until
  // the reader clicks Run, Edit or into the code. Then froglet-runnable.js is imported (once) and does the rest; its
  // frames come from the run origin (data-frames), never from this page's origin.
  var run = document.querySelector('meta[name="froglet-run"]');
  var runBase = run ? run.getAttribute("content") || "" : "";
  var runFrames = run ? run.getAttribute("data-frames") || "" : "";
  var framesOrigin = /^https?:\/\/[A-Za-z0-9.-]+(:[0-9]{1,5})?(?=\/run\/b\/[0-9a-f]{16}\/$)/.exec(runFrames);
  if (/^\/run\/b\/[0-9a-f]{16}\/$/.test(runBase) && framesOrigin && framesOrigin[0] !== location.origin) {
    var size = run.getAttribute("data-size");
    document.querySelectorAll("[data-froglet-run]").forEach(function (block) {
      var bar = block.querySelector(".run-bar");
      if (!bar) return;
      bar.hidden = false;
      var button = bar.querySelector("[data-run]");
      // The real weight before the click: Run and Edit download the same thing (Froglet, once for every page of
      // the site); after that, both are free. froglet-runnable.js drops the sizes once it is loaded.
      var edit = bar.querySelector("[data-edit]");
      var note = bar.querySelector(".muted");
      if (button && size) {
        button.textContent = "Run \u00b7 " + size;
        button.title = "The first run downloads Froglet (" + size + "), once for every page.";
      }
      if (edit && size) {
        edit.textContent = "Edit \u00b7 " + size;
        edit.title = "Editing downloads the same " + size + " as Run (shared): nothing more.";
      }
      if (note && size)
        note.textContent = "Runs in your browser, isolated from this site. Run or Edit downloads " + size +
          " once, shared by every page; nothing before.";
    });
    var module = null;
    document.addEventListener("click", function (event) {
      var target = event.target instanceof Element ? event.target : null;
      var block = target ? target.closest("[data-froglet-run]") : null;
      if (!block || !block.querySelector(".run-bar:not([hidden])")) return;
      var action = target.closest("[data-run]") ? "run" : target.closest("[data-edit]") ? "edit" :
        target.closest("pre") && !target.closest("button") && String(window.getSelection() || "") === "" ? "edit" : null;
      if (!action) return;
      module = module || import(runBase + "froglet-runnable.js");
      var point = { x: event.clientX, y: event.clientY };
      module.then(function (runnable) { runnable.activate(block, action, { base: runBase, frames: runFrames, point: point }); },
        function () { block.querySelector(".run-bar").textContent = "The runner could not be loaded."; });
    });
  }

  // "/" or Ctrl+K (Cmd+K) goes to the search field, unless one is typing already.
  document.addEventListener("keydown", function (event) {
    var typing = event.target instanceof Element && event.target.closest("input, textarea, select, [contenteditable]");
    var search = document.getElementById("site-search");
    if (!search) return;
    if ((event.key === "/" && !typing) || ((event.ctrlKey || event.metaKey) && (event.key === "k" || event.key === "K"))) {
      event.preventDefault();
      search.focus();
      search.select();
    }
  });
})();
