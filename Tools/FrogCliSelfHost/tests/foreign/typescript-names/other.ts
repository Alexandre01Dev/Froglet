// The same names again, in another file.
export interface Options { depth: number }
export function print(options: Options): string { return `depth ${options.depth}`; }
export default function (n: number): number { return n + 1; }
