let calls = 0;

export function mark(name: string): string { calls += 1; return name + calls; }
