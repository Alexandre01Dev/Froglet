const grid: Array<Array<number>>=[[1, 2], [3]];
const deep: Array<Array<Array<number>>>=[[[4]]];
function first(rows: Array<Array<number>>): number { return rows[0].length; }
console.log(first(grid), deep.length, 16>2, 5>=4, 2>-1);
let n = 64;
n /= 2; n -= 1; n *= 3;
console.log(n);
