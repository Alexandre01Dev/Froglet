const xs = [5, 6];
const scale = (x: number, by?: number): number => x * (by ?? 10);
function all(f: (n: number) => number): string { return xs.map(f).join(); }
console.log(all(scale));
