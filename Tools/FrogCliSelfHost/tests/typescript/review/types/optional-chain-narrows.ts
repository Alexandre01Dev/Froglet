interface User { email?: string }
function mail(user?: User): string {
  if (user?.email !== undefined) return user.email;
  return "none";
}
console.log(mail({ email: "a@b" }), mail());
