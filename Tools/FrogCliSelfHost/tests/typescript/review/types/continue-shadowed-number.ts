let turns = 0;
for (let i = 0; i < 3; i++) {
  if (i === 1) {
    let i = 5;
    i += 1;
    turns += i;
    if (turns > 60) break;
    continue;
  }
}
console.log(turns);
