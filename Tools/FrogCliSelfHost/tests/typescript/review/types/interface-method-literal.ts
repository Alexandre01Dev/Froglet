interface Shape { name: string; area(): number }
const square: Shape = { name: "square", area: () => 9 };
console.log(square.name, square.area());
