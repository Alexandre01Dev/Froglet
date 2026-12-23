// A disk in memory: paths to texts or bytes, and folders. Paths are Linux's; a relative one is taken from `cwd`.
export class Disk {
  constructor(changed = () => {}) {
    this.files = new Map(); // full path -> string or Uint8Array
    this.folders = new Set(["/"]);
    this.cwd = "/";
    this.changed = changed; // (path, content or null when it is gone)
  }
  full(path) {
    const parts = [];
    for (const p of (path.startsWith("/") ? path : this.cwd + "/" + path).split("/")) {
      if (p === "..") parts.pop();
      else if (p !== "" && p !== ".") parts.push(p);
    }
    return "/" + parts.join("/");
  }
  isFolder(path) { return this.folders.has(this.full(path)); }
  exists(path) { const p = this.full(path); return this.files.has(p) || this.folders.has(p); }
  createFolder(path) {
    const p = this.full(path);
    if (this.files.has(p)) return false;
    for (let q = p; !this.folders.has(q); q = q.slice(0, q.lastIndexOf("/")) || "/") { if (this.files.has(q)) return false; this.folders.add(q); }
    return true;
  }
  list(path) {
    const p = this.full(path);
    if (!this.folders.has(p)) return null;
    const start = p === "/" ? "/" : p + "/", names = new Set();
    for (const q of [...this.files.keys(), ...this.folders]) if (q.startsWith(start) && q.length > start.length) names.add(q.slice(start.length).split("/")[0]);
    return [...names].sort((a, b) => (a < b ? -1 : 1));
  }
  read(path) { return this.files.get(this.full(path)) ?? null; }
  readText(path) { const c = this.read(path); return c === null ? null : typeof c === "string" ? c : new TextDecoder().decode(c); }
  readBytes(path) { const c = this.read(path); return c === null ? null : typeof c === "string" ? new TextEncoder().encode(c) : c; }
  write(path, content) {
    const p = this.full(path), folder = p.slice(0, p.lastIndexOf("/")) || "/";
    if (!this.folders.has(folder) || this.folders.has(p)) return false;
    this.files.set(p, content);
    this.changed(p, content);
    return true;
  }
  /** Puts a file in place with the folders it needs, as someone who lays out a project does. */
  put(path, content) { const p = this.full(path); this.createFolder(p.slice(0, p.lastIndexOf("/")) || "/"); this.files.set(p, content); }
  remove(path) {
    const p = this.full(path);
    for (const q of [...this.files.keys()]) if (q === p || q.startsWith(p + "/")) { this.files.delete(q); this.changed(q, null); }
    for (const q of [...this.folders]) if (q !== "/" && (q === p || q.startsWith(p + "/"))) this.folders.delete(q);
  }
  copy(from, to) { const c = this.read(from); return c !== null && this.write(this.isFolder(to) ? to + "/" + from.split("/").pop() : to, c); }
  move(from, to) { if (!this.copy(from, to)) return false; this.remove(from); return true; }
}
