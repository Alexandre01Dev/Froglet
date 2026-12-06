// frogpkg: progressive enhancement only. Every page works without it. No HTML strings, no data turned into markup:
// the pages are drawn on the server (ui/*.fletx); this only makes their copy buttons copy, switches the theme, reveals
// the Run bars of runnable examples, takes "/" and Ctrl+K to the search field, and suggests packages under the search
// boxes.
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
    // A code block's own button copies the block's code (the button is inside the <pre>, after the <code>).
    var block = event.target instanceof Element ? event.target.closest("[data-copy-code]") : null;
    if (block) {
      event.preventDefault();
      event.stopPropagation();
      var pre = block.closest("pre");
      var code = pre ? pre.querySelector("code") : null;
      copy(code ? code.textContent || "" : "", block);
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
      var bar = block.querySelector("[data-run-bar]");
      if (!bar) return;
      bar.hidden = false;
      // The block's look follows (the code's lower corners square, a text cursor): data-ready, read by site.moss.
      block.setAttribute("data-ready", "");
      var button = bar.querySelector("[data-run]");
      // The real weight before the click: Run and Edit download the same thing (Froglet, once for every page of
      // the site); after that, both are free. froglet-runnable.js drops the sizes once it is loaded.
      var edit = bar.querySelector("[data-edit]");
      var note = bar.querySelector("[data-run-note]");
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
      if (!block || !block.querySelector("[data-run-bar]:not([hidden])")) return;
      var action = target.closest("[data-run]") ? "run" : target.closest("[data-edit]") ? "edit" :
        target.closest("pre") && !target.closest("button") && String(window.getSelection() || "") === "" ? "edit" : null;
      if (!action) return;
      module = module || import(runBase + "froglet-runnable.js");
      var point = { x: event.clientX, y: event.clientY };
      module.then(function (runnable) { runnable.activate(block, action, { base: runBase, frames: runFrames, point: point }); },
        function () { block.querySelector("[data-run-bar]").textContent = "The runner could not be loaded."; });
    });
  }

  // Tabs in a README or a guide (Docs/FROGDOC-MARKDOWN.md): the page stacks each tab under its label and hides the tab
  // list; here the list shows, one panel at a time (ARIA tabs: the arrows, Home and End move between tabs).
  document.querySelectorAll("[data-tabs]").forEach(function (group, g) {
    var list = group.querySelector("[data-tab-list]");
    var buttons = list ? Array.prototype.slice.call(list.querySelectorAll("[data-tab-button]")) : [];
    var panels = Array.prototype.filter.call(group.children, function (child) { return child.hasAttribute("data-tab"); });
    if (buttons.length === 0 || buttons.length !== panels.length) return;
    function select(index, focus) {
      buttons.forEach(function (button, i) {
        var on = i === index;
        button.setAttribute("aria-selected", on ? "true" : "false");
        button.tabIndex = on ? 0 : -1;
        panels[i].hidden = !on;
      });
      if (focus) buttons[index].focus();
    }
    buttons.forEach(function (button, i) {
      var id = "frog-tab-" + g + "-" + i;
      button.id = id;
      button.setAttribute("aria-controls", id + "-panel");
      panels[i].id = id + "-panel";
      panels[i].setAttribute("role", "tabpanel");
      panels[i].setAttribute("aria-labelledby", id);
      var label = panels[i].querySelector("[data-tab-label]");
      if (label) label.hidden = true;
      button.addEventListener("click", function () { select(i, false); });
      button.addEventListener("keydown", function (event) {
        var next = event.key === "ArrowRight" ? (i + 1) % buttons.length :
          event.key === "ArrowLeft" ? (i + buttons.length - 1) % buttons.length :
          event.key === "Home" ? 0 : event.key === "End" ? buttons.length - 1 : -1;
        if (next < 0) return;
        event.preventDefault();
        select(next, true);
      });
    });
    list.hidden = false;
    select(0, false);
  });

  // Suggestions under the search boxes. A box with data-suggest names its list (hidden; parts.fletx's SuggestList).
  // As the reader types, /search/suggest answers with the first packages the search page would list, and each becomes
  // a copy of the list's hidden model option (data-suggest-model) whose parts get their text as text and whose link is
  // built here from the name. The box becomes a combobox (ARIA 1.2): the arrows move through the options, Enter opens
  // the one reached (or, with none, submits the search as before), Escape closes the list, leaving the box takes it
  // away. Without this script, or without fetch, the boxes are the plain search forms they are in the page.
  if (window.fetch && window.AbortController) {
    document.querySelectorAll("input[data-suggest]").forEach(function (input) {
      var list = document.getElementById(input.getAttribute("data-suggest") || "");
      var model = list ? list.querySelector("[data-suggest-model]") : null;
      if (!model) return;
      input.setAttribute("role", "combobox");
      input.setAttribute("aria-autocomplete", "list");
      input.setAttribute("aria-controls", list.id);
      input.setAttribute("aria-expanded", "false");
      var timer = 0, pending = null, active = -1, shownFor = null;

      function options() { return list.querySelectorAll('[role="option"]'); }
      function open(yes) {
        list.hidden = !yes;
        input.setAttribute("aria-expanded", yes ? "true" : "false");
        if (!yes) choose(-1);
      }
      function choose(index) {
        var all = options();
        for (var i = 0; i < all.length; i++) all[i].setAttribute("aria-selected", i === index ? "true" : "false");
        active = index;
        if (index >= 0) {
          input.setAttribute("aria-activedescendant", all[index].id);
          all[index].scrollIntoView({ block: "nearest" });
        } else {
          input.removeAttribute("aria-activedescendant");
        }
      }
      function show(query, hits) {
        choose(-1);
        options().forEach(function (option) { option.remove(); });
        hits.forEach(function (hit, i) {
          if (!hit || typeof hit.name !== "string") return;
          var option = model.cloneNode(true);
          option.removeAttribute("data-suggest-model");
          option.hidden = false;
          option.setAttribute("role", "option");
          option.setAttribute("aria-selected", "false");
          option.id = list.id + "-" + i;
          option.querySelector("a").setAttribute("href", "/packages/" + encodeURIComponent(hit.name));
          option.querySelector("[data-name]").textContent = hit.name;
          option.querySelector("[data-version]").textContent = typeof hit.version === "string" ? hit.version : "";
          option.querySelector("[data-description]").textContent = typeof hit.description === "string" ? hit.description : "";
          list.appendChild(option);
        });
        shownFor = query;
        open(options().length > 0 && document.activeElement === input);
      }
      function ask() {
        var query = input.value.trim();
        if (query === shownFor) { open(options().length > 0); return; }
        if (pending) pending.abort();
        pending = null;
        if (query === "") { show(query, []); return; }
        var controller = pending = new AbortController();
        fetch("/search/suggest?q=" + encodeURIComponent(query), { signal: controller.signal, headers: { Accept: "application/json" } })
          .then(function (response) { return response.ok ? response.json() : null; })
          .then(function (answer) {
            // Only the answer to what the box holds now: an older one arriving late is dropped.
            if (pending === controller) pending = null;
            if (answer && answer.query === query && input.value.trim() === query && Array.isArray(answer.hits)) show(query, answer.hits);
          }, function () { /* aborted, offline: the form still searches */ });
      }

      input.addEventListener("input", function () {
        clearTimeout(timer);
        timer = setTimeout(ask, 120);
      });
      input.addEventListener("focus", function () {
        if (input.value.trim() === shownFor && options().length > 0) open(true);
      });
      input.addEventListener("blur", function () { open(false); });
      input.addEventListener("keydown", function (event) {
        var all = options();
        if (event.key === "ArrowDown" || event.key === "ArrowUp") {
          if (all.length === 0) return;
          event.preventDefault();
          if (list.hidden) open(true);
          var down = event.key === "ArrowDown";
          choose(down ? (active + 1) % all.length : (active <= 0 ? all.length - 1 : active - 1));
        } else if (event.key === "Enter" && !list.hidden && active >= 0) {
          event.preventDefault();
          window.location.assign(all[active].querySelector("a").getAttribute("href"));
        } else if (event.key === "Escape" && !list.hidden) {
          event.preventDefault();
          open(false);
        }
      });
      // A press on the list keeps the focus in the box (so the list stays up), and the link's own click follows it.
      list.addEventListener("mousedown", function (event) { event.preventDefault(); });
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
