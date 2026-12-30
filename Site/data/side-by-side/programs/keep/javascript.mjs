const all = [3, 8, 12];

const far = all.filter(n => n > 5).map(n => `${n} m`);

console.log(far.join(", "));
