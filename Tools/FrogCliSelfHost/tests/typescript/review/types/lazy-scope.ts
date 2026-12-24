const rate = 2;
function show() {
  const rate = "high";
  console.log(rate, price() + 1);
}
function price() { return rate; }
show();
