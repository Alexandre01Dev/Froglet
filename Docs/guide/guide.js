(() => {
  "use strict";

  const searchForm = document.querySelector(".search-form");
  const searchInput = document.getElementById("guide-search");
  const searchStatus = document.getElementById("search-status");
  const chapters = [...document.querySelectorAll("[data-chapter]")];
  const searchableBlocks = [...document.querySelectorAll(
    "main > header.guide-intro, main > section[data-chapter], main > footer.site-footer"
  )];
  const chapterLinks = new Map(
    [...document.querySelectorAll('.contents a[href^="#"]')]
      .map((link) => [link.getAttribute("href").slice(1), link])
  );

  // The language guide is still French; the pages written since (Debugging) are English. Each page's <html lang>
  // picks the strings this script shows.
  const english = document.documentElement.lang.startsWith("en");
  const strings = english
    ? {
      noMatch: "No section matches. Clear the search with Esc.",
      matches: (count) => `${count} matching section${count > 1 ? "s" : ""}.`,
      copy: "Copy", copyLabel: "Copy the code sample", copyTitle: "Copy the code",
      copied: "Copied", failed: "Failed",
      copiedStatus: "Code copied to the clipboard.",
      failedStatus: "This browser cannot copy; select the code by hand."
    }
    : {
      noMatch: "Aucun chapitre ne correspond. Effacez la recherche avec Échap.",
      matches: (count) => `${count} section${count > 1 ? "s" : ""} correspondante${count > 1 ? "s" : ""}.`,
      copy: "Copier", copyLabel: "Copier l’extrait de code", copyTitle: "Copier le code",
      copied: "Copié", failed: "Échec",
      copiedStatus: "Extrait copié dans le presse-papiers.",
      failedStatus: "Copie impossible dans ce navigateur ; sélectionnez le code manuellement."
    };

  searchForm.addEventListener("submit", (event) => event.preventDefault());

  function filterGuide() {
    const query = searchInput.value.trim().toLocaleLowerCase("fr");
    let matches = 0;
    const matchingBlocks = new Set();

    for (const block of searchableBlocks) {
      const match = !query || block.textContent.toLocaleLowerCase("fr").includes(query);
      block.hidden = !match;
      if (match) {
        matches++;
        matchingBlocks.add(block);
      }
    }

    for (const chapter of chapters) {
      const link = chapterLinks.get(chapter.id);
      if (link) link.hidden = Boolean(query) && !matchingBlocks.has(chapter);
    }

    if (!query) {
      searchStatus.textContent = "";
    } else if (matches === 0) {
      searchStatus.textContent = strings.noMatch;
    } else {
      searchStatus.textContent = strings.matches(matches);
    }
  }

  searchInput.addEventListener("input", filterGuide);

  document.addEventListener("keydown", (event) => {
    const target = event.target;
    const isEditing = target instanceof HTMLElement && (
      target.isContentEditable ||
      target.matches("input, textarea, select")
    );

    if (event.key === "/" && !isEditing && !event.altKey && !event.ctrlKey && !event.metaKey) {
      event.preventDefault();
      searchInput.focus();
      return;
    }

    if (event.key === "Escape" && target === searchInput) {
      searchInput.value = "";
      filterGuide();
      searchInput.blur();
    }
  });

  function fallbackCopy(text) {
    try {
      return legacyCopy(text);
    } catch {
      return false;
    }
  }

  function legacyCopy(text) {
    const field = document.createElement("textarea");
    field.value = text;
    field.setAttribute("readonly", "");
    field.setAttribute("aria-hidden", "true");
    field.style.position = "fixed";
    field.style.inset = "0 auto auto 0";
    field.style.width = "1px";
    field.style.height = "1px";
    field.style.opacity = "0";
    document.body.append(field);
    field.select();
    field.setSelectionRange(0, field.value.length);

    let copied = false;
    try {
      copied = typeof document.execCommand === "function" && document.execCommand("copy");
    } finally {
      field.remove();
    }
    return copied;
  }

  for (const code of document.querySelectorAll("pre > code")) {
    const pre = code.parentElement;
    const wrapper = document.createElement("div");
    wrapper.className = "code-wrap";
    pre.before(wrapper);
    wrapper.append(pre);

    const button = document.createElement("button");
    button.className = "copy-code";
    button.type = "button";
    button.textContent = strings.copy;
    button.setAttribute("aria-label", strings.copyLabel);
    button.title = strings.copyTitle;
    wrapper.append(button);

    button.addEventListener("click", async () => {
      const text = code.textContent.replace(/\n$/u, "");
      let copied = false;

      if (navigator.clipboard && typeof navigator.clipboard.writeText === "function") {
        try {
          await navigator.clipboard.writeText(text);
          copied = true;
        } catch {
          copied = fallbackCopy(text);
        }
      } else {
        copied = fallbackCopy(text);
      }

      button.textContent = copied ? strings.copied : strings.failed;
      searchStatus.textContent = copied
        ? strings.copiedStatus
        : strings.failedStatus;
      window.setTimeout(() => {
        button.textContent = strings.copy;
        if (searchInput.value.trim()) {
          filterGuide();
        } else {
          searchStatus.textContent = "";
        }
      }, 1800);
    });
  }
})();
