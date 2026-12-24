function shout(name?: string): string {
  return name?.toUpperCase() ?? "nobody";
}
console.log(shout("ann"), shout());
