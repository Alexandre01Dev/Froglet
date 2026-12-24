const all: (() => number)[] = [];
for (let i = 0; i < 3; i++) all.push(() => i);
for (const f of all) console.log(f());
