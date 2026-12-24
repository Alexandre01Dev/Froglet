import settings from "@settings";
import { order, type Entry } from "@lib/index";
const entries: Entry[] = [{ id: 1, label: "one" }, { id: 2, label: "two", tags: ["new"] }];
const point = { x: 1.5, y: 2, name: settings.name };
const moved = { x: point.x + 1, y: point.y, name: "moved" };
console.log(settings.ports.length, settings.limits.size, settings.limits.ratio, settings.debug);
for (const entry of entries) console.log(entry.label, order(entry, "high"), entry.tags?.length);
console.log([point, moved].map((p) => `${p.name}:${p.x},${p.y}`).join(" "));
