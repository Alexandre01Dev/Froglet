/** An amount in cents, as text: 1234 is "12.34 EUR". */
export function format(cents: number, currency = "EUR"): string {
  const sign = cents < 0 ? "-" : "";
  const whole = Math.floor(Math.abs(cents) / 100);
  const rest = Math.abs(cents) % 100;
  return `${sign}${whole}.${rest < 10 ? "0" : ""}${rest} ${currency}`;
}

export const VAT = 0.21;

export function withVat(cents: number): number {
  return Math.round(cents * (1 + VAT));
}
