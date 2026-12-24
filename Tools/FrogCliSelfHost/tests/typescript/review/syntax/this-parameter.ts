class Timer {
  ticks = 0;
  tick(this: Timer): number { this.ticks += 1; return this.ticks; }
}
console.log(new Timer().tick());
