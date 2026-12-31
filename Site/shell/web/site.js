// What moves in a page that is only read: the theme the reader chose, the section being read, the list of the pages, the
// language, and the way to the search. The build makes one script of this file, bloc.js and
// live.js, for every page (tools/shared.mjs).

// ---- The theme: "light", "dark", or none, which follows the reader's system. page.html has already put the kept choice on
// <html data-theme="…">, before anything was drawn; the style sheets know no other mark.
{
    const root = document.documentElement;
    const bars = [...document.querySelectorAll('meta[name="theme-color"]')].map((meta) => [meta, meta.media]);
    const kept = () => { try { return localStorage.getItem("theme") ?? "auto"; } catch { return "auto"; } };
    const show = (theme) => {
        if (theme === "auto") root.removeAttribute("data-theme");
        else root.setAttribute("data-theme", theme);
        // The browser's own bar: one <meta> for each theme, chosen by its media.
        for (const [meta, media] of bars) meta.media = theme === "auto" ? media : media.includes(theme) ? "all" : "not all";
        for (const button of document.querySelectorAll("[data-theme-choice]")) button.setAttribute("aria-pressed", String(button.dataset.themeChoice === theme));
    };
    show(root.getAttribute("data-theme") ?? "auto");
    for (const button of document.querySelectorAll("[data-theme-choice]")) {
        button.addEventListener("click", () => {
            const theme = button.dataset.themeChoice;
            show(theme);
            try {
                if (theme === "auto") localStorage.removeItem("theme");
                else localStorage.setItem("theme", theme);
            } catch { /* a browser that keeps nothing: the choice lasts as long as the page */ }
        });
    }
    // The button of the bar, or of the menu on a phone, turns the light into the dark, and back.
    for (const button of document.querySelectorAll("[data-theme-turn]")) button.addEventListener("click", () => {
        const now = root.getAttribute("data-theme") ?? (matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");
        document.querySelector(`[data-theme-choice="${now === "dark" ? "light" : "dark"}"]`)?.click();
    });
    // It was changed in another tab, or on the page one comes back from.
    addEventListener("storage", (event) => { if (event.key === "theme") show(kept()); });
    addEventListener("pageshow", (event) => { if (event.persisted) show(kept()); });
}

// ---- The language. A link of the menu leads to this page in another language, and to the same section of it. The choice
// is kept: page.html takes whoever opens the first page of the site to it. A reader who has chosen none, on a page that
// exists in their language, is told so once: nobody is sent anywhere.
{
    const here = document.documentElement.lang;
    const links = [...document.querySelectorAll("[data-languages] a[hreflang]")];
    const read = () => { try { return localStorage.getItem("language"); } catch { return null; } };
    const keep = (language) => { try { localStorage.setItem("language", language); } catch { /* it lasts as long as the page */ } };
    for (const link of links) {
        link.addEventListener("click", () => {
            keep(link.hreflang);
            link.hash = location.hash;
        });
    }
    const same = (one, other) => one.toLowerCase().split("-")[0] === other.toLowerCase().split("-")[0];
    const wanted = read() ? [read()] : [...navigator.languages];
    const first = wanted.find((language) => same(language, here) || links.some((link) => link.dataset.offer && same(language, link.hreflang)));
    const link = first && !same(first, here) && links.find((one) => one.dataset.offer && same(first, one.hreflang));
    if (link) {
        const offer = link.cloneNode();
        offer.className = "language-offer";
        offer.textContent = link.dataset.offer;
        offer.dir = "auto";
        offer.addEventListener("click", () => {
            keep(link.hreflang);
            offer.hash = location.hash;
        });
        document.querySelector("header").after(offer);
        // Whoever goes on reading here has answered.
        for (const other of document.querySelectorAll("a[href]")) if (other !== offer && !links.includes(other)) other.addEventListener("click", () => keep(here));
    }
}

// ---- A menu of the top bar closes when one clicks elsewhere, opens the other, or presses Escape.
{
    const menus = [...document.querySelectorAll("details[data-menu]")];
    const close = (except) => { for (const menu of menus) if (menu !== except) menu.open = false; };
    document.addEventListener("click", (event) => close(event.target.closest("details[data-menu]")));
    document.addEventListener("keydown", (event) => {
        const open = event.key === "Escape" && menus.find((menu) => menu.open);
        if (!open) return;
        open.open = false;
        open.querySelector("summary").focus();
    });
}

// ---- The stars of the repository, asked of GitHub at most once a day, when the page has nothing else to do: no cookie goes, nor the
// address of the page. From ten on, the number takes the place of the word; without an answer, the word stays.
{
    const places = [...document.querySelectorAll("[data-stars]")];
    const kept = () => { try { return JSON.parse(localStorage.getItem("github-stars")) ?? {}; } catch { return {}; } };
    const show = (count) => {
        if (!(count >= 10)) return;
        const write = (options) => new Intl.NumberFormat(document.documentElement.lang, options).format(count);
        for (const place of places) {
            place.textContent = write({ notation: "compact", maximumFractionDigits: 1 }).replace("K", "k");
            place.closest("a").setAttribute("aria-label", place.dataset.said.replace("{count}", write({})));
        }
    };
    const { count, at } = kept();
    show(count);
    const ask = async () => {
        let now = count;
        try {
            const answer = await fetch("https://api.github.com/repos/Alexandre01Dev/Froglet", { credentials: "omit", referrerPolicy: "no-referrer" });
            if (answer.ok) show(now = (await answer.json()).stargazers_count);
        } catch { /* no network, or a browser that refuses: tomorrow */ }
        try { localStorage.setItem("github-stars", JSON.stringify({ count: now, at: Date.now() })); } catch { /* asked again on the next page */ }
    };
    const later = () => (window.requestIdleCallback ? requestIdleCallback(ask, { timeout: 8000 }) : setTimeout(ask, 3000));
    if (places.length > 0 && !(Date.now() - at < 864e5)) { if (document.readyState === "complete") later(); else addEventListener("load", later, { once: true }); }
}

// ---- The search. Its script and its index come the first time one asks for it: "/", Cmd+K or Ctrl+K, a click on Search, an
// address that ends with ?q=. page.html writes on this script where they are.
{
    const { finder, index, root } = document.currentScript.dataset;
    const places = { index: new URL(index, document.baseURI).href, root };
    const load = () => import(new URL(finder, document.baseURI));
    const failed = (problem) => console.error("The search could not be loaded.", problem);
    const panel = [...document.querySelectorAll("[data-search]")].find((one) => !one.closest("dialog"));
    const link = document.querySelector("[data-search-open]");
    const open = () => {
        if (panel) panel.querySelector("input").focus();
        else load().then((program) => program.open(places)).catch((problem) => {
            failed(problem);
            if (link) location.href = link.href;
        });
    };
    link?.addEventListener("click", (event) => {
        // With a key held, or without its script, the link leads to the page of the search.
        if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        event.preventDefault();
        open();
    });
    for (const sign of ["pointerenter", "focus"]) link?.addEventListener(sign, () => load().then((program) => program.ready(places)).catch(() => {}), { once: true });
    document.addEventListener("keydown", (event) => {
        if (event.defaultPrevented || event.isComposing) return;
        // Where the letters are not Latin, the key is known by its place.
        const letter = /^[a-z]$/i.test(event.key) ? event.key.toLowerCase() : event.code === "KeyK" ? "k" : "";
        const typing = event.target.closest?.("input, textarea, select, [contenteditable], [role=textbox]");
        const slash = event.key === "/" && !typing && !event.metaKey && !event.ctrlKey && !event.altKey;
        if (!slash && !(letter === "k" && (event.metaKey || event.ctrlKey) && !event.shiftKey && !event.altKey)) return;
        event.preventDefault();
        open();
    });
    let question = new URL(location.href).searchParams.get("q");
    const lost = document.documentElement.hasAttribute("data-lost");
    if (lost && !question) {
        // On the error page, the end of the address that leads nowhere is the question: "/en/std/file-system.html".
        const names = decodeURI(location.pathname).split("/").map((name) => name.replace(/\.\w+$/, "")).filter((name) => !/^(index|404|[a-z]{2}(-[A-Za-z]+)?)?$/.test(name));
        question = (names.at(-1) ?? "").replace(/^\d+-/, "").replace(/[-_]+/g, " ");
    }
    if (panel) load().then((program) => program.inPage(panel, places, question ?? "", !lost)).catch(failed);
    else if (question) open();
}

// ---- The list of the pages. It opens where this page is; on a narrow screen a button shows it over the text.
{
    const rail = document.getElementById("pages"), button = document.querySelector("[data-rail-open]"), root = document.documentElement;
    const here = rail?.querySelector('[aria-current="page"]');
    const reach = () => { if (here) rail.scrollTop += here.getBoundingClientRect().top - rail.getBoundingClientRect().top - rail.clientHeight / 2; };
    reach();
    const show = (open) => {
        root.toggleAttribute("data-rail", open);
        button.setAttribute("aria-expanded", String(open));
        if (open) { reach(); (here ?? rail.querySelector("a, summary"))?.focus({ preventScroll: true }); } else button.focus({ preventScroll: true });
    };
    if (rail && button) {
        button.addEventListener("click", () => show(!root.hasAttribute("data-rail")));
        document.addEventListener("keydown", (event) => { if (event.key === "Escape" && root.hasAttribute("data-rail")) show(false); });
        document.addEventListener("click", (event) => { if (root.hasAttribute("data-rail") && !event.target.closest("#pages, [data-rail-open]")) show(false); });
    }
}

// ---- Reading: aria-current="location" on the link to the section one is in ([data-sections] is the list "On this page").
{
    const links = [...document.querySelectorAll('[data-sections] a[href^="#"]')];
    const sections = links.map((link) => document.getElementById(decodeURIComponent(link.hash.slice(1))));
    let waiting = false;
    let current = null;
    const read = () => {
        waiting = false;
        const page = document.documentElement;
        const room = page.offsetHeight - innerHeight;
        // The last section whose title has passed the first third of the window; the last of all at the end of the page.
        const at = room > 0 && scrollY >= room - 2 ? sections.length - 1 : sections.findLastIndex((section) => section && section.getBoundingClientRect().top < innerHeight / 3);
        if (links[at] === current) return;
        current?.removeAttribute("aria-current");
        current = links[at] ?? null;
        current?.setAttribute("aria-current", "location");
    };
    const later = () => {
        if (!waiting) requestAnimationFrame(read);
        waiting = true;
    };
    addEventListener("scroll", later, { passive: true });
    addEventListener("resize", later, { passive: true });
    later();
}
