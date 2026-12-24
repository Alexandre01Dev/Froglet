interface Shape {
  area(): number;
}
const s: Shape = { area: () => 2 };
console.log(s.area());
