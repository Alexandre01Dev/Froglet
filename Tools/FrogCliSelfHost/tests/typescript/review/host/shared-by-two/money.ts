let made = 0;

export function format(amount: number): string {
  made += 1;
  return "#" + made + " " + amount.toFixed(2);
}
