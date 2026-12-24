function shout(name?: string): string { return name?.toUpperCase() ?? "nobody"; }
console.log(shout("ada"), shout());
