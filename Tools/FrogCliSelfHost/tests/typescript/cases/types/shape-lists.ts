interface Row { id: number; name: string; tags: string[] }
interface HasId { id: number }
class Model { id: number; name: string; tags: string[] = []; constructor(id: number, name: string) { this.id = id; this.name = name; } }
function ids(all: HasId[]): string { return all.map((one) => "" + one.id).join("-"); }
function find(all: Row[], id: number): Row | undefined { for (const one of all) if (one.id === id) return one; return undefined; }
const rows: Row[] = [{ id: 1, name: "one", tags: [] }, new Model(2, "two")];
rows.push(new Model(3, "three")); rows.push({ id: 4, name: "four", tags: ["x"] });
const models = [new Model(7, "seven")];
console.log(ids(rows), ids(models), ids([{ id: 9 }]), ids([]));
const three = find(rows, 3);
if (three !== undefined) { three.name += "!"; three.tags.push("found"); three.id *= 10; }
console.log(ids(rows), rows[2].name, rows[2].tags.length, find(rows, 3) === undefined, find(rows, 30) === three);
const table: { rows: Row[]; best?: Row } = { rows };
table.best = rows[1];
table.best.name = "best";
console.log(rows[1].name, table.rows.length, table.best === rows[1]);
const byName = (a: Row, b: Row) => a.name.length - b.name.length;
let least = rows[0];
for (const row of rows) if (byName(row, least) < 0) least = row;
console.log(least.name, rows.filter((row) => row.tags.length > 0).map((row) => row.name).join());
