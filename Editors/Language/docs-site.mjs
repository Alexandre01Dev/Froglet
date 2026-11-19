// Generates an index of Froglet syntax and native-interface metadata for the reference site.
//
// This page consumes `froglet-language.json` and the selected `.fleti` interfaces. It is a
// metadata view for readers and editor tooling, not a complete compiler inventory or a semantic
// conformance proof: `--check` compares generated outputs with these metadata inputs only.
// Runtime availability and implemented behavior must be checked against code, tests, and
// `FROGLET_DELIVERED_FEATURES.md`.
//
// Explanatory prose lives in the hand-written French guide and the source documents. It cannot be
// safely inferred from a symbol table.
//
// The output is a single self-contained file: no CDN, no fonts, no scripts from anywhere. It
// opens from disk, from a file:// URL, or from any static host, and it works offline.

/** Escapes text for HTML body content. */
function escapeHtml(value) {
  return String(value ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;");
}

/** A stable, readable anchor for a symbol name. */
function slug(value) {
  return String(value)
    .normalize("NFD")
    .replace(/[̀-ͯ]/gu, "")
    .toLowerCase()
    .replace(/[^a-z0-9]+/gu, "-")
    .replace(/(^-|-$)/gu, "");
}

/** Sorts by name so the generated file is byte-stable across runs. */
function byName(left, right) {
  return String(left).localeCompare(String(right), "en");
}

function badge(label, tone) {
  return `<span class="badge badge-${tone}">${escapeHtml(label)}</span>`;
}

/** Real-time and allocation metadata, which is the engine-specific part that matters. */
function safetyBadges(symbol) {
  const badges = [];
  if (symbol.realTimeSafe === true || symbol.realTime === true) {
    badges.push(badge("temps réel", "safe"));
  } else if (symbol.realTimeSafe === false || symbol.realTime === false) {
    badges.push(badge("hors temps réel", "warn"));
  }
  if (symbol.mayAllocate === false) {
    badges.push(badge("sans allocation", "safe"));
  } else if (symbol.mayAllocate === true) {
    badges.push(badge("peut allouer", "muted"));
  }
  if (symbol.isVariadic) {
    badges.push(badge("variadique", "muted"));
  }
  return badges.join("");
}

function parameterTable(parameters) {
  if (!parameters || parameters.length === 0) {
    return "";
  }

  const rows = parameters.map((parameter) => `
          <tr>
            <td><code>${escapeHtml(parameter.name)}</code>${parameter.optional ? ' <span class="optional">optionnel</span>' : ""}</td>
            <td><code class="type">${escapeHtml(parameter.type)}</code></td>
            <td>${escapeHtml(parameter.description ?? "")}</td>
          </tr>`).join("");

  return `
        <table class="params">
          <thead><tr><th>Paramètre</th><th>Type</th><th>Rôle</th></tr></thead>
          <tbody>${rows}
          </tbody>
        </table>`;
}

/** One documented symbol: signature, badges, parameters, prose. */
function symbolCard(symbol, { anchorPrefix, signature, subtitle }) {
  const anchor = `${anchorPrefix}-${slug(symbol.name)}`;
  return `
      <article class="symbol" id="${anchor}" data-search="${escapeHtml(
    `${symbol.name} ${signature} ${symbol.documentation ?? ""}`.toLowerCase())}">
        <header>
          <h3><a class="anchor" href="#${anchor}">${escapeHtml(symbol.name)}</a></h3>
          ${subtitle ? `<span class="subtitle">${escapeHtml(subtitle)}</span>` : ""}
          <div class="badges">${safetyBadges(symbol)}</div>
        </header>
        <pre class="signature"><code>${escapeHtml(signature)}</code></pre>
        ${symbol.documentation ? `<p class="doc">${escapeHtml(symbol.documentation)}</p>` : ""}
        ${parameterTable(symbol.parameters)}
      </article>`;
}

function keywordSection(metadata) {
  const labels = {
    declaration: "Déclaration",
    control: "Contrôle de flux",
    context: "Contexte",
    literals: "Littéraux",
  };

  const groups = Object.entries(metadata.keywords)
    .sort(([left], [right]) => byName(left, right))
    .map(([category, words]) => `
        <div class="group">
          <h3>${escapeHtml(labels[category] ?? category)}</h3>
          <div class="chips">${[...words].sort(byName)
            .map((word) => `<code class="chip" data-search="${escapeHtml(word.toLowerCase())}">${escapeHtml(word)}</code>`)
            .join("")}</div>
        </div>`).join("");

  const future = [...(metadata.futureKeywords ?? [])].sort(byName)
    .map((word) => `<code class="chip chip-muted" data-search="${escapeHtml(word.toLowerCase())}">${escapeHtml(word)}</code>`)
    .join("");

  return `
    <section id="mots-cles">
      <h2>Mots-clés</h2>
      <p class="lead">Les mots réservés répertoriés dans les métadonnées de langage consommées par les éditeurs.</p>
      ${groups}
      ${future ? `
        <div class="group">
          <h3>Réservés pour plus tard</h3>
          <p class="note">Ces mots sont réservés par la spécification mais <strong>ne sont pas
          encore implémentés</strong>. Les utiliser comme identifiants est possible aujourd'hui
          et cassera demain.</p>
          <div class="chips">${future}</div>
        </div>` : ""}
    </section>`;
}

function operatorSection(metadata) {
  const labels = {
    assignment: "Affectation",
    unary: "Unaires",
    binary: "Binaires",
    range: "Intervalles",
  };

  const groups = Object.entries(metadata.operators)
    .sort(([left], [right]) => byName(left, right))
    .map(([category, symbols]) => `
        <div class="group">
          <h3>${escapeHtml(labels[category] ?? category)}</h3>
          <div class="chips">${[...symbols].sort(byName)
            .map((symbol) => `<code class="chip" data-search="${escapeHtml(String(symbol).toLowerCase())}">${escapeHtml(symbol)}</code>`)
            .join("")}</div>
        </div>`).join("");

  return `
    <section id="operateurs">
      <h2>Opérateurs et ponctuation</h2>
      ${groups}
      <div class="group">
        <h3>Ponctuation</h3>
        <div class="chips">${[...metadata.punctuation].sort(byName)
          .map((symbol) => `<code class="chip" data-search="${escapeHtml(String(symbol).toLowerCase())}">${escapeHtml(symbol)}</code>`)
          .join("")}</div>
      </div>
    </section>`;
}

function typeSection(metadata) {
  const cards = [...metadata.types].sort((left, right) => byName(left.name, right.name))
    .map((type) => `
        <article class="symbol compact" id="type-${slug(type.name)}"
                 data-search="${escapeHtml(`${type.name} ${type.documentation ?? ""}`.toLowerCase())}">
          <header>
            <h3><a class="anchor" href="#type-${slug(type.name)}">${escapeHtml(type.name)}</a></h3>
            <div class="badges">${badge(type.kind === "native" ? "natif" : "intégré", "muted")}</div>
          </header>
          ${type.documentation ? `<p class="doc">${escapeHtml(type.documentation)}</p>` : ""}
        </article>`).join("");

  return `
    <section id="types">
      <h2>Types</h2>
      <p class="lead">Froglet est à typage graduel : les annotations sont facultatives et
      vérifiées statiquement dès qu'il y a assez d'information.</p>
      <div class="grid">${cards}</div>
    </section>`;
}

function nativeApiSection(metadata) {
  const byModule = new Map();
  for (const symbol of metadata.nativeSymbols) {
    if (!byModule.has(symbol.module)) {
      byModule.set(symbol.module, []);
    }
    byModule.get(symbol.module).push(symbol);
  }

  const modules = [...byModule.entries()].sort(([left], [right]) => byName(left, right))
    .map(([module, symbols]) => `
      <div class="module">
        <h3 id="module-${slug(module)}">Module <code>${escapeHtml(module)}</code>
          <span class="count">${symbols.length}</span></h3>
        ${[...symbols].sort((left, right) => byName(left.name, right.name))
          .map((symbol) => symbolCard(symbol, {
            anchorPrefix: "fn",
            signature: symbol.signature,
            subtitle: symbol.returnType ? `→ ${symbol.returnType}` : "",
          })).join("")}
      </div>`).join("");

  return `
    <section id="api-native">
      <h2>API native</h2>
      <p class="lead">Les déclarations d'API native présentes dans les métadonnées et interfaces
      <code>.fleti</code> sélectionnées. Elles décrivent des contrats source-visibles ; leur présence
      ne prouve ni disponibilité dans chaque hôte ni conformité de toute la sémantique du compilateur.</p>
      ${modules}
    </section>`;
}

function typeMemberSection(metadata) {
  const byType = new Map();
  for (const member of metadata.typeMembers) {
    if (!byType.has(member.type)) {
      byType.set(member.type, []);
    }
    byType.get(member.type).push(member);
  }

  const types = [...byType.entries()].sort(([left], [right]) => byName(left, right))
    .map(([type, members]) => `
      <div class="module">
        <h3 id="membres-${slug(type)}"><code>${escapeHtml(type)}</code>
          <span class="count">${members.length}</span></h3>
        ${[...members].sort((left, right) => byName(left.name, right.name))
          .map((member) => symbolCard(member, {
            anchorPrefix: `m-${slug(type)}`,
            signature: member.signature,
            subtitle: member.kind === "property" ? "propriété" : "méthode",
          })).join("")}
      </div>`).join("");

  return `
    <section id="membres">
      <h2>Membres de types</h2>
      ${types}
    </section>`;
}

function eventSection(metadata) {
  const cards = [...metadata.eventSymbols].sort((left, right) => byName(left.name, right.name))
    .map((event) => symbolCard(event, {
      anchorPrefix: "ev",
      signature: `on ${event.signature}`,
      subtitle: "",
    })).join("");

  return `
    <section id="evenements">
      <h2>Événements</h2>
      <p class="lead">Déclarés avec <code>on</code>. L'hôte les émet ; le script y réagit.</p>
      ${cards}
    </section>`;
}

function snippetSection(metadata) {
  const cards = [...metadata.snippets].sort((left, right) => byName(left.label, right.label))
    .map((snippet) => {
      // Editor placeholders are noise on a page; the shape of the construct is the point.
      const body = String(snippet.insertText)
        .replace(/\$\{\d+:([^}]*)\}/gu, "$1")
        .replace(/\$\{\d+\}/gu, "")
        .replace(/\$\d+/gu, "");

      return `
        <article class="symbol" id="snip-${slug(snippet.label)}"
                 data-search="${escapeHtml(`${snippet.label} ${snippet.detail ?? ""}`.toLowerCase())}">
          <header>
            <h3><a class="anchor" href="#snip-${slug(snippet.label)}">${escapeHtml(snippet.label)}</a></h3>
            ${snippet.detail ? `<span class="subtitle">${escapeHtml(snippet.detail)}</span>` : ""}
          </header>
          <pre class="signature"><code>${escapeHtml(body.trimEnd())}</code></pre>
        </article>`;
    }).join("");

  return `
    <section id="extraits">
      <h2>Extraits</h2>
      <p class="lead">Les constructions du langage, telles que les éditeurs les proposent.</p>
      <div class="grid">${cards}</div>
    </section>`;
}

