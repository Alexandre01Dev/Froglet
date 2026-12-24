interface Named { name: string }
interface Pet extends Named { legs: number }
function hello(one: Named): string { return "hello " + one.name; }
const cat: Pet = { name: "Tom", legs: 4 };
console.log(hello(cat));
