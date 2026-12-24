interface City { name: string }
interface Address { city: City }
interface User { name: string; address?: Address }
const ada: User = { name: "Ada", address: { city: { name: "Paris" } } };
const bob: User = { name: "Bob" };
console.log(ada.address?.city.name, bob.address?.city.name);
