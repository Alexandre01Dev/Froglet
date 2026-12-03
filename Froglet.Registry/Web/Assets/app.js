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
