interface City { name: string }
interface Person { name: string; city?: City }
function show(p?: Person): string { return p?.name ?? "nobody"; }
const ada: Person = { name: "Ada", city: { name: "London" } };
console.log(show(ada), show(), (ada.city)?.name, ada?.name.length);
