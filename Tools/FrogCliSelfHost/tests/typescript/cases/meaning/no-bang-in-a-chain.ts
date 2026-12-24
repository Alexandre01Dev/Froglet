interface City { name: string; zip?: number }
interface User { name: string; city?: City }
function zip(u?: User): string { return u?.city!.name ?? "none"; }
console.log(zip({ name: "a" }));
