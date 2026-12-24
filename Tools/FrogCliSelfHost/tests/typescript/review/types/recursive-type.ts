type Tree = { value: number; next?: Tree };
const tree: Tree = { value: 1, next: { value: 2 } };
console.log(tree.next?.value);
