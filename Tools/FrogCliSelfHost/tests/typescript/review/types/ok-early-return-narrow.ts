interface User { name: string; email?: string }
function mail(user: User): string {
  if (!user.email) return user.name + " has none";
  const text = user.email.toUpperCase();
  return text + user.email.length;
}
console.log(mail({ name: "Ada" }), mail({ name: "Bob", email: "b@c" }), mail({ name: "Eve", email: "" }));
