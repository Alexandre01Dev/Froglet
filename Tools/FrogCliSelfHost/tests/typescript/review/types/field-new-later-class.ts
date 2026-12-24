class Line {
  price = new Price(5);
}
class Price {
  amount: number;
  constructor(amount: number) { this.amount = amount; }
}
console.log(new Line().price.amount);
