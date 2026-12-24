interface Address {
  city: string;
}
interface User {
  address: Address;
}
function town(user?: User): string {
  return user?.address.city ?? "nowhere";
}
console.log(town({ address: { city: "Lyon" } }), town());
