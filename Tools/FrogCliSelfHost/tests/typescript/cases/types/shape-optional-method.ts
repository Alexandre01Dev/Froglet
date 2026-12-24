interface Hooks { name: string; start?(at: number): void; label?: () => string; stop?: () => void }
class Full { name = "full"; count = 0; start(at: number) { this.count += at; } label() { return "L" + this.count; } }
class Bare { name = "bare"; }
function drive(hooks: Hooks): string {
  if (hooks.start !== undefined) hooks.start(2);
  const label = hooks.label === undefined ? "no label" : hooks.label();
  if (hooks.stop) hooks.stop();
  return hooks.name + " " + label;
}
let stopped = 0;
const full = new Full();
console.log(drive(full), drive(full), drive(new Bare()), full.count);
console.log(drive({ name: "own", label: () => "mine", stop: () => { stopped += 1; } }), stopped);
