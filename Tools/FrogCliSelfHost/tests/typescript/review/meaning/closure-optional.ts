const greet = (name?: string): string => "hi " + (name ?? "you");
console.log(greet(), greet("Ann"));
