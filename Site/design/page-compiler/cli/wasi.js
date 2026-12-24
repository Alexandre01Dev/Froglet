// What a program built for wasm32-wasi asks of its system (WASI, preview 1), over the disk in memory (frog-disk.js): enough
// for the C library under frog, one thread, no network. `host`: { disk, args, env, write(text, error), readLine(), pause(ms),
// run(words), output(words) }. Give the imports to WebAssembly, then start(instance), which answers with the exit code.
const OK = 0, BADF = 8, EXIST = 20, INVAL = 28, ISDIR = 31, NOENT = 44, NOSYS = 52, NOTDIR = 54, NOTEMPTY = 55;
const FOLDER = 3, FILE = 4, TERMINAL = 2;
export class Exit { constructor(code) { this.code = code; this.uncaught = true; } }

export function wasi(host) {
  let memory = null;
  const { disk } = host;
  const decoder = new TextDecoder(), encoder = new TextEncoder(), strict = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });
  const view = () => new DataView(memory.buffer), bytes = (p, n) => new Uint8Array(memory.buffer, p, n);
  const text = (p, n) => decoder.decode(bytes(p, n).slice());
  const open = [{ terminal: 0 }, { terminal: 1, decoder: new TextDecoder() }, { terminal: 2, decoder: new TextDecoder() }, { folder: "/", preopened: true }];
  const inFolder = (fd, p, n) => { const at = open[fd]; const name = text(p, n); return disk.full(name.startsWith("/") ? name : (at?.folder ?? "/") + "/" + name); };
  const put = (pointer, big) => view().setBigUint64(pointer, BigInt(big), true);
  const word = (pointer, n) => view().setUint32(pointer, n, true);
  const strings = (list, pointers, buffer) => { let at = buffer; list.forEach((s, i) => { word(pointers + 4 * i, at); const b = encoder.encode(s + "\0"); bytes(at, b.length).set(b); at += b.length; }); return OK; };
  const sizes = (list, count, size) => { word(count, list.length); word(size, list.reduce((n, s) => n + encoder.encode(s).length + 1, 0)); return OK; };
  const variables = () => Object.entries(host.env).map(([k, v]) => `${k}=${v}`);
  const stat = (pointer, kind, size) => { bytes(pointer, 64).fill(0); view().setUint8(pointer + 16, kind); put(pointer + 24, 1); put(pointer + 32, size); };
  const content = (path) => { const c = disk.files.get(path); return typeof c === "string" ? encoder.encode(c) : c; };
  const save = (f) => { if (!f.changed) return; f.changed = false; const b = f.data.slice(0, f.size); let c = b; try { c = strict.decode(b); } catch { /* not a text */ } disk.write(f.path, c); };
  const room = (f, size) => { if (size > f.data.length) { const d = new Uint8Array(Math.max(size, f.data.length * 2, 256)); d.set(f.data.subarray(0, f.size)); f.data = d; } };
  const vectors = (iovs, count) => Array.from({ length: count }, (_, i) => [view().getUint32(iovs + 8 * i, true), view().getUint32(iovs + 8 * i + 4, true)]);
  let typed = new Uint8Array(0); // what was typed and not read yet
  let ended = false;
  const calls = {
    args_sizes_get: (c, s) => sizes(host.args, c, s), args_get: (p, b) => strings(host.args, p, b),
    environ_sizes_get: (c, s) => sizes(variables(), c, s), environ_get: (p, b) => strings(variables(), p, b),
    clock_res_get: (id, p) => (put(p, 1000), OK),
    clock_time_get: (id, precision, p) => (put(p, Math.round((id === 0 ? Date.now() : performance.now()) * 1e6)), OK),
    random_get: (p, n) => { for (let i = 0; i < n; i += 65536) crypto.getRandomValues(bytes(p + i, Math.min(65536, n - i))); return OK; },
    sched_yield: () => OK, proc_exit: (code) => { throw new Exit(code); }, proc_raise: () => NOSYS,
    poll_oneoff: (input, output, count, stored) => {
      let wait = Infinity;
      for (let i = 0; i < count; i++) if (view().getUint8(input + 48 * i + 8) === 0) { const t = Number(view().getBigUint64(input + 48 * i + 24, true)) / 1e6, absolute = view().getUint16(input + 48 * i + 40, true) & 1; wait = Math.min(wait, absolute ? t - (view().getUint32(input + 48 * i + 16, true) === 0 ? Date.now() : performance.now()) : t); }
      if (wait > 0 && wait < Infinity) host.pause(wait);
      for (let i = 0; i < count; i++) { bytes(output + 32 * i, 32).fill(0); put(output + 32 * i, view().getBigUint64(input + 48 * i, true)); view().setUint8(output + 32 * i + 10, view().getUint8(input + 48 * i + 8)); }
      word(stored, count);
      return OK;
    },
    fd_write: (fd, iovs, count, written) => {
      const f = open[fd]; if (!f || f.folder || f.terminal === 0) return BADF;
      let n = 0;
      for (const [p, l] of vectors(iovs, count)) {
        if (f.terminal) { const t = f.decoder.decode(bytes(p, l).slice(), { stream: true }); if (t) host.write(t, f.terminal === 2); }
        else { const at = f.append ? f.size : f.at; room(f, at + l); f.data.set(bytes(p, l), at); f.at = at + l; f.size = Math.max(f.size, f.at); f.changed = true; }
        n += l;
      }
      word(written, n);
      return OK;
    },
    fd_read: (fd, iovs, count, read) => {
      const f = open[fd]; if (!f || f.folder) return f ? ISDIR : BADF;
      let n = 0;
      for (const [p, l] of vectors(iovs, count)) {
        if (l === 0) continue;
        if (f.terminal !== undefined) {
          if (typed.length === 0 && !ended && n === 0) { const line = host.readLine(); if (line === null) ended = true; else typed = encoder.encode(line + "\n"); }
          const part = typed.subarray(0, l); bytes(p, part.length).set(part); typed = typed.subarray(part.length); n += part.length;
          break;
        }
        const part = f.data.subarray(f.at, Math.min(f.size, f.at + l)); bytes(p, part.length).set(part); f.at += part.length; n += part.length;
      }
      word(read, n);
      return OK;
    },
    fd_close: (fd) => { const f = open[fd]; if (!f) return BADF; if (f.data) save(f); open[fd] = undefined; return OK; },
    fd_sync: (fd) => (open[fd]?.data && save(open[fd]), OK), fd_datasync: (fd) => calls.fd_sync(fd),
    fd_seek: (fd, offset, whence, p) => { const f = open[fd]; if (!f?.data) return f ? 70 : BADF; const at = (whence === 0 ? 0 : whence === 1 ? f.at : f.size) + Number(offset); if (at < 0) return INVAL; f.at = at; put(p, at); return OK; },
    fd_tell: (fd, p) => { const f = open[fd]; if (!f?.data) return BADF; put(p, f.at); return OK; },
    fd_fdstat_get: (fd, p) => { const f = open[fd]; if (!f) return BADF; bytes(p, 24).fill(0); view().setUint8(p, f.terminal !== undefined ? TERMINAL : f.folder ? FOLDER : FILE); if (f.append) view().setUint16(p + 2, 1, true); const rights = f.terminal !== undefined ? 0x1ffffffbn /* no seeking */ & ~0x24n : 0x1fffffffn; put(p + 8, rights); put(p + 16, 0x1fffffffn); return OK; },
    fd_fdstat_set_flags: () => OK, fd_fdstat_set_rights: () => OK, fd_advise: () => OK, fd_allocate: () => OK,
    fd_filestat_get: (fd, p) => { const f = open[fd]; if (!f) return BADF; stat(p, f.terminal !== undefined ? TERMINAL : f.folder ? FOLDER : FILE, f.size ?? 0); return OK; },
    fd_filestat_set_size: (fd, size) => { const f = open[fd]; if (!f?.data) return BADF; room(f, Number(size)); f.size = Number(size); f.changed = true; return OK; },
    fd_filestat_set_times: () => OK, path_filestat_set_times: () => OK,
    fd_prestat_get: (fd, p) => { const f = open[fd]; if (!f?.preopened) return BADF; word(p, 0); word(p + 4, 1); return OK; },
    fd_prestat_dir_name: (fd, p) => (bytes(p, 1).set([47]), OK),
    fd_readdir: (fd, p, length, cookie, used) => {
      const f = open[fd]; if (!f?.folder) return f ? NOTDIR : BADF;
      const names = (f.names ??= [".", "..", ...disk.list(f.folder)]); let at = 0;
      for (let i = Number(cookie); i < names.length && at < length; i++) {
        const name = encoder.encode(names[i]), entry = new Uint8Array(24 + name.length), v = new DataView(entry.buffer);
        v.setBigUint64(0, BigInt(i + 1), true); v.setBigUint64(8, BigInt(i + 1), true); v.setUint32(16, name.length, true); v.setUint8(20, i < 2 || disk.isFolder(f.folder + "/" + names[i]) ? FOLDER : FILE); entry.set(name, 24);
        const part = entry.subarray(0, Math.min(entry.length, length - at)); bytes(p + at, part.length).set(part); at += part.length;
      }
      word(used, at);
      return OK;
    },
    path_open: (fd, look, p, n, how, rights, inherited, flags, opened) => {
      const path = inFolder(fd, p, n), create = how & 1, folder = how & 2, alone = how & 4, empty = how & 8;
      let f;
      if (disk.folders.has(path)) f = { folder: path };
      else {
        if (folder) return disk.files.has(path) ? NOTDIR : NOENT;
        const known = disk.files.has(path);
        if (known && create && alone) return EXIST;
        if (!known && !create) return NOENT;
        if (!known && !disk.folders.has(path.slice(0, path.lastIndexOf("/")) || "/")) return NOENT;
        const data = known && !empty ? content(path) : new Uint8Array(0);
        f = { path, data, size: data.length, at: 0, append: (flags & 1) !== 0, changed: !known || !!empty };
      }
      let free = 4; while (open[free]) free++;
      open[free] = f;
      word(opened, free);
      return OK;
    },
    path_filestat_get: (fd, look, p, n, into) => { const path = inFolder(fd, p, n); if (disk.folders.has(path)) stat(into, FOLDER, 0); else if (disk.files.has(path)) stat(into, FILE, content(path).length); else return NOENT; return OK; },
    path_create_directory: (fd, p, n) => { const path = inFolder(fd, p, n); if (disk.exists(path)) return EXIST; if (!disk.folders.has(path.slice(0, path.lastIndexOf("/")) || "/")) return NOENT; disk.createFolder(path); return OK; },
    path_unlink_file: (fd, p, n) => { const path = inFolder(fd, p, n); if (!disk.files.has(path)) return disk.folders.has(path) ? ISDIR : NOENT; disk.remove(path); return OK; },
    path_remove_directory: (fd, p, n) => { const path = inFolder(fd, p, n); if (!disk.folders.has(path)) return NOENT; if (disk.list(path).length) return NOTEMPTY; disk.folders.delete(path); return OK; },
    path_rename: (fd, p, n, to, q, m) => (disk.move(inFolder(fd, p, n), inFolder(to, q, m)) ? OK : NOENT),
    path_readlink: () => INVAL, path_symlink: () => NOSYS, path_link: () => NOSYS,
    sock_accept: () => NOSYS, sock_recv: () => NOSYS, sock_send: () => NOSYS, sock_shutdown: () => NOSYS,
  };
  const words = (p, n) => text(p, n).split("\0").slice(0, -1);
  let said = new Uint8Array(0);
  return {
    imports: {
      wasi_snapshot_preview1: calls,
      frog: {
        run: (p, n) => { const [program, ...args] = words(p, n); return host.run(program, args) ?? -1; },
        output: (p, n) => { const [program, ...args] = words(p, n); const out = host.output(program, args); if (out === null) return -1; said = encoder.encode(out); return said.length; },
        output_text: (p) => bytes(p, said.length).set(said),
      },
    },
    start(instance) {
      memory = instance.exports.memory;
      let code = 0;
      try { instance.exports._start(); } catch (e) { if (!(e instanceof Exit)) throw e; code = e.code; }
      for (const f of open) if (f?.data) save(f);
      return code;
    },
  };
}
