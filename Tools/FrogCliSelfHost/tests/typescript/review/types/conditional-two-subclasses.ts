class Shape { area(): number { return 0; } }
class Circle extends Shape { area(): number { return 3; } }
class Square extends Shape { area(): number { return 4; } }
function make(round: boolean): Shape { return round ? new Circle() : new Square(); }
console.log(make(true).area(), make(false).area());
