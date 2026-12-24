interface User { email?: string | null }
const a: User = {};
console.log(a.email === null);
console.log(a.email === undefined);
