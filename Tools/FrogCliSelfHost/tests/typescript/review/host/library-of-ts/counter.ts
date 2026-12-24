export class Counter {
  at: number = 0;
  next(): number { this.at += 1; return this.at; }
}
