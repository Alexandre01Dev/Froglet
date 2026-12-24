// Longer than the file that imports it, so that a place in one is no place in the other. Longer than the file that imports it.
export class Box { name: string; next?: Box; constructor(name: string) { this.name = name; }
  grow(): void { if (this.next) { this.next.name += "s"; } }
}
export function nameOf(box?: Box): string { if (box?.next) { return box.next.name; } return box ? box!.name : "none"; }
export function sum(xs: number[]): number { let all = 0; for (const x of xs) all += x; return all; }
console.log("part", nameOf(new Box("a")));
