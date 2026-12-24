// What an interface may lack, a class may not have.
interface Plugin { name: string; order?: number; setup?: () => string; }
class Quiet { name = "quiet"; }
class Loud { name = "loud"; order = 3; setup = () => "LOUD"; }
function start(one: Plugin): string {
  let text = one.name + " " + (one.order ?? 0);
  if (one.setup) text += " " + one.setup();
  if (one.order !== undefined) text += " ordered";
  return text;
}
console.log(start(new Quiet()));
console.log(start(new Loud()));
console.log(start({ name: "plain" }));
console.log(start({ name: "full", order: 1, setup: () => "ok" }));