function diagnosticSection(metadata) {
  const rows = [...metadata.diagnostics].sort((left, right) => byName(left.code, right.code))
    .map((diagnostic) => `
          <tr id="diag-${slug(diagnostic.code)}"
              data-search="${escapeHtml(`${diagnostic.code} ${diagnostic.summary}`.toLowerCase())}">
            <td><code><a class="anchor" href="#diag-${slug(diagnostic.code)}">${escapeHtml(diagnostic.code)}</a></code></td>
            <td>${escapeHtml(diagnostic.summary)}</td>
          </tr>`).join("");

  return `
    <section id="diagnostics">
      <h2>Diagnostics</h2>
      <p class="lead">Codes répertoriés dans les métadonnées consommées par les éditeurs — liste
      partielle, et non inventaire exhaustif du compilateur. L'inventaire livré et les tests font foi.</p>
      <table class="diagnostics">
        <thead><tr><th>Code</th><th>Signification</th></tr></thead>
        <tbody>${rows}
        </tbody>
      </table>
    </section>`;
}

function overviewSection(metadata, counts) {
  const cards = [
    ["Mots-clés indexés", counts.keywords, "#mots-cles"],
    ["Types indexés ici", counts.types, "#types"],
    ["Fonctions natives indexées", counts.natives, "#api-native"],
    ["Membres de types indexés", counts.members, "#membres"],
    ["Événements indexés", counts.events, "#evenements"],
    ["Diagnostics listés ici", counts.diagnostics, "#diagnostics"],
  ].map(([label, value, href]) => `
        <a class="stat" href="${href}">
          <span class="stat-value">${value}</span>
          <span class="stat-label">${escapeHtml(label)}</span>
        </a>`).join("");

  return `
    <section id="apercu">
      <h2>Aperçu</h2>
      <div class="stats">${cards}</div>
      <div class="callout">
        <h3>Un index de métadonnées, pas un oracle du compilateur</h3>
        <p>Cette page est générée depuis <code>Editors/Language/froglet-language.json</code> et les
        interfaces <code>.fleti</code> sélectionnées. <code>node Editors/Language/generate.mjs --check</code>
        vérifie seulement que les fichiers générés correspondent à ces entrées ; il ne teste pas la
        conformité sémantique du compilateur ni l'exhaustivité de l'inventaire.</p>
        <p class="note">Les ${counts.types} types et ${counts.diagnostics} diagnostics affichés sont les entrées de ces métadonnées,
        pas le total livré : des types d'unités et les diagnostics <code>FLET27xx</code> et
        <code>FLET1801</code> n'y figurent pas. Version d'index :
        <code>${escapeHtml(metadata.languageVersion)}</code> · schéma
        <code>${escapeHtml(String(metadata.schemaVersion))}</code></p>
      </div>
      <div class="callout callout-prose">
        <h3>Guide et état des fonctionnalités</h3>
        <p>Les explications de syntaxe et les exemples sont dans le guide en français. Pour savoir si
        une capacité est réellement livrée, consultez d'abord l'inventaire positif et les tests ; la
        spécification peut décrire du travail futur.</p>
        <ul>
          <li><a href="guide/index.html">Guide Froglet — explications, exemples et état actuel</a></li>
          <li><a href="../FROGLET_DELIVERED_FEATURES.md"><code>FROGLET_DELIVERED_FEATURES.md</code> — état livré</a></li>
          <li><a href="../FROGLET_SPEC.md"><code>FROGLET_SPEC.md</code> — conception, parfois prospective</a></li>
        </ul>
      </div>
    </section>`;
}

