// The only HTML here is static UI. Grammar and user text always go through textContent or value.
export const view = `
<div class="surface">
  <header>
    <div class="brand"><svg viewBox="0 0 32 32" width="29" height="29" fill="none" stroke="currentColor" stroke-width="2.4">
      <path d="M5 8h9q4 0 4 5v6q0 5 5 5h4M5 24h4q4 0 4-5v-6q0-5 5-5h9"/>
      <circle cx="5" cy="8" r="3" fill="currentColor"/><circle cx="27" cy="24" r="3" fill="currentColor"/>
    </svg>Fgram</div>
    <select id="projects" aria-label="Language projects"></select>
    <button id="new" title="New language project">＋ New</button>
    <button id="module">.flet / .fletx</button>
    <button id="open" title="Open a grammar and sample">Open</button>
    <button id="files" title="Use files from this workbench">IDE files</button>
    <input id="upload" type="file" multiple hidden>
    <span class="space"></span>
    <button id="simple" hidden>Simple</button>
    <div class="modes">
      <button id="design">Design</button><button id="split">Split</button><button id="classic">IDE</button>
    </div>
    <button id="export" class="primary" disabled>Export project ↓</button>
  </header>
  <div class="quick" hidden>
    <div class="quick-body">
      <div class="row"><button id="quick-new"></button><button id="edit-design" hidden></button><span class="space"></span><button id="advanced"></button></div>
      <h1 id="quick-title"></h1><p id="quick-help"></p>
      <div class="examples">
        <label><span id="quick-label"></span><textarea id="try" spellcheck="false"></textarea></label>
        <div class="parsed"><span id="quick-values"></span><div id="values"></div></div>
      </div>
      <div class="row"><button id="quick-code"></button><span class="space"></span><button class="primary" id="quick-export"></button></div>
    </div>
  </div>
  <div class="body">
    <aside class="library">
      <div class="section"><h3>Rules</h3><button id="newRule" title="Add rule">＋</button></div>
      <div id="rules"></div>
      <div class="section"><h3>Tokens</h3><button id="newToken" title="Add token">＋</button></div>
      <div id="tokens"></div>
      <div class="section"><h3>Keywords</h3></div>
      <div id="words"></div>
    </aside>
    <main>
      <div class="tools">
        <select id="rule" aria-label="Selected rule"></select>
        <button id="code" title="Reveal in Ribbit">〈/〉 Source</button>
        <span class="space"></span>
        <button id="undo" title="Undo grammar edit">↶</button>
        <button id="redo" title="Redo grammar edit">↷</button>
        <button id="add" class="accent">＋ Block</button>
      </div>
      <div class="canvas" id="canvas"></div>
      <div class="bottom">
        <nav>
          <button data-tab="play">Playground</button><button data-tab="lower">Lowering</button>
          <button data-tab="lex">Tokens</button><button data-tab="complete">Completions</button>
          <button data-tab="links">Source map</button><button data-tab="errors">Problems <b id="count"></b></button>
        </nav>
        <div id="play" class="play">
          <div class="buffer"><div class="filename"><button id="source"></button><span class="space"></span><button id="settings">Rename</button></div>
            <textarea spellcheck="false" id="sample" aria-label="Sample program"></textarea>
          </div>
          <div class="buffer"><div class="filename"><button id="generated"></button><span class="space"></span><button id="copy">Copy</button><button id="download" title="Save Froglet">↓</button></div>
            <pre id="preview"></pre></div>
        </div>
        <div id="details" hidden></div>
      </div>
    </main>
    <aside class="properties">
      <div class="section"><h3 id="propertyTitle">Block</h3><span class="space"></span><button id="dismiss" title="Close">×</button></div>
      <div id="properties"></div><div role="alert" id="error" hidden></div>
    </aside>
  </div>
  <footer><span id="status">Loading Froglet…</span><span class="space"></span><span id="saved"></span></footer>
  <div class="notice" role="status" hidden></div>
  <dialog><form>
    <div class="row"><h2></h2><span class="space"></span><button type="button" id="cancel">×</button></div>
    <div id="fields"></div><button class="primary" id="accept">Create project</button>
  </form></dialog>
</div>`;

export function el(tag, text, cls = '') {
  const node = document.createElement(tag);
  node.className = cls;
  if (text !== undefined) node.textContent = text;
  return node;
}
export function button(text, action, cls) {
  const node = el('button', text, cls);
  node.type = 'button';
  node.onclick = action;
  return node;
}
export function field(parent, label, value, options) {
  const wrap = el('label',label);
  const input = el(options ? 'select' : 'input');
  if (options) for (const item of options) {
    const [v, name] = Array.isArray(item) ? item : [item,item];
    input.add(new Option(name,v));
  }
  input.value = value;
  wrap.append(input);
  parent.append(wrap);
  return input;
}
export function downloadZip(name, archive) {
  download(name+'.zip',new Blob([Uint8Array.from(atob(archive),c => c.charCodeAt(0))],{type:'application/zip'}));
}

export function download(name, blob) {
  const a = el('a');
  a.download = name;
  a.href = URL.createObjectURL(blob);
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href),2000);
}
