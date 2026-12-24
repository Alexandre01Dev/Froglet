const show = (): string => last ?? "none";
let last: string | undefined = undefined;

export function shown(): string { return show(); }
export function keep(name: string): void { last = name; }
