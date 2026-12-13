import {mountActions} from './actions.js';
import {createWorkspace} from './workspace.js';

// A native-compatible host keeps hidden panels mounted. Start the designer only
// when its tab becomes visible, and keep the same models when the tab changes.
const installed = new WeakSet();
function discover() {
  mountActions();
  const panel = document.getElementById('fgram-designer');
  if (!panel || installed.has(panel) || panel.closest('[hidden]')) return;
  installed.add(panel);
  const dock = panel.closest('[data-fgram-dock]');
  const style = document.createElement('style');
  style.textContent = `
    [data-fgram-dock][style*="320px"]:has(:not([hidden]) > #fgram-designer) {
      width:clamp(345px,var(--fgram-width,36vw),65vw) !important
    }
    #fgram-designer {display:block; min-width:0; position:relative}
  `;
  document.head.append(style);
  for (const event of ['focusin','mousedown','keydown','keyup'])
    panel.addEventListener(event, e => e.stopPropagation());

  function send(op, data = {}) {
    panel.dataset.request = JSON.stringify({op, ...data});
    panel.dispatchEvent(new Event('fgram-request'));
    delete panel.dataset.request;
  }
  const worker = new Worker(new URL('./engine.js',import.meta.url),{type:'module'});
  let ticket = 0;
  const pending = new Map();
  worker.onmessage = ({data}) => {
    const job = pending.get(data.id);
    pending.delete(data.id);
    if (data.error) job.reject(new Error(data.error));
    else job.resolve(data.value);
  };
  worker.onerror = event => {
    for (const job of pending.values()) job.reject(new Error(event.message || 'Check the extension assets.'));
    pending.clear();
  };
  const process = draft => new Promise((resolve,reject) => {
    const id = ++ticket;
    pending.set(id,{resolve,reject});
    worker.postMessage({...draft,id});
  });

  const root = panel.attachShadow({mode:'open'});
  const sheet = document.createElement('link');
  sheet.rel = 'stylesheet';
  sheet.href = new URL('./designer.css',import.meta.url);
  const canvasStyle=document.createElement('link');
  canvasStyle.rel='stylesheet';
  canvasStyle.href=new URL('./canvas.css',import.meta.url);
  root.append(sheet,canvasStyle);
  const app = createWorkspace(root, send, process);
  const state = () => {
    const action = panel.dataset.state?.split(':')[1];
    if (action === 'change') app.changed(panel.dataset.grammar, panel.dataset.sample);
    if (action === 'fgram.new') app.create();
    if (action === 'fgram.preview') app.refresh();
  };
  new MutationObserver(state).observe(panel,{attributes:true,attributeFilter:['data-state']});
  const first = panel.dataset.state;
  const syncLayout = () => app.layout(dock.style.width === 'auto');
  new MutationObserver(syncLayout).observe(dock,{attributes:true,attributeFilter:['style']});
  panel.addEventListener('keydown', e => {
    if (e.key === 'F1' || (e.ctrlKey && e.shiftKey && e.key.toLowerCase() === 'p')) {
      e.preventDefault(); send('actions');
    }
  });
  send('design');
  syncLayout();
  app.start(first?.endsWith('fgram.new')).catch(error => app.error(error.message));
}
new MutationObserver(discover).observe(document.documentElement,{subtree:true, childList:true, attributes:true, attributeFilter:['hidden']});
discover();
