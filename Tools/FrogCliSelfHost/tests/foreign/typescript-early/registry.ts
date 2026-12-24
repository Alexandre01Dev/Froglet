const all: ((name: string) => void)[] = [];
export function register(f: (name: string) => void): void { all.push(f); }
export function total(name: string): number { for (const f of all) f(name); return all.length; }
