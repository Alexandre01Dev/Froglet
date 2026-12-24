function outer(): number {
  function add(a: number, b = 10): number {
    return a + b;
  }
  return add(1) + add(1, 2);
}
console.log(outer());
