class Node1 { name: string; constructor(name: string) { this.name = name; } }
class Visitor { visit(node: Node1, depth: number): string { return node.name + depth; } }
class Quiet extends Visitor { visit() { return "."; } }
const all: Visitor[] = [new Visitor(), new Quiet()];
for (const one of all) console.log(one.visit(new Node1("n"), 1));
