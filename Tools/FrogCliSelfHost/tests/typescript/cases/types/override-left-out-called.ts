class Node1 { name: string; constructor(name: string) { this.name = name; } }
class Visitor { visit(node: Node1, depth: number): string { return node.name + depth; } }
class Quiet extends Visitor { visit() { return "."; } }
console.log(new Quiet().visit());
