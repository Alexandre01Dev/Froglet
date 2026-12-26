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
  // Only language references in this version's public guide are candidates.
  // An ordinary tab group (installation methods, platforms, etc.) stays local.
  var languageBar = document.querySelector("[data-doc-package]");
  var exampleGroups = [], publicLanguages = new Set();
  if (languageBar) {
    document.querySelectorAll('nav[aria-label="Documentation"] a[href]').forEach(function (link) {
      var match = /\/languages\/([a-zA-Z][a-zA-Z0-9._-]{0,72})$/.exec(link.pathname);
      if (match && link.origin === location.origin) publicLanguages.add(match[1]);
    });
  }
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
    if (!languageBar || buttons.length < 2) return;
    var ids = buttons.map(function (button) {
      var id = button.getAttribute("data-tab-language");
      return id === "flet" ? "froglet" : id;
    });
    if (new Set(ids).size !== ids.length || !ids.every(function (id, i) {
      return publicLanguages.has(id) && buttons[i].textContent.trim() === id;
    })) return;
    exampleGroups.push({ ids: ids, select: select });
  });

  // A bounded search, not a download of every language. A registry result
  // supplies links only. It never supplies code to execute or a new renderer.
  if (languageBar) (function (bar) {
    var input = bar.querySelector("input"), list = bar.querySelector("#language-results");
    var model = bar.querySelector("[data-language-row]"), status = bar.querySelector('[role="status"]');
    var links = bar.querySelector("[data-language-links]"), more = bar.querySelector("[data-language-more]");
    var guides = bar.querySelectorAll("[data-guide]");
    var name = bar.dataset.docPackage, version = bar.dataset.docVersion;
    var key = "frogpkg-examples:" + name + "@" + version;
    var labels = new Map([["froglet", "Froglet"], ["fletx", "Fletx"], ["moss", "Moss"], ["fgram", ".fgram"]]);
    var local = "/docs/" + name + "/" + version + "/";
    var selected = "froglet", timer, request, generation = 0, refresh = false;
    var catalogue = new Map(), pending = [], currentQuery = "", notice = "";
    function title(id) { return labels.get(id) || id; }
    function remember(root, owner, ids) {
      ids.forEach(function (id) {
        if (id.endsWith("-examples") && ids.has(id.slice(0, -9))) return;
        var path = root + "languages/" + id;
        catalogue.set(path, { id: id, path: path, owner: owner, local: root === local,
          examples: ids.has(id + "-examples") });
      });
    }
    function reset() {
      catalogue.clear();
      remember(local, name + " " + version, publicLanguages);
      guides.forEach(function (guide) {
        var id = guide.dataset.guide;
        if (!publicLanguages.has(id)) catalogue.set(id, { id: id, local: true, owner: "Built-in guide" });
      });
    }
    reset();
    function addLinks(parent, item) {
      if (!item.path) return;
      ["Reference", "Examples"].forEach(function (label) {
        if (label === "Examples" && !item.examples) return;
        var a = document.createElement("a");
        a.textContent = label;
        a.href = item.path + (label === "Examples" ? "-examples" : "");
        a.title = title(item.id) + " · " + item.owner;
        parent.appendChild(a);
      });
    }
    function show(id, item) {
      selected = id;
      input.value = title(id);
      links.replaceChildren();
      if (item) addLinks(links, item);
      guides.forEach(function (guide) {
        guide.hidden = guide.dataset.guide !== id || !!(item && item.path);
        if (guide.hidden) guide.open = false;
      });
      var kept = 0;
      exampleGroups.forEach(function (group) {
        var index = item && item.local ? group.ids.indexOf(id) : -1;
        if (index < 0) kept++;
        group.select(Math.max(0, index), false);
      });
      notice = id !== "froglet" && name && (!exampleGroups.length || kept === exampleGroups.length) ?
        "No translation on this page. Original examples are shown." :
        kept && id !== "froglet" ? kept + " shown in the original language" : "";
      status.textContent = notice;
    }
    function close(focus) {
      refresh = false;
      if (focus) input.focus();
      generation++;
      clearTimeout(timer);
      if (request) request.abort();
      pending = [];
      more.hidden = list.hidden = true;
      input.value = title(selected);
      status.textContent = notice;
    }
    function choose(item) {
      close(true);
      show(item.id, item);
      if (!item.path) guides.forEach(function (guide) { if (!guide.hidden) guide.open = true; });
      try { sessionStorage.setItem(key, item.local ? item.id : "froglet"); } catch (e) { /* optional */ }
    }
    function results(query, busy) {
      more.hidden = busy || !pending.length;
      // Replacing a focused row loses keyboard focus. Paint the batch when focus leaves the list.
      refresh = list.contains(document.activeElement);
      if (refresh) { status.textContent = ""; return; }
      var rows = Array.from(catalogue.values()).filter(function (item) {
        return title(item.id).toLowerCase().includes(query) || item.owner.toLowerCase().includes(query);
      });
      rows.sort(function (a, b) {
        function rank(x) {
          return (x.id.toLowerCase() === (query || "froglet") ? 0 : 4) + (x.local ? 0 : 2) + (x.examples ? 0 : 1);
        }
        return rank(a) - rank(b) || a.id.localeCompare(b.id);
      });
      list.replaceChildren();
      rows.slice(0, 8).forEach(function (item) {
        var row = model.cloneNode(true), button = row.querySelector("button");
        row.hidden = false;
        button.textContent = title(item.id);
        row.querySelector("span").textContent = item.owner;
        button.addEventListener("click", function () { choose(item); });
        addLinks(row, item);
        list.appendChild(row);
      });
      list.hidden = false;
      status.textContent = busy ? "Searching…" : !rows.length ? "No matching language. Try its package name." :
        rows.length > 8 ? "Showing eight results. Type more to narrow the search." : "";
    }
    function readGuide(hit, signal) {
      if (!/^[a-zA-Z0-9][a-zA-Z0-9._-]*$/.test(hit.name) || !/^[0-9][a-zA-Z0-9.+-]*$/.test(hit.version)) return;
      var root = "/docs/" + hit.name + "/" + hit.version + "/";
      if (root === local && publicLanguages.size) return;
      return fetch(root + "llms.txt", { mode: "same-origin", redirect: "error", signal: signal })
        .then(function (response) { return response.ok ? response.text() : ""; })
        .then(function (text) {
          if (signal.aborted || text.length > 262144) return;
          var ids = new Set(), prefix = "](" + root + "languages/";
          text.split("\n").forEach(function (line) {
            var start = line.lastIndexOf(prefix);
            if (!line.startsWith("- [") || start < 0 || !line.endsWith(".md)")) return;
            var id = line.slice(start + prefix.length, -4);
            if (/^[A-Za-z][A-Za-z0-9._-]{0,72}$/.test(id)) ids.add(id);
          });
          remember(root, hit.name + " " + hit.version, ids);
        }).catch(function () { /* no public guide */ });
    }
    function nextGuides(seq, signal) {
      var batch = pending.splice(0, 5);
      return Promise.all(batch.map(function (hit) { return readGuide(hit, signal); }))
        .then(function () { if (seq === generation) results(currentQuery, false); });
    }
    more.addEventListener("click", function () {
      if (!pending.length || !request) return;
      input.focus();
      if (!pending.length) return;
      results(currentQuery, true);
      nextGuides(generation, request.signal);
    });
    function search(query) {
      clearTimeout(timer);
      if (request) request.abort();
      var seq = ++generation;
      currentQuery = query;
      pending = [];
      var remote = window.fetch && window.AbortController && (query.length >= 2 || !publicLanguages.size);
      results(query, remote);
      if (!remote) return;
      timer = setTimeout(function () {
        request = new AbortController();
        var signal = request.signal;
        fetch("/v1/search?q=" + encodeURIComponent(query || "froglet"), { signal: signal, mode: "same-origin", redirect: "error" })
          .then(function (response) { return response.ok ? response.json() : []; })
          .then(function (hits) {
            if (seq !== generation || !Array.isArray(hits)) return;
            reset();
            pending = hits.slice(0, 50);
            if (name && !publicLanguages.size && !pending.some(function (hit) { return hit.name === name && hit.version === version; }))
              pending.unshift({ name: name, version: version });
            return nextGuides(seq, signal);
          }).catch(function () { if (seq === generation) results(query, false); });
      }, 240);
    }
    input.addEventListener("focus", function () { if (list.hidden) { input.select(); search(""); } });
    input.addEventListener("click", function () { if (list.hidden) { input.select(); search(""); } });
    input.addEventListener("input", function () { search(input.value.trim().toLowerCase()); });
    bar.addEventListener("focusin", function (event) {
      if (refresh && !list.contains(event.target)) results(currentQuery, false);
    });
    bar.addEventListener("keydown", function (event) {
      if (event.isComposing) return;
      if (event.key === "Escape") { event.preventDefault(); close(true); return; }
      if (list.hidden) return;
      var buttons = Array.from(list.querySelectorAll("button"));
      if (!buttons.length) return;
      if (event.target === input && event.key === "Enter") { event.preventDefault(); buttons[0].click(); }
      if (event.key === "ArrowDown" || event.key === "ArrowUp") {
        event.preventDefault();
        var pos = buttons.indexOf(event.target) + (event.key === "ArrowDown" ? 1 : -1);
        (pos < 0 ? input : buttons[Math.min(pos, buttons.length - 1)]).focus();
      }
    });
    bar.addEventListener("focusout", function (e) {
      if (!bar.contains(e.relatedTarget) && !list.hidden) close(false);
    });
    try {
      var saved = sessionStorage.getItem(key);
      if (publicLanguages.has(saved) || catalogue.has(saved)) selected = saved;
    } catch (e) { /* storage refused */ }
    show(selected, catalogue.get(local + "languages/" + selected) || catalogue.get(selected));
    bar.hidden = false;
    var nav = document.querySelector("[data-language-nav]");
    if (nav && publicLanguages.size > 12) nav.hidden = true;
  })(languageBar);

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