/**
 * A frog drawn in vector form.
 *
 * The engine's PNG icon is 153 KB, and a data URI of it appears twice in the page — as the
 * favicon and as the wordmark — which made three quarters of the file an icon. This is a few
 * hundred bytes, stays sharp at any size, and inherits the page's accent colour.
 */
const FROG_SVG = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32" fill="none">'
  + '<ellipse cx="16" cy="20" rx="12" ry="9" fill="#3fa46a"/>'
  + '<circle cx="9" cy="10" r="5" fill="#4cb87b"/><circle cx="23" cy="10" r="5" fill="#4cb87b"/>'
  + '<circle cx="9" cy="10" r="2.4" fill="#10241a"/><circle cx="23" cy="10" r="2.4" fill="#10241a"/>'
  + '<circle cx="9.9" cy="9.1" r="0.9" fill="#ffffff"/><circle cx="23.9" cy="9.1" r="0.9" fill="#ffffff"/>'
  + '<path d="M9 21q7 5 14 0" stroke="#10241a" stroke-width="1.8" stroke-linecap="round"/>'
  + '</svg>';

/**
 * Builds the single-file reference site.
 *
 * @param {object} metadata Enriched language metadata.
 * @returns {string} A complete HTML document.
 */
export function generateDocumentationSite(metadata) {
  const counts = {
    keywords: Object.values(metadata.keywords).reduce((total, words) => total + words.length, 0),
    types: metadata.types.length,
    natives: metadata.nativeSymbols.length,
    members: metadata.typeMembers.length,
    events: metadata.eventSymbols.length,
    diagnostics: metadata.diagnostics.length,
  };

  const icon = `data:image/svg+xml,${encodeURIComponent(FROG_SVG)}`;

  const navigation = [
    ["#apercu", "Aperçu"],
    ["#mots-cles", "Mots-clés"],
    ["#operateurs", "Opérateurs"],
    ["#types", "Types"],
    ["#api-native", "API native"],
    ["#membres", "Membres de types"],
    ["#evenements", "Événements"],
    ["#extraits", "Extraits"],
    ["#diagnostics", "Diagnostics"],
  ].map(([href, label]) => `<a href="${href}">${escapeHtml(label)}</a>`).join("");

  return `<!doctype html>
<html lang="fr">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Froglet — référence du langage</title>
<meta name="description" content="Référence générée du langage Froglet : mots-clés, types, API native, événements et diagnostics.">
<link rel="icon" href="${icon}">
<style>
:root {
  color-scheme: light dark;
  --bg: #ffffff; --bg-soft: #f6f7f9; --bg-code: #f2f3f5;
  --fg: #1c1e21; --fg-muted: #5c6169; --line: #e3e5e8;
  --accent: #1f7a4d; --accent-soft: #e6f4ec;
  --warn: #9a5b00; --warn-soft: #fdf2e0;
  --radius: 10px;
}
@media (prefers-color-scheme: dark) {
  :root {
    --bg: #16181d; --bg-soft: #1d2026; --bg-code: #22262e;
    --fg: #e8eaed; --fg-muted: #9aa1ac; --line: #2c313a;
    --accent: #5fd39a; --accent-soft: #1b3a2b;
    --warn: #e0a561; --warn-soft: #3a2d18;
  }
}
:root[data-theme="light"] {
  --bg: #ffffff; --bg-soft: #f6f7f9; --bg-code: #f2f3f5;
  --fg: #1c1e21; --fg-muted: #5c6169; --line: #e3e5e8;
  --accent: #1f7a4d; --accent-soft: #e6f4ec;
  --warn: #9a5b00; --warn-soft: #fdf2e0;
}
:root[data-theme="dark"] {
  --bg: #16181d; --bg-soft: #1d2026; --bg-code: #22262e;
  --fg: #e8eaed; --fg-muted: #9aa1ac; --line: #2c313a;
  --accent: #5fd39a; --accent-soft: #1b3a2b;
  --warn: #e0a561; --warn-soft: #3a2d18;
}
* { box-sizing: border-box; }
body {
  margin: 0; background: var(--bg); color: var(--fg);
  font: 15px/1.6 ui-sans-serif, system-ui, -apple-system, "Segoe UI", Roboto, sans-serif;
}
code, pre { font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; }
a { color: var(--accent); }
.layout { display: grid; grid-template-columns: 250px minmax(0, 1fr); gap: 40px; max-width: 1180px; margin: 0 auto; padding: 0 24px; }
aside { position: sticky; top: 0; align-self: start; height: 100vh; padding: 28px 0; overflow-y: auto; }
.brand { display: flex; align-items: center; gap: 10px; font-weight: 650; font-size: 17px; margin-bottom: 4px; }
.brand svg { width: 26px; height: 26px; flex: none; }
.brand-sub { color: var(--fg-muted); font-size: 13px; margin: 0 0 20px 36px; }
nav { display: flex; flex-direction: column; gap: 2px; }
nav a { padding: 6px 10px; border-radius: 7px; text-decoration: none; color: var(--fg); font-size: 14px; }
nav a:hover { background: var(--bg-soft); }
nav a.active { background: var(--accent-soft); color: var(--accent); font-weight: 600; }
main { padding: 28px 0 90px; min-width: 0; }
.topbar { display: flex; gap: 12px; align-items: center; position: sticky; top: 0; z-index: 5;
  background: var(--bg); padding: 14px 0; border-bottom: 1px solid var(--line); margin-bottom: 26px; }
#search { flex: 1; padding: 10px 13px; border: 1px solid var(--line); border-radius: var(--radius);
  background: var(--bg-soft); color: var(--fg); font-size: 14px; }
#search:focus { outline: 2px solid var(--accent); outline-offset: -1px; }
#theme { border: 1px solid var(--line); background: var(--bg-soft); color: var(--fg);
  border-radius: var(--radius); padding: 9px 13px; cursor: pointer; font-size: 14px; }
h1 { font-size: 30px; margin: 0 0 6px; letter-spacing: -0.02em; }
h2 { font-size: 22px; margin: 46px 0 10px; padding-bottom: 8px; border-bottom: 1px solid var(--line); }
h3 { font-size: 16px; margin: 22px 0 8px; }
.lead { color: var(--fg-muted); margin: 0 0 18px; max-width: 68ch; }
.note { color: var(--fg-muted); font-size: 13.5px; }
.stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 12px; margin: 18px 0 26px; }
.stat { display: flex; flex-direction: column; gap: 2px; padding: 14px 16px; border: 1px solid var(--line);
  border-radius: var(--radius); background: var(--bg-soft); text-decoration: none; color: var(--fg); }
.stat:hover { border-color: var(--accent); }
.stat-value { font-size: 24px; font-weight: 650; color: var(--accent); }
.stat-label { font-size: 13px; color: var(--fg-muted); }
.callout { border: 1px solid var(--line); border-left: 3px solid var(--accent); background: var(--bg-soft);
  border-radius: var(--radius); padding: 14px 18px; margin: 16px 0; }
.callout h3 { margin-top: 0; }
.callout-prose { border-left-color: var(--warn); }
.callout ul { margin: 8px 0 0; padding-left: 20px; }
.callout li { margin: 3px 0; }
.group { margin: 18px 0; }
.chips { display: flex; flex-wrap: wrap; gap: 7px; }
.chip { background: var(--bg-code); border: 1px solid var(--line); border-radius: 6px; padding: 3px 9px; font-size: 13.5px; }
.chip-muted { color: var(--fg-muted); opacity: 0.75; }
.grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(290px, 1fr)); gap: 12px; }
.symbol { border: 1px solid var(--line); border-radius: var(--radius); padding: 14px 16px;
  margin: 12px 0; background: var(--bg-soft); }
.grid .symbol { margin: 0; }
.symbol header { display: flex; align-items: baseline; gap: 10px; flex-wrap: wrap; }
.symbol h3 { margin: 0; font-size: 15.5px; }
.anchor { text-decoration: none; }
.anchor:hover::after { content: " #"; color: var(--fg-muted); }
.subtitle { color: var(--fg-muted); font-size: 13px; }
.badges { margin-left: auto; display: flex; gap: 5px; flex-wrap: wrap; }
.badge { font-size: 11.5px; padding: 2px 7px; border-radius: 20px; border: 1px solid var(--line); white-space: nowrap; }
.badge-safe { background: var(--accent-soft); color: var(--accent); border-color: transparent; }
.badge-warn { background: var(--warn-soft); color: var(--warn); border-color: transparent; }
.badge-muted { color: var(--fg-muted); }
.signature { background: var(--bg-code); border-radius: 7px; padding: 9px 12px; margin: 9px 0 0;
  overflow-x: auto; font-size: 13.5px; }
.signature code { white-space: pre; }
.doc { margin: 9px 0 0; }
.optional { color: var(--fg-muted); font-size: 12px; }
table { width: 100%; border-collapse: collapse; font-size: 13.5px; }
.params { margin-top: 11px; }
th { text-align: left; color: var(--fg-muted); font-weight: 600; font-size: 12.5px;
  text-transform: uppercase; letter-spacing: 0.03em; padding: 5px 8px; border-bottom: 1px solid var(--line); }
td { padding: 6px 8px; border-bottom: 1px solid var(--line); vertical-align: top; }
tr:last-child td { border-bottom: none; }
.type { color: var(--accent); }
.diagnostics { border: 1px solid var(--line); border-radius: var(--radius); overflow: hidden; }
.diagnostics td:first-child { white-space: nowrap; width: 1%; }
.module { margin: 22px 0; }
.count { font-size: 12px; color: var(--fg-muted); background: var(--bg-code);
  border-radius: 20px; padding: 1px 8px; margin-left: 6px; font-weight: 400; }
.table-wrap { overflow-x: auto; }
[hidden] { display: none !important; }
#empty { color: var(--fg-muted); padding: 30px 0; }
footer { margin-top: 60px; padding-top: 18px; border-top: 1px solid var(--line); color: var(--fg-muted); font-size: 13px; }
@media (max-width: 880px) {
  .layout { grid-template-columns: 1fr; gap: 0; }
  aside { position: static; height: auto; padding: 20px 0 0; }
  nav { flex-direction: row; flex-wrap: wrap; }
}
</style>
</head>
<body>
<div class="layout">
  <aside>
    <div class="brand">${FROG_SVG} Froglet</div>
    <p class="brand-sub">Référence générée · <a href="guide/index.html">Guide explicatif</a></p>
    <nav id="nav">${navigation}</nav>
  </aside>
  <main>
    <div class="topbar">
      <input id="search" type="search" placeholder="Rechercher — appuyez sur /" aria-label="Rechercher dans la référence" autocomplete="off">
      <button id="theme" type="button" aria-label="Changer de thème">Thème</button>
    </div>
    <h1>Référence du langage Froglet</h1>
    <p class="lead">Le langage de script de FrogEngine. Cette page indexe des métadonnées de langage et des contrats natifs ; elle n'est ni exhaustive ni une preuve de conformité sémantique.</p>
    <p id="empty" hidden>Aucun résultat.</p>
${overviewSection(metadata, counts)}
${keywordSection(metadata)}
${operatorSection(metadata)}
${typeSection(metadata)}
${nativeApiSection(metadata)}
${typeMemberSection(metadata)}
${eventSection(metadata)}
${snippetSection(metadata)}
${diagnosticSection(metadata)}
    <footer>
      Généré par <code>node Editors/Language/generate.mjs</code> —
      ne pas modifier à la main. Version du langage
      <code>${escapeHtml(metadata.languageVersion)}</code>.
    </footer>
  </main>
</div>
<script>
(() => {
  "use strict";

  // Theme: follow the system by default, remember an explicit choice.
  const root = document.documentElement;
  const stored = localStorage.getItem("froglet-docs-theme");
  if (stored) root.dataset.theme = stored;
  document.getElementById("theme").addEventListener("click", () => {
    const dark = root.dataset.theme
      ? root.dataset.theme === "dark"
      : matchMedia("(prefers-color-scheme: dark)").matches;
    root.dataset.theme = dark ? "light" : "dark";
    localStorage.setItem("froglet-docs-theme", root.dataset.theme);
  });

  // Search filters anything carrying data-search, then hides sections left empty, so the
  // page never shows a heading with nothing under it.
  const search = document.getElementById("search");
  const empty = document.getElementById("empty");
  const items = [...document.querySelectorAll("[data-search]")];
  const sections = [...document.querySelectorAll("main section")];

  const apply = () => {
    const query = search.value.trim().toLowerCase();
    if (!query) {
      for (const item of items) item.hidden = false;
      for (const section of sections) section.hidden = false;
      for (const group of document.querySelectorAll(".group, .module")) group.hidden = false;
      empty.hidden = true;
      return;
    }

    for (const item of items) {
      item.hidden = !item.dataset.search.includes(query);
    }
    for (const group of document.querySelectorAll(".group, .module")) {
      group.hidden = !group.querySelector("[data-search]:not([hidden])");
    }
    let visible = 0;
    for (const section of sections) {
      const has = section.querySelector("[data-search]:not([hidden])");
      section.hidden = !has;
      if (has) visible++;
    }
    empty.hidden = visible > 0;
  };

  search.addEventListener("input", apply);
  addEventListener("keydown", (event) => {
    if (event.key === "/" && document.activeElement !== search) {
      event.preventDefault();
      search.focus();
    } else if (event.key === "Escape" && document.activeElement === search) {
      search.value = "";
      apply();
      search.blur();
    }
  });

  // Highlight the section currently on screen.
  const links = new Map([...document.querySelectorAll("#nav a")]
    .map((link) => [link.getAttribute("href").slice(1), link]));
  const observer = new IntersectionObserver((entries) => {
    for (const entry of entries) {
      if (!entry.isIntersecting) continue;
      for (const link of links.values()) link.classList.remove("active");
      links.get(entry.target.id)?.classList.add("active");
    }
  }, { rootMargin: "-15% 0px -75% 0px" });
  for (const section of sections) observer.observe(section);
})();
</script>
</body>
</html>
`.replace(/^[ \t]+$/gmu, "");
}
