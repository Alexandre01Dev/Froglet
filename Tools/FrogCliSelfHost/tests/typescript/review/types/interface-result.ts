interface Result { ok: boolean; value: number }
function check(n: number): Result { return { ok: n > 0, value: n }; }
console.log(check(2).ok, check(-1).value);
