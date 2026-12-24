const all: (() => number)[] = [];
for (let i = 0; i < 3; i++) all.push(() => i);
for (const one of all) console.log(one());
