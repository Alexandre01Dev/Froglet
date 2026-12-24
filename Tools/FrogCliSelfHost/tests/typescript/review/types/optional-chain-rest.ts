interface Address { city: string }
interface User { address: Address }
function city(user?: User): string { return user?.address.city ?? "nowhere"; }
console.log(city({ address: { city: "Paris" } }), city());
